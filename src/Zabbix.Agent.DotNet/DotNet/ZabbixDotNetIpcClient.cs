// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

// A DLL the platform calls name comes from the system's own directory, never from beside the application.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Community.Zabbix.DotNet;

/// <summary>
/// Every command the package sends to a diagnostics port, on connections of its own, written from the protocol's
/// documentation (dotnet/diagnostics, <c>documentation/design-docs/ipc-protocol.md</c>): ProcessInfo3, else ProcessInfo2, for
/// the process's facts; ProcessEnvironment, of which it keeps <c>OTEL_SERVICE_NAME</c> alone; CollectTracing2 and
/// CollectTracing3, which start a session whose events stream back on the same connection; and StopTracing, which ends one.
/// Microsoft's client is not used for any of them: it keeps ProcessInfo internal, reads the whole environment into a
/// dictionary, and opens a Windows pipe allowing its server to impersonate the caller.
/// </summary>
/// <remarks>
/// Each command is one connection: a 20-byte header (<c>"DOTNET_IPC_V1\0"</c>, a <c>uint16</c> size, the command set and id,
/// a reserved <c>uint16</c>), then the reply's header and payload, little-endian, a string being a <c>uint32</c> count of
/// UTF-16 code units, its terminating NUL included, then the units ("Headers", "Payloads"). A runtime that doesn't know a
/// command answers the error header, <c>0xFF</c>/<c>0xFF</c>, with an <c>HRESULT</c>, and closes ("Errors").
/// </remarks>
internal static partial class ZabbixDotNetIpcClient
{
    /// <summary>The size of every message's header.</summary>
    internal const int HeaderSize = 20;

    /// <summary>The process command set.</summary>
    internal const byte ProcessCommands = 0x04;

    /// <summary>The server's command set, which a reply carries.</summary>
    internal const byte ServerCommands = 0xFF;

    /// <summary>ProcessInfo2 (.NET 6 and later): ProcessInfo with the entry assembly and the runtime's product version.</summary>
    internal const byte ProcessInfo2 = 0x04;

    /// <summary>ProcessInfo3 (.NET 8 and later): ProcessInfo2 with a version, and from its version 1 the runtime identifier.</summary>
    internal const byte ProcessInfo3 = 0x08;

    /// <summary>ProcessEnvironment: the environment block, as a continuation after the reply.</summary>
    internal const byte ProcessEnvironment = 0x02;

    /// <summary>A reply's command id when the command succeeded.</summary>
    internal const byte Ok = 0x00;

    /// <summary>A reply's command id when the command failed: its payload is an <c>HRESULT</c>.</summary>
    internal const byte Error = 0xFF;

    /// <summary><c>DS_IPC_E_UNKNOWN_COMMAND</c>: the runtime doesn't know the command.</summary>
    internal const int UnknownCommand = unchecked((int)0x80131385);

    /// <summary>The most bytes of environment the agent reads; a larger block is refused.</summary>
    internal const int MaxEnvironmentBytes = 4 << 20;

    /// <summary>The longest <c>OTEL_SERVICE_NAME</c> value the reader decodes, in code units; a longer one can't name an application.</summary>
    internal const int MaxServiceNameUnits = 1024;

    /// <summary>
    /// The longest a named pipe's connection may take. A socket connects or refuses at once, while a client waits for a pipe
    /// that is busy or gone: one that hasn't accepted by then fails, saying so, as a socket that refuses does.
    /// </summary>
    internal static TimeSpan ConnectDeadline { get; } = TimeSpan.FromSeconds(5);

    /// <summary>The one variable the environment reader keeps.</summary>
    internal const string ServiceNameVariable = "OTEL_SERVICE_NAME";

    // An environment entry's head when it's that variable: OTEL_SERVICE_NAME= in UTF-16LE, compared as bytes, so no other entry is decoded.
    private static readonly ImmutableArray<byte> s_serviceNamePrefix = ImmutableArray.Create(Encoding.Unicode.GetBytes(ServiceNameVariable + "="));

    /// <summary>The EventPipe command set ("Commands", 0x02).</summary>
    internal const byte EventPipeCommands = 0x02;

    /// <summary>StopTracing: ends the session its payload names ("EventPipe Command IDs").</summary>
    internal const byte StopTracing = 0x01;

    /// <summary>CollectTracing2: a streaming session with a rundown flag; the runtime walks every event's stack.</summary>
    internal const byte CollectTracing2 = 0x03;

    /// <summary>CollectTracing3: CollectTracing2 with a flag for the stack walks.</summary>
    internal const byte CollectTracing3 = 0x04;

    /// <summary>The <c>nettrace</c> format of a session's stream (CollectTracing's <c>format</c>: 1, NetTrace V4).</summary>
    internal const uint NetTraceFormat = 1;

    /// <summary>The level every provider is enabled at: <c>EventLevel.Informational</c>.</summary>
    internal const uint InformationalLevel = 4;

    // getsockopt's options for a Unix socket's peer, as dotnet/diagnostics' UnixSocketPeer reads them: Linux's SOL_SOCKET and
    // SO_PEERCRED, 17 and on PowerPC 21 (socket(7), asm-generic/socket.h), a struct ucred of three 32-bit fields, the pid
    // first; macOS's SOL_LOCAL and LOCAL_PEERPID (sys/un.h), a pid_t.
    private const int LinuxSocketLevel = 1;
    private const int LinuxPeerCredentials = 17;
    private const int PowerPcPeerCredentials = 21;
    private const int MacLocalLevel = 0;
    private const int MacPeerProcessId = 2;

    // Windows' library for the process behind a named pipe (GetNamedPipeServerProcessId).
    private const string Kernel32 = "kernel32.dll";

    /// <summary>
    /// Connects to <paramref name="endpoint"/>'s exact address: the Unix domain socket's path, or the named pipe. A pipe is
    /// opened at the identification level: its server may learn who the agent is, never act as the agent. Anyone can create
    /// a pipe of a runtime's name, and the agent may run as LocalSystem, so impersonation would hand an account with
    /// <c>SeImpersonatePrivilege</c> the agent's token; a runtime's own pipe server never impersonates (dotnet/runtime,
    /// <c>src/native/eventpipe/ds-ipc-pal-namedpipe.c</c>, which also refuses remote clients). Neither is used unless the
    /// process behind it is the one the port's name gives (<see cref="IsNamedProcess"/>): a socket's peer on Linux and macOS
    /// (<see cref="PeerProcessId"/>), as dotnet/diagnostics' client checks a socket it found for a process
    /// (<c>UnixSocketPeer.cs</c>), and a pipe's server on Windows (<see cref="ServerProcessId"/>). Anyone who can write to
    /// the temporary directory can bind a socket of a runtime's name, and anyone who may create a pipe can create one of a
    /// runtime's name, so a port another process holds is refused before a command reaches it.
    /// </summary>
    /// <param name="endpoint">The port.</param>
    /// <param name="time">The agent's clock, which a pipe's <see cref="ConnectDeadline"/> runs on.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>The connection, which the caller disposes.</returns>
    /// <exception cref="SocketException">The socket refused the connection: no process listens there any more.</exception>
    /// <exception cref="ZabbixDotNetIpcException">Another process holds the socket or serves the pipe (<see cref="ZabbixDotNetIpcException.PeerProcessId"/>).</exception>
    /// <exception cref="IOException">The pipe can't be opened, or Windows can't say which process serves it.</exception>
    /// <exception cref="TimeoutException">The pipe accepted no connection within <see cref="ConnectDeadline"/>: it's busy, or gone.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The pipe goes to the caller once it's connected and its server is the named process; every other path disposes it in a catch.")]
    internal static async Task<Stream> ConnectAsync(ZabbixDotNetEndpoint endpoint, TimeProvider time, CancellationToken cancellationToken)
    {
        if (endpoint.IsPipe)
        {
            if (!OperatingSystem.IsWindows()) throw ZabbixPlatform.NotSupported("A diagnostics port that is a named pipe", "Windows");
            var pipe = new NamedPipeClientStream(".", endpoint.Address, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            using var expiry = new CancellationTokenSource(ConnectDeadline, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, expiry.Token);
            try
            {
                await pipe.ConnectAsync(linked.Token).ConfigureAwait(false);
                // Checked before a command is written, as a socket's peer is. Windows has no PID namespaces, so the name's
                // id is the server's own or the pipe is another process's.
                int server = ServerProcessId(pipe);
                if (!IsNamedProcess(server, endpoint.ProcessId, ownNamespaceId: null))
                    throw ZabbixDotNetIpcException.HeldByAnother(endpoint.Address, endpoint.ProcessId, server);
                return pipe;
            }
            catch (OperationCanceledException late) when (expiry.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw new TimeoutException(string.Create(CultureInfo.InvariantCulture,
                    $"The diagnostics pipe {endpoint.Address} accepted no connection within {ConnectDeadline.TotalSeconds} seconds: it's busy, or its process has exited."), late);
            }
            catch
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        return await ConnectSocketAsync(endpoint, cancellationToken).ConfigureAwait(false);
    }

    // The socket goes to the stream that owns it once it's connected and its peer is the named process; a connection that
    // fails, or that another process holds, is disposed here before anything is written to it.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The stream owns the connected socket (ownsSocket); a failed connection disposes it.")]
    private static async Task<Stream> ConnectSocketAsync(ZabbixDotNetEndpoint endpoint, CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(endpoint.Address), cancellationToken).ConfigureAwait(false);
            if (PeerProcessId(socket) is { } peer && !IsNamedProcess(peer, endpoint.ProcessId, OperatingSystem.IsLinux() ? OwnNamespaceProcessId : null))
                throw ZabbixDotNetIpcException.HeldByAnother(endpoint.Address, endpoint.ProcessId, peer);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The process at the other end of a connected Unix domain socket, the one that listens on it, as the kernel recorded it:
    /// <c>SO_PEERCRED</c>'s pid on Linux, which is the peer's id in the agent's PID namespace and 0 when that namespace can't
    /// see the peer (pid_namespaces(7)), and <c>LOCAL_PEERPID</c> on macOS; <see langword="null"/> on another system, where
    /// the agent can't tell.
    /// </summary>
    /// <param name="socket">The connected socket.</param>
    /// <returns>The peer's process id, or <see langword="null"/>.</returns>
    /// <exception cref="SocketException">The kernel didn't answer.</exception>
    /// <exception cref="ZabbixDotNetIpcException">The kernel's answer isn't the size the option has.</exception>
    internal static int? PeerProcessId(Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        if (OperatingSystem.IsLinux())
        {
            Span<byte> credentials = stackalloc byte[12];
            return Read(socket, LinuxSocketLevel, RuntimeInformation.ProcessArchitecture == Architecture.Ppc64le ? PowerPcPeerCredentials : LinuxPeerCredentials, credentials);
        }
        if (OperatingSystem.IsMacOS())
        {
            Span<byte> processId = stackalloc byte[4];
            return Read(socket, MacLocalLevel, MacPeerProcessId, processId);
        }
        return null;

        // The option's value, its first field the pid in the host's byte order; a read the kernel interrupted is asked again.
        static int Read(Socket socket, int level, int option, Span<byte> value)
        {
            int length;
            while (true)
            {
                try
                {
                    length = socket.GetRawSocketOption(level, option, value);
                    break;
                }
                catch (SocketException interrupted) when (interrupted.SocketErrorCode == SocketError.Interrupted)
                {
                    // getsockopt was interrupted before it answered: ask again, as dotnet/diagnostics does.
                }
            }
            if (length != value.Length)
                throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"The kernel gave {length} bytes of the socket's peer, not the option's {value.Length}."));
            return MemoryMarshal.Read<int>(value);
        }
    }

    /// <summary>
    /// The process that created the server end of a connected pipe, as Windows recorded it
    /// (<c>GetNamedPipeServerProcessId</c>): the Windows counterpart of <see cref="PeerProcessId"/>. A runtime's pipe server
    /// never impersonates, and the client allows identification only, so this is all a client can learn of who it reached.
    /// </summary>
    /// <param name="pipe">The connected pipe.</param>
    /// <returns>The server's process id.</returns>
    /// <exception cref="IOException">Windows didn't answer, so the caller refuses the pipe instead of writing to it.</exception>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static int ServerProcessId(NamedPipeClientStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        if (!WindowsCalls.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint server))
            throw new IOException(string.Create(CultureInfo.InvariantCulture,
                $"The process that serves the diagnostics pipe can't be read: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}"));
        return (int)server;
    }

    // kernel32's GetNamedPipeServerProcessId: the id of the process that created the server end this client reached. In a
    // type of its own, so the platform is on the call the generator emits as well as on its stub.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static partial class WindowsCalls
    {
        [LibraryImport(Kernel32, EntryPoint = "GetNamedPipeServerProcessId", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
    }

    /// <summary>
    /// Whether a port's holder (a socket's peer, a pipe's server) is the process the port's name gives: the same id; on Linux, also a peer the agent sees from an
    /// ancestor PID namespace whose id in its own namespace, the last of its <c>NSpid</c>, is the name's (an agent on the host
    /// that reads a container's shared <c>/tmp</c>), and a peer the agent's namespace can't see at all, id 0: a sidecar's
    /// application in a namespace of its own, for which the shared directory is the boundary of trust. The runtime names its
    /// socket with its id in its own namespace.
    /// </summary>
    /// <param name="peer">The peer's id, as the agent's namespace sees it.</param>
    /// <param name="named">The id the port's name gives.</param>
    /// <param name="ownNamespaceId">
    /// A process's id in its own namespace, <see langword="null"/> when it can't be read; <see langword="null"/> itself where
    /// there are no PID namespaces (macOS).
    /// </param>
    /// <returns>Whether the agent may use the socket.</returns>
    internal static bool IsNamedProcess(int peer, int named, Func<int, int?>? ownNamespaceId)
    {
        if (peer == named) return true;
        if (ownNamespaceId is null) return false;
        return peer == 0 || (peer > 0 && ownNamespaceId(peer) == named);
    }

    /// <summary>
    /// A process's id in its own PID namespace: the last of the ids on the <c>NSpid</c> line of <c>/proc/&lt;pid&gt;/status</c>
    /// (proc(5)), which runs from the namespace of <c>/proc</c>'s mount to the process's own; <see langword="null"/> when it
    /// can't be read.
    /// </summary>
    /// <param name="processId">The process's id in the agent's namespace.</param>
    /// <returns>Its id in its own namespace, or <see langword="null"/>.</returns>
    internal static int? OwnNamespaceProcessId(int processId)
    {
        try
        {
            foreach (string line in File.ReadLines(string.Create(CultureInfo.InvariantCulture, $"/proc/{processId}/status")))
                if (line.StartsWith("NSpid:", StringComparison.Ordinal)) return LastNamespaceId(line);
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The last id of an <c>NSpid:</c> line, its ids separated by tabs; <see langword="null"/> when it has none.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The id, or <see langword="null"/>.</returns>
    internal static int? LastNamespaceId(string line)
    {
        string[] ids = line["NSpid:".Length..].Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
        return ids.Length > 0 && int.TryParse(ids[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : null;
    }

    /// <summary>
    /// Asks the process's facts: ProcessInfo3, and on a runtime that doesn't know it (before .NET 8), ProcessInfo2 on a new
    /// connection.
    /// </summary>
    /// <param name="endpoint">The port.</param>
    /// <param name="time">The agent's clock.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The runtime knows neither command (before .NET 6), answered another error, or broke the protocol.</exception>
    /// <exception cref="IOException">The connection failed or closed early.</exception>
    /// <exception cref="SocketException">The socket refused the connection.</exception>
    internal static async Task<ZabbixDotNetProcessInfo> ProcessInfoAsync(ZabbixDotNetEndpoint endpoint, TimeProvider time, CancellationToken cancellationToken)
    {
        try
        {
            return ParseProcessInfo(await AskAsync(endpoint, ProcessInfo3, time, cancellationToken).ConfigureAwait(false), versioned: true);
        }
        catch (ZabbixDotNetIpcException unknown) when (unknown.IsUnknownCommand)
        {
            return ParseProcessInfo(await AskAsync(endpoint, ProcessInfo2, time, cancellationToken).ConfigureAwait(false), versioned: false);
        }
    }

    /// <summary>
    /// Asks the process's environment and keeps <c>OTEL_SERVICE_NAME</c> alone: no other entry is decoded beyond the first
    /// characters that tell it isn't that variable, and none becomes a string.
    /// </summary>
    /// <param name="endpoint">The port.</param>
    /// <param name="time">The agent's clock.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>Whether the variable is set, and its value when it's short enough to name an application.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The runtime answered an error, the block is larger than the agent reads, or the entries overrun it.</exception>
    /// <exception cref="IOException">The connection failed or closed early.</exception>
    /// <exception cref="SocketException">The socket refused the connection.</exception>
    internal static async Task<ZabbixDotNetServiceName> ServiceNameAsync(ZabbixDotNetEndpoint endpoint, TimeProvider time, CancellationToken cancellationToken)
    {
        Stream stream = await ConnectAsync(endpoint, time, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            await WriteRequestAsync(stream, ProcessCommands, ProcessEnvironment, cancellationToken).ConfigureAwait(false);
            byte[] payload = await ReadReplyAsync(stream, cancellationToken).ConfigureAwait(false);
            if (payload.Length < 6) throw new ZabbixDotNetIpcException("The ProcessEnvironment reply is shorter than its six bytes.");
            uint incoming = BinaryPrimitives.ReadUInt32LittleEndian(payload);
            if (incoming > MaxEnvironmentBytes)
                throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"The environment block is {incoming} bytes, more than the {MaxEnvironmentBytes} the agent reads."));
            return await ReadServiceNameAsync(stream, incoming, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts <paramref name="plan"/>'s session on a connection of its own (CollectTracing2 or CollectTracing3) and returns
    /// that connection positioned at the session's events: the reply's session id is read, and the <c>nettrace</c> stream
    /// follows it ("General Flow": the stream is the optional continuation, and the stop is sent on another connection).
    /// </summary>
    /// <param name="endpoint">The port.</param>
    /// <param name="plan">The session's providers, their arguments, and whether the runtime walks stacks.</param>
    /// <param name="time">The agent's clock.</param>
    /// <param name="cancellationToken">The registry's stop.</param>
    /// <returns>The session's id, and the connection its events arrive on, which the caller disposes.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The runtime answered an error, or the request is larger than a message holds.</exception>
    /// <exception cref="IOException">The connection failed or closed early.</exception>
    /// <exception cref="SocketException">The socket refused the connection.</exception>
    internal static async Task<(ulong Session, Stream Events)> CollectTracingAsync(ZabbixDotNetEndpoint endpoint, ZabbixDotNetSessionPlan plan, TimeProvider time, CancellationToken cancellationToken)
    {
        byte[] request = CollectTracingRequest(plan);
        Stream stream = await ConnectAsync(endpoint, time, cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            byte[] payload = await ReadReplyAsync(stream, cancellationToken).ConfigureAwait(false);
            if (payload.Length < 8) throw new ZabbixDotNetIpcException("The session's reply holds no session id.");
            return (BinaryPrimitives.ReadUInt64LittleEndian(payload), stream);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Stops the session <paramref name="session"/> on a connection of its own (StopTracing): the runtime ends its stream and
    /// closes the session's connection, and answers with the session's id.
    /// </summary>
    /// <param name="endpoint">The port.</param>
    /// <param name="session">The session's id, as its start answered it.</param>
    /// <param name="time">The agent's clock.</param>
    /// <param name="cancellationToken">The stop's deadline.</param>
    /// <returns>A task that completes when the runtime has answered.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The runtime answered an error.</exception>
    /// <exception cref="IOException">The connection failed or closed early.</exception>
    /// <exception cref="SocketException">The socket refused the connection: the process is gone.</exception>
    internal static async Task StopTracingAsync(ZabbixDotNetEndpoint endpoint, ulong session, TimeProvider time, CancellationToken cancellationToken)
    {
        Stream stream = await ConnectAsync(endpoint, time, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            await stream.WriteAsync(StopTracingRequest(session), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            await ReadReplyAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The request that starts <paramref name="plan"/>'s session ("CollectTracing2", "CollectTracing3"): the circular buffer's
    /// megabytes and the <c>nettrace</c> format as <c>uint32</c>s, the rundown flag (off), with CollectTracing3 the stack-walk
    /// flag (off), then the providers, a <c>uint32</c> count and each a <c>uint64</c> of keywords, a <c>uint32</c> level, its
    /// name and its arguments as strings. A plan that walks stacks takes CollectTracing2, which a runtime before .NET 9 needs
    /// and which always walks them; one that doesn't takes CollectTracing3. The document's header line for CollectTracing3
    /// repeats CollectTracing2's code; its command list gives 0x04.
    /// </summary>
    /// <param name="plan">The session's plan.</param>
    /// <returns>The whole message, its header included.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The message is larger than its <c>uint16</c> size can say.</exception>
    internal static byte[] CollectTracingRequest(ZabbixDotNetSessionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var payload = new ArrayBufferWriter<byte>(512);
        WriteUInt32(payload, ZabbixDotNetSessionPlan.BufferMegabytes);
        WriteUInt32(payload, NetTraceFormat);
        WriteByte(payload, 0);                                                           // requestRundown: no rundown
        if (!plan.Stackwalk) WriteByte(payload, 0);                                      // requestStackwalk: no stack walks
        WriteUInt32(payload, (uint)plan.Providers.Count);
        foreach (ZabbixDotNetProviderPlan provider in plan.Providers)
        {
            WriteUInt64(payload, unchecked((ulong)provider.Keywords));
            WriteUInt32(payload, InformationalLevel);
            WriteString(payload, provider.Name);
            WriteString(payload, ArgumentsText(provider.Arguments));
        }
        return Message(EventPipeCommands, plan.Stackwalk ? CollectTracing2 : CollectTracing3, payload.WrittenSpan);
    }

    /// <summary>The request that stops a session ("StopTracing"): its id as a <c>uint64</c>.</summary>
    /// <param name="session">The session's id.</param>
    /// <returns>The whole message, its header included.</returns>
    internal static byte[] StopTracingRequest(ulong session)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, session);
        return Message(EventPipeCommands, StopTracing, payload);
    }

    /// <summary>
    /// A provider's arguments as the runtime reads them: <c>key=value</c> pairs joined by <c>;</c>, a key or value that holds a
    /// <c>;</c> or a <c>=</c> in double quotes; empty for none.
    /// </summary>
    /// <param name="arguments">The arguments, in the plan's order.</param>
    /// <returns>The text.</returns>
    internal static string ArgumentsText(IReadOnlyDictionary<string, string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return string.Join(';', arguments.Select(argument => Quoted(argument.Key) + "=" + Quoted(argument.Value)));

        static string Quoted(string text) => text.AsSpan().IndexOfAny(';', '=') >= 0 ? "\"" + text + "\"" : text;
    }

    /// <summary>Writes a request with no payload: the header alone.</summary>
    /// <param name="stream">The connection.</param>
    /// <param name="commandSet">The command set.</param>
    /// <param name="commandId">The command.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>A task that completes when the request is written.</returns>
    internal static async Task WriteRequestAsync(Stream stream, byte commandSet, byte commandId, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderSize];
        WriteHeader(header, HeaderSize, commandSet, commandId);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A message's header: the magic, the message's size, the command, and the reserved zero.</summary>
    /// <param name="destination">At least <see cref="HeaderSize"/> bytes.</param>
    /// <param name="size">The message's size, its header included.</param>
    /// <param name="commandSet">The command set.</param>
    /// <param name="commandId">The command.</param>
    internal static void WriteHeader(Span<byte> destination, ushort size, byte commandSet, byte commandId)
    {
        "DOTNET_IPC_V1\0"u8.CopyTo(destination);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[14..], size);
        destination[16] = commandSet;
        destination[17] = commandId;
        BinaryPrimitives.WriteUInt16LittleEndian(destination[18..], 0);
    }

    /// <summary>Reads a reply: its header, then its payload; an error reply throws with its <c>HRESULT</c>.</summary>
    /// <param name="stream">The connection.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>The payload of a successful reply.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The reply is an error, or isn't a reply.</exception>
    /// <exception cref="EndOfStreamException">The connection closed before the whole reply.</exception>
    internal static async Task<byte[]> ReadReplyAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HeaderSize];
        await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        (int size, byte commandSet, byte commandId) = ReadHeader(header);
        byte[] payload = new byte[size - HeaderSize];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        if (commandSet != ServerCommands) throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"The reply's command set is 0x{commandSet:X2}, not the server's."));
        if (commandId == Error)
        {
            if (payload.Length < 4) throw new ZabbixDotNetIpcException("The error reply holds no HRESULT.");
            throw new ZabbixDotNetIpcException(BinaryPrimitives.ReadInt32LittleEndian(payload));
        }
        if (commandId != Ok) throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"The reply's command is 0x{commandId:X2}, neither OK nor an error."));
        return payload;
    }

    /// <summary>Reads a header: the magic, the size (at least the header's), the command set and id.</summary>
    /// <param name="header">The header's bytes.</param>
    /// <returns>The message's size and command.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The magic isn't the protocol's, or the size is smaller than a header.</exception>
    internal static (int Size, byte CommandSet, byte CommandId) ReadHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderSize || !header[..14].SequenceEqual("DOTNET_IPC_V1\0"u8))
            throw new ZabbixDotNetIpcException("The reply doesn't start with the protocol's magic.");
        int size = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        if (size < HeaderSize) throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"The reply's size, {size}, is smaller than its header."));
        return (size, header[16], header[17]);
    }

    /// <summary>
    /// Reads a ProcessInfo2 payload, or with <paramref name="versioned"/> a ProcessInfo3 one, whose fields follow a
    /// <c>uint32</c> version: the process id (<c>uint64</c>), the runtime's cookie (a GUID), the command line, the operating
    /// system, the architecture, the entry assembly and the product version, then from version 1 the runtime identifier.
    /// Fields a later version adds are past these and are ignored.
    /// </summary>
    /// <param name="payload">The payload.</param>
    /// <param name="versioned">Whether it's ProcessInfo3's.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="ZabbixDotNetIpcException">A field runs past the payload.</exception>
    internal static ZabbixDotNetProcessInfo ParseProcessInfo(ReadOnlySpan<byte> payload, bool versioned)
    {
        int at = 0;
        uint version = versioned ? ReadUInt32(payload, ref at) : 0;
        ulong processId = ReadUInt64(payload, ref at);
        Guid cookie = new(Take(payload, ref at, 16));
        string commandLine = ReadString(payload, ref at);
        string os = ReadString(payload, ref at);
        string architecture = ReadString(payload, ref at);
        string entryAssembly = ReadString(payload, ref at);
        string productVersion = ReadString(payload, ref at);
        string? runtimeIdentifier = versioned && version >= 1 ? ReadString(payload, ref at) : null;
        return new ZabbixDotNetProcessInfo(unchecked((long)processId), cookie, commandLine, os, architecture, entryAssembly, productVersion, runtimeIdentifier);
    }

    /// <summary>
    /// Reads a ProcessEnvironment continuation of <paramref name="byteCount"/> bytes (a <c>uint32</c> count of entries, then
    /// each entry a string <c>NAME=VALUE</c>) and keeps <c>OTEL_SERVICE_NAME</c>. Each entry's first eighteen characters' bytes
    /// are compared with those of <c>OTEL_SERVICE_NAME=</c>, so no other entry is decoded; the rest of any other entry is read
    /// into a reused buffer, cleared when the read ends, and dropped.
    /// </summary>
    /// <param name="stream">The connection, after the reply's payload.</param>
    /// <param name="byteCount">The bytes the reply announced.</param>
    /// <param name="cancellationToken">The deadline.</param>
    /// <returns>Whether the variable is set, and its value when it's at most <see cref="MaxServiceNameUnits"/> code units.</returns>
    /// <exception cref="ZabbixDotNetIpcException">An entry runs past the announced bytes.</exception>
    /// <exception cref="EndOfStreamException">The connection closed before the announced bytes.</exception>
    internal static async Task<ZabbixDotNetServiceName> ReadServiceNameAsync(Stream stream, uint byteCount, CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            long left = byteCount;
            if (left == 0) return default;
            uint entries = await ReadUInt32Async(stream, buffer, cancellationToken).ConfigureAwait(false);
            left -= 4;
            ZabbixDotNetServiceName found = default;
            for (uint i = 0; i < entries; i++)
            {
                if (left < 4) throw new ZabbixDotNetIpcException("The environment block's entries run past its announced size.");
                uint units = await ReadUInt32Async(stream, buffer, cancellationToken).ConfigureAwait(false);
                left -= 4;
                long bytes = (long)units * 2;
                if (bytes > left) throw new ZabbixDotNetIpcException("An environment entry runs past the block's announced size.");
                left -= bytes;
                int head = (int)Math.Min(bytes, s_serviceNamePrefix.Length);
                await stream.ReadExactlyAsync(buffer.AsMemory(0, head), cancellationToken).ConfigureAwait(false);
                if (found.IsSet || !buffer.AsSpan(0, head).SequenceEqual(s_serviceNamePrefix.AsSpan()))
                {
                    await SkipAsync(stream, buffer, bytes - head, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                long valueBytes = bytes - head;
                if (valueBytes > (MaxServiceNameUnits + 1) * 2)
                {
                    await SkipAsync(stream, buffer, valueBytes, cancellationToken).ConfigureAwait(false);
                    found = new ZabbixDotNetServiceName(IsSet: true, Value: null);
                    continue;
                }
                await stream.ReadExactlyAsync(buffer.AsMemory(0, (int)valueBytes), cancellationToken).ConfigureAwait(false);
                found = new ZabbixDotNetServiceName(IsSet: true, Value: Decode(buffer.AsSpan(0, (int)valueBytes)));
            }
            await SkipAsync(stream, buffer, left, cancellationToken).ConfigureAwait(false);
            return found;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    // One command on one connection: the request, then the reply's payload.
    private static async Task<byte[]> AskAsync(ZabbixDotNetEndpoint endpoint, byte command, TimeProvider time, CancellationToken cancellationToken)
    {
        Stream stream = await ConnectAsync(endpoint, time, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            await WriteRequestAsync(stream, ProcessCommands, command, cancellationToken).ConfigureAwait(false);
            return await ReadReplyAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    // The value's code units, its terminating NUL dropped: UTF-16LE, which Encoding.Unicode is on every host.
    private static string Decode(ReadOnlySpan<byte> value)
    {
        if (value.Length >= 2 && value[^2] == 0 && value[^1] == 0) value = value[..^2];
        return Encoding.Unicode.GetString(value);
    }

    private static async Task SkipAsync(Stream stream, byte[] buffer, long count, CancellationToken cancellationToken)
    {
        while (count > 0)
        {
            int chunk = (int)Math.Min(count, buffer.Length);
            await stream.ReadExactlyAsync(buffer.AsMemory(0, chunk), cancellationToken).ConfigureAwait(false);
            count -= chunk;
        }
    }

    private static async Task<uint> ReadUInt32Async(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        await stream.ReadExactlyAsync(buffer.AsMemory(0, 4), cancellationToken).ConfigureAwait(false);
        return BinaryPrimitives.ReadUInt32LittleEndian(buffer);
    }

    // A message: the header, whose size counts it, then the payload; refused past what a uint16 size can say.
    private static byte[] Message(byte commandSet, byte commandId, ReadOnlySpan<byte> payload)
    {
        int size = HeaderSize + payload.Length;
        if (size > ushort.MaxValue)
            throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"The request is {size} bytes, more than a message's size can say ({ushort.MaxValue})."));
        byte[] message = new byte[size];
        WriteHeader(message, (ushort)size, commandSet, commandId);
        payload.CopyTo(message.AsSpan(HeaderSize));
        return message;
    }

    private static void WriteByte(ArrayBufferWriter<byte> payload, byte value)
    {
        payload.GetSpan(1)[0] = value;
        payload.Advance(1);
    }

    private static void WriteUInt32(ArrayBufferWriter<byte> payload, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(payload.GetSpan(4), value);
        payload.Advance(4);
    }

    private static void WriteUInt64(ArrayBufferWriter<byte> payload, ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(payload.GetSpan(8), value);
        payload.Advance(8);
    }

    // A string as a request carries it: the count of its UTF-16 code units with the terminating NUL, then the units and the
    // NUL, so the empty string is one NUL ("Payloads": an array of wchar whose last is 0).
    private static void WriteString(ArrayBufferWriter<byte> payload, string text)
    {
        WriteUInt32(payload, (uint)text.Length + 1);
        Span<byte> units = payload.GetSpan((text.Length + 1) * 2);
        int written = Encoding.Unicode.GetBytes(text, units);
        units.Slice(written, 2).Clear();
        payload.Advance(written + 2);
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> payload, ref int at, int count)
    {
        if (count < 0 || at > payload.Length - count)
            throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"A field of {count} bytes at {at} runs past the {payload.Length}-byte payload."));
        ReadOnlySpan<byte> taken = payload.Slice(at, count);
        at += count;
        return taken;
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> payload, ref int at) => BinaryPrimitives.ReadUInt32LittleEndian(Take(payload, ref at, 4));

    private static ulong ReadUInt64(ReadOnlySpan<byte> payload, ref int at) => BinaryPrimitives.ReadUInt64LittleEndian(Take(payload, ref at, 8));

    // A string: a count of UTF-16 code units, its NUL included, then the units; a count of 0 is the empty string.
    private static string ReadString(ReadOnlySpan<byte> payload, ref int at)
    {
        uint units = ReadUInt32(payload, ref at);
        if (units == 0) return string.Empty;
        if (units > (uint)(payload.Length / 2)) throw new ZabbixDotNetIpcException(string.Create(CultureInfo.InvariantCulture, $"A string of {units} code units at {at} runs past the {payload.Length}-byte payload."));
        return Decode(Take(payload, ref at, (int)units * 2));
    }
}

/// <summary>What the environment reader found of <c>OTEL_SERVICE_NAME</c>.</summary>
/// <param name="IsSet">Whether the variable is in the environment.</param>
/// <param name="Value">Its value; <see langword="null"/> when it's unset, or longer than the reader decodes.</param>
internal readonly record struct ZabbixDotNetServiceName(bool IsSet, string? Value);
