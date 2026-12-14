// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;

namespace Community.Zabbix.DotNet;

/// <summary>What a registry scans for diagnostics ports: the scanner, or a test's list.</summary>
internal interface IZabbixDotNetEndpoints
{
    /// <summary>Where the ports are looked for, for the logs.</summary>
    string Directory { get; }

    /// <summary>The ports there now, the agent's own left out.</summary>
    /// <returns>The ports.</returns>
    /// <exception cref="IOException">The directory can't be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">The directory can't be listed.</exception>
    IReadOnlyList<ZabbixDotNetEndpoint> Scan();
}

/// <summary>
/// Finds the diagnostics ports of the .NET processes the agent can reach, by the protocol's own naming
/// (<c>ipc-protocol.md</c>, "Naming and Location Conventions", the patterns Microsoft's client scans with,
/// <c>IpcTransport.cs</c>): on Unix the sockets <c>dotnet-diagnostic-{pid}-{key}-socket</c> in the temporary directory the
/// runtime uses (<c>$TMPDIR</c>, else <c>/tmp</c>), on Windows the pipes <c>dotnet-diagnostic-{pid}</c>. A dsrouter's port,
/// <c>dotnet-diagnostic-dsrouter-…</c>, never matches. Unlike the client's own scan it doesn't walk <c>/proc</c>, which reads
/// every readable process's environment.
/// </summary>
/// <remarks>
/// <para>The agent's own port is left out: its process id, and on Linux its own key, the start time in jiffies of
/// <c>/proc/self/stat</c>, the key the runtime writes. Another socket with the agent's process id and another key belongs to
/// a process in another PID namespace that shares the directory, a sidecar's application, and is kept.</para>
/// <para>Anyone who can write to the directory can make an entry of a runtime's name, so the scan keeps only what may be a
/// socket, with the BCL alone: a link, which could lead the agent to any socket on the host, and a file with content, since a
/// socket's size is zero, are left out. The BCL can't tell an empty file from a socket; the kernel refuses a connect to
/// anything but a socket, and the connect checks the process at the socket's other end
/// (<see cref="ZabbixDotNetIpcClient.ConnectAsync"/>). The scan is a filter, not the check: an entry can change between the
/// two.</para>
/// </remarks>
internal sealed class ZabbixDotNetEndpointScanner : IZabbixDotNetEndpoints
{
    private const string Prefix = "dotnet-diagnostic-";
    private const string SocketSuffix = "-socket";

    private readonly bool _pipes;
    private readonly int _ownProcessId;
    private readonly ulong? _ownKey;

    /// <summary>A scanner of <paramref name="directory"/>.</summary>
    /// <param name="directory">The temporary directory, or <c>\\.\pipe\</c>.</param>
    /// <param name="pipes">Whether the ports are named pipes (Windows).</param>
    /// <param name="ownProcessId">The agent's process id.</param>
    /// <param name="ownKey">
    /// The agent's own socket key when a key tells namespaces apart (Linux); <see langword="null"/> to take every port with the
    /// agent's process id as its own.
    /// </param>
    public ZabbixDotNetEndpointScanner(string directory, bool pipes, int ownProcessId, ulong? ownKey)
    {
        Directory = directory;
        _pipes = pipes;
        _ownProcessId = ownProcessId;
        _ownKey = ownKey;
    }

    /// <inheritdoc/>
    public string Directory { get; }

    /// <summary>The scanner of this process's ports: its temporary directory or the pipes, its id, and on Linux its key.</summary>
    /// <returns>The scanner.</returns>
    public static ZabbixDotNetEndpointScanner ForThisProcess()
        => OperatingSystem.IsWindows()
            ? new ZabbixDotNetEndpointScanner(@"\\.\pipe\", pipes: true, Environment.ProcessId, ownKey: null)
            : new ZabbixDotNetEndpointScanner(Path.GetTempPath(), pipes: false, Environment.ProcessId, OperatingSystem.IsLinux() ? OwnStartInJiffies() : null);

    /// <inheritdoc/>
    public IReadOnlyList<ZabbixDotNetEndpoint> Scan()
    {
        var found = new List<ZabbixDotNetEndpoint>();
        // The pipe namespace is listed whole, as the client lists it; a pattern there is the file system's to honour.
        IEnumerable<string> entries = _pipes ? System.IO.Directory.EnumerateFiles(Directory) : System.IO.Directory.EnumerateFiles(Directory, Prefix + "*");
        foreach (string path in entries)
        {
            string name = Path.GetFileName(path);
            if (_pipes)
            {
                if (!TryReadPipe(name, out int pid) || pid == _ownProcessId) continue;
                found.Add(new ZabbixDotNetEndpoint(pid, name, Key: null, StartOf(pid), IsPipe: true));
                continue;
            }
            if (!TryReadSocket(name, out int processId, out ulong key)) continue;
            if (processId == _ownProcessId && (_ownKey is null || _ownKey == key)) continue;
            if (!MayBeSocket(path)) continue;
            found.Add(new ZabbixDotNetEndpoint(processId, path, key, WrittenAt(path), IsPipe: false));
        }
        return found;
    }

    /// <summary>
    /// Reads a socket's name, <c>dotnet-diagnostic-{pid}-{key}-socket</c>: both numbers digits only, as the client's pattern
    /// <c>^dotnet-diagnostic-(\d+)-(\d+)-socket$</c> takes them.
    /// </summary>
    /// <param name="name">The file's name.</param>
    /// <param name="processId">The process id.</param>
    /// <param name="key">The disambiguation key.</param>
    /// <returns>Whether the name is a runtime's socket.</returns>
    internal static bool TryReadSocket(string name, out int processId, out ulong key)
    {
        processId = 0;
        key = 0;
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(SocketSuffix, StringComparison.Ordinal)) return false;
        ReadOnlySpan<char> middle = name.AsSpan(Prefix.Length, Math.Max(0, name.Length - Prefix.Length - SocketSuffix.Length));
        int dash = middle.IndexOf('-');
        if (dash <= 0) return false;
        ReadOnlySpan<char> pid = middle[..dash];
        ReadOnlySpan<char> start = middle[(dash + 1)..];
        return Digits(pid) && Digits(start)
            && int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out processId)
            && ulong.TryParse(start, NumberStyles.None, CultureInfo.InvariantCulture, out key);
    }

    /// <summary>Reads a pipe's name, <c>dotnet-diagnostic-{pid}</c>, the client's <c>^dotnet-diagnostic-(\d+)$</c>.</summary>
    /// <param name="name">The pipe's name.</param>
    /// <param name="processId">The process id.</param>
    /// <returns>Whether the name is a runtime's pipe.</returns>
    internal static bool TryReadPipe(string name, out int processId)
    {
        processId = 0;
        if (!name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        ReadOnlySpan<char> pid = name.AsSpan(Prefix.Length);
        return Digits(pid) && int.TryParse(pid, NumberStyles.None, CultureInfo.InvariantCulture, out processId);
    }

    /// <summary>
    /// This process's start in jiffies since boot, field 22 of <c>/proc/self/stat</c> (proc(5)), which the runtime writes
    /// as its socket's key on Linux; <see langword="null"/> when it can't be read. The command's name, field 2, is in
    /// parentheses and may hold spaces, so the fields are counted after its closing parenthesis.
    /// </summary>
    /// <returns>The key, or <see langword="null"/>.</returns>
    internal static ulong? OwnStartInJiffies()
    {
        try
        {
            return StartInJiffies(File.ReadAllText("/proc/self/stat"));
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

    /// <summary>Field 22 of a <c>/proc/&lt;pid&gt;/stat</c> line; <see langword="null"/> when the line doesn't have it.</summary>
    /// <param name="stat">The line.</param>
    /// <returns>The start time in jiffies, or <see langword="null"/>.</returns>
    internal static ulong? StartInJiffies(string stat)
    {
        int close = stat.LastIndexOf(')');
        if (close < 0) return null;
        // After the name come field 3 (the state) onwards: field 22 is the 20th of them.
        string[] fields = stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return fields.Length >= 20 && ulong.TryParse(fields[19], NumberStyles.None, CultureInfo.InvariantCulture, out ulong start) ? start : null;
    }

    private static bool Digits(ReadOnlySpan<char> text) => !text.IsEmpty && !text.ContainsAnyExceptInRange('0', '9');

    // Not a link, and empty as a socket is; an entry gone since the listing, or unreadable, is left out.
    private static bool MayBeSocket(string path)
    {
        try
        {
            var entry = new FileInfo(path);
            return entry.LinkTarget is null && entry.Length == 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static DateTimeOffset? WrittenAt(string path)
    {
        try
        {
            return new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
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

    // A pipe carries no time of its own: the process's start tells a reused process id from the first. A process of
    // another account may refuse it, and one that exited since the scan has none.
    private static DateTimeOffset? StartOf(int processId)
    {
        try
        {
            using Process? process = ZabbixDotNetProcesses.Find(processId);
            return process is null ? null : new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
