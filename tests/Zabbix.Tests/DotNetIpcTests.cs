// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Time.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// The package's own client of the diagnostics port, written from the protocol's documentation (<c>ipc-protocol.md</c>):
/// headers written and read, ProcessInfo3 and ProcessInfo2 payloads laid out as the document lays them out, the fall back from
/// the one to the other on a runtime that doesn't know ProcessInfo3, an error reply's <c>HRESULT</c>, payloads that run short,
/// the environment reader that keeps one variable, a probe's deadline on the agent's clock, the session's CollectTracing2 and
/// CollectTracing3 requests byte for byte, its id and the events after it, and StopTracing; on Windows, a pipe opened at the
/// identification level. A fake port, a Unix domain socket (a named pipe on Windows), answers as a runtime does.
/// </summary>
public sealed class DotNetIpcTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_request_s_header_is_the_magic_its_size_its_command_and_a_reserved_zero()
    {
        byte[] header = new byte[ZabbixDotNetIpcClient.HeaderSize];

        ZabbixDotNetIpcClient.WriteHeader(header, 20, ZabbixDotNetIpcClient.ProcessCommands, ZabbixDotNetIpcClient.ProcessInfo3);

        Assert.Equal("DOTNET_IPC_V1\0"u8.ToArray(), header[..14]);
        Assert.Equal([20, 0, 0x04, 0x08, 0, 0], header[14..]);
        Assert.Equal((20, (byte)0x04, (byte)0x08), ZabbixDotNetIpcClient.ReadHeader(header));
    }

    [Fact]
    public void A_reply_without_the_magic_or_shorter_than_a_header_is_refused()
    {
        byte[] wrong = Reply(ZabbixDotNetIpcClient.Ok, []);
        wrong[0] = (byte)'X';
        byte[] short_ = Reply(ZabbixDotNetIpcClient.Ok, []);
        BinaryPrimitives.WriteUInt16LittleEndian(short_.AsSpan(14), 19);

        Assert.Throws<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ReadHeader(wrong));
        Assert.Throws<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ReadHeader(short_));
    }

    [Fact]
    public void ProcessInfo3_is_read_field_by_field_and_a_later_version_s_fields_are_ignored()
    {
        var cookie = Guid.NewGuid();
        byte[] payload = [.. ProcessInfo(2, 4120, cookie, "/usr/bin/dotnet /app/Billing.dll", "Linux", "arm64", "Billing", "8.0.11+abc", "linux-arm64"), .. String("a field of version 2")];

        ZabbixDotNetProcessInfo info = ZabbixDotNetIpcClient.ParseProcessInfo(payload, versioned: true);

        Assert.Equal(new ZabbixDotNetProcessInfo(4120, cookie, "/usr/bin/dotnet /app/Billing.dll", "Linux", "arm64", "Billing", "8.0.11+abc", "linux-arm64"), info);
        Assert.Equal(("8.0.11", 8), (info.RuntimeVersion, info.RuntimeMajor));
    }

    [Fact]
    public void ProcessInfo2_has_no_version_and_no_runtime_identifier_and_an_empty_string_is_empty()
    {
        var cookie = Guid.NewGuid();

        ZabbixDotNetProcessInfo info = ZabbixDotNetIpcClient.ParseProcessInfo(ProcessInfo(null, 77, cookie, "x", "Windows", "x64", string.Empty, "10.0.0-rc.2.25502.107", null), versioned: false);

        Assert.Equal((77L, cookie, string.Empty, (string?)null), (info.ProcessId, info.RuntimeCookie, info.EntryAssembly, info.RuntimeIdentifier));
        Assert.Equal(("10.0.0-rc.2.25502.107", 10), (info.RuntimeVersion, info.RuntimeMajor));
    }

    [Fact]
    public void A_payload_whose_field_runs_past_its_end_is_refused()
    {
        byte[] whole = ProcessInfo(1, 1, Guid.NewGuid(), "cmd", "Linux", "x64", "App", "8.0.0", "linux-x64");

        Assert.Throws<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ParseProcessInfo(whole.AsSpan(0, whole.Length - 3), versioned: true));
        Assert.Throws<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ParseProcessInfo(whole.AsSpan(0, 10), versioned: true));
    }

    [Fact]
    public async Task A_runtime_that_doesn_t_know_ProcessInfo3_is_asked_ProcessInfo2_on_a_new_connection()
    {
        var cookie = Guid.NewGuid();
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(request => request.CommandId == ZabbixDotNetIpcClient.ProcessInfo3
            ? ErrorReply(ZabbixDotNetIpcClient.UnknownCommand)
            : Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(null, 31, cookie, "cmd", "Linux", "x64", "Legacy", "7.0.20", null)));

        ZabbixDotNetProcessInfo info = await ZabbixDotNetIpcClient.ProcessInfoAsync(port.Endpoint, TimeProvider.System, Ct);

        Assert.Equal(("Legacy", "7.0.20", 7), (info.EntryAssembly, info.RuntimeVersion, info.RuntimeMajor));
        Assert.Equal([(byte)0x08, (byte)0x04], port.Commands);
    }

    [Fact]
    public async Task An_error_reply_carries_its_HRESULT_and_a_runtime_that_knows_neither_command_is_older_than_NET_6()
    {
        await using FakeDiagnosticsPort failing = FakeDiagnosticsPort.Start(_ => ErrorReply(unchecked((int)0x80004005)));
        await using FakeDiagnosticsPort old = FakeDiagnosticsPort.Start(_ => ErrorReply(ZabbixDotNetIpcClient.UnknownCommand));

        ZabbixDotNetIpcException failed = await Assert.ThrowsAsync<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ProcessInfoAsync(failing.Endpoint, TimeProvider.System, Ct));
        ZabbixDotNetIpcException unknown = await Assert.ThrowsAsync<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ProcessInfoAsync(old.Endpoint, TimeProvider.System, Ct));

        Assert.Equal(unchecked((int)0x80004005), failed.HResult);
        Assert.False(failed.IsUnknownCommand);
        Assert.True(unknown.IsUnknownCommand);
        Assert.Equal(2, old.Commands.Count);
    }

    [Fact]
    public async Task The_environment_reader_keeps_OTEL_SERVICE_NAME_from_a_block_full_of_other_variables()
    {
        byte[] block = EnvironmentBlock(["PATH=/usr/bin", "DB_PASSWORD=hunter2", "OTEL_SERVICE_NAME=orders-api", "OTEL_SERVICE_NAMES=other", "HOME=/root"]);

        ZabbixDotNetServiceName found = await ZabbixDotNetIpcClient.ReadServiceNameAsync(new MemoryStream(block), (uint)block.Length, Ct);

        Assert.Equal(new ZabbixDotNetServiceName(true, "orders-api"), found);
    }

    [Fact]
    public async Task The_environment_reader_finds_nothing_when_the_variable_is_absent_and_reads_to_the_block_s_end()
    {
        byte[] block = EnvironmentBlock(["OTEL_SERVICE=x", "otel_service_name=lower", "A=b"]);
        var stream = new MemoryStream([.. block, .. "next"u8]);

        ZabbixDotNetServiceName found = await ZabbixDotNetIpcClient.ReadServiceNameAsync(stream, (uint)block.Length, Ct);

        Assert.Equal(default, found);
        Assert.Equal(block.Length, stream.Position);                                       // the announced bytes, and no more
    }

    [Fact]
    public async Task A_service_name_longer_than_the_reader_decodes_is_set_and_has_no_value()
    {
        byte[] block = EnvironmentBlock(["OTEL_SERVICE_NAME=" + new string('x', ZabbixDotNetIpcClient.MaxServiceNameUnits + 1)]);

        ZabbixDotNetServiceName found = await ZabbixDotNetIpcClient.ReadServiceNameAsync(new MemoryStream(block), (uint)block.Length, Ct);

        Assert.Equal(new ZabbixDotNetServiceName(true, null), found);
    }

    [Fact]
    public async Task An_entry_that_runs_past_the_announced_block_is_refused()
    {
        byte[] block = EnvironmentBlock(["A=b", "OTEL_SERVICE_NAME=orders"]);

        await Assert.ThrowsAsync<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ReadServiceNameAsync(new MemoryStream(block), (uint)block.Length - 6, Ct));
    }

    [Fact]
    public async Task An_environment_larger_than_the_agent_reads_is_refused_before_it_is_read()
    {
        byte[] payload = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, ZabbixDotNetIpcClient.MaxEnvironmentBytes + 1);
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, payload));

        ZabbixDotNetIpcException refused = await Assert.ThrowsAsync<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ServiceNameAsync(port.Endpoint, TimeProvider.System, Ct));

        Assert.Contains("more than the", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_probe_reads_the_facts_and_the_service_name_each_command_on_its_own_connection()
    {
        var cookie = Guid.NewGuid();
        byte[] block = EnvironmentBlock(["OTEL_SERVICE_NAME=billing", "SECRET=x"]);
        byte[] environment = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(environment, (uint)block.Length);
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(request => request.CommandId == ZabbixDotNetIpcClient.ProcessEnvironment
            ? [.. Reply(ZabbixDotNetIpcClient.Ok, environment), .. block]
            : Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(1, 4120, cookie, "cmd", "Linux", "x64", "Billing", "9.0.4", "linux-x64")));
        var probe = new ZabbixDotNetIpcProbe(TimeProvider.System, TimeSpan.FromSeconds(10));

        ZabbixDotNetProbeResult result = await probe.ProbeAsync(port.Endpoint, Ct);

        Assert.Equal((4120L, "billing", (Exception?)null), (result.Info.ProcessId, result.ServiceName.Value, result.EnvironmentFailure));
        Assert.Equal([(byte)0x08, (byte)0x02], port.Commands);
    }

    [Fact]
    public async Task A_port_that_accepts_and_never_answers_times_out_on_the_agent_s_clock()
    {
        var time = new FakeTimeProvider();
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ =>
        {
            heard.TrySetResult();
            return null;                                                                // holds the reply
        });
        var probe = new ZabbixDotNetIpcProbe(time, TimeSpan.FromSeconds(1));

        Task<ZabbixDotNetProbeResult> probing = probe.ProbeAsync(port.Endpoint, Ct);
        await heard.Task.WaitAsync(DotNetTesting.Guard, Ct);
        time.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<TimeoutException>(() => probing.WaitAsync(DotNetTesting.Guard, Ct));
    }

    [Fact]
    public async Task A_runtime_is_alive_while_its_cookie_answers_and_exited_when_another_answers_or_its_socket_is_gone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A pipe that is gone can't refuse; Windows tells by the process table.");
        var cookie = Guid.NewGuid();
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(1, 9, cookie, "c", "Linux", "x64", "A", "8.0.1", "r")));
        var probe = new ZabbixDotNetIpcProbe(TimeProvider.System, TimeSpan.FromSeconds(10));
        ZabbixDotNetEndpoint gone = port.Endpoint with { Address = port.Endpoint.Address + "-gone" };

        Assert.Equal(ZabbixDotNetLiveness.Alive, await probe.CheckAsync(port.Endpoint, cookie, Ct));
        Assert.Equal(ZabbixDotNetLiveness.Exited, await probe.CheckAsync(port.Endpoint, Guid.NewGuid(), Ct));
        Assert.Equal(ZabbixDotNetLiveness.Exited, await probe.CheckAsync(gone, cookie, Ct));
    }

    [Fact]
    public async Task A_session_before_NET_9_is_CollectTracing2_with_no_rundown_and_each_provider_s_keywords_level_name_and_arguments()
    {
        ZabbixDotNetSessionPlan plan = ZabbixDotNetSessionPlan.For(8, DotNetTesting.Settings(options => options.MeterNames.Add("Orders")), countersForced: false);
        string client = plan.Providers[1].Arguments["ClientId"];
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, UInt64(7)));

        (_, Stream events) = await ZabbixDotNetIpcClient.CollectTracingAsync(port.Endpoint, plan, TimeProvider.System, Ct);
        await events.DisposeAsync();

        byte[] expected = Request(0x02, 0x03,
        [
            .. UInt32(16), .. UInt32(1),                                                  // circularBufferMB, format: nettrace
            0,                                                                           // requestRundown: no
            .. UInt32(2),
            .. UInt64(0x3), .. UInt32(4), .. Utf16("System.Runtime"), .. Utf16("EventCounterIntervalSec=10"),
            .. UInt64(0x2), .. UInt32(4), .. Utf16("System.Diagnostics.Metrics"),
            .. Utf16("SessionId=SHARED;Metrics=Microsoft.AspNetCore.Hosting,Microsoft.AspNetCore.Server.Kestrel,System.Net.Http,Orders;RefreshInterval=10;MaxTimeSeries=1000;MaxHistograms=20;ClientId=" + client),
        ]);
        Assert.Equal(expected, Assert.Single(port.Requests));
    }

    [Fact]
    public async Task From_NET_9_a_session_is_CollectTracing3_without_stack_walks_and_a_provider_without_arguments_sends_an_empty_string()
    {
        ZabbixDotNetSessionPlan plan = ZabbixDotNetSessionPlan.For(10, DotNetTesting.Settings(options => options.IncludeDefaultMeters = false), countersForced: false);
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, UInt64(7)));

        (_, Stream events) = await ZabbixDotNetIpcClient.CollectTracingAsync(port.Endpoint, plan, TimeProvider.System, Ct);
        await events.DisposeAsync();

        byte[] expected = Request(0x02, 0x04,
        [
            .. UInt32(16), .. UInt32(1),
            0, 0,                                                                        // requestRundown, requestStackwalk: no
            .. UInt32(1),
            .. UInt64(0x3), .. UInt32(4), .. Utf16("System.Runtime"), .. Utf16(string.Empty),
        ]);
        Assert.Equal(expected, Assert.Single(port.Requests));
    }

    [Fact]
    public void A_key_or_a_value_that_holds_a_semicolon_or_an_equals_sign_is_quoted_and_a_message_past_its_size_is_refused()
    {
        string text = ZabbixDotNetIpcClient.ArgumentsText(new Dictionary<string, string> { ["Metrics"] = "Odd=Name,Orders", ["a;b"] = "c", ["Plain"] = "x" });
        ZabbixDotNetSessionPlan huge = ZabbixDotNetSessionPlan.For(10, DotNetTesting.Settings(options =>
        {
            for (int i = 0; i < 400; i++) options.MeterNames.Add($"Meter{i:D3}." + new string('m', 100));
        }), countersForced: false);

        Assert.Equal("Metrics=\"Odd=Name,Orders\";\"a;b\"=c;Plain=x", text);
        Assert.Contains("more than a message's size can say", Assert.Throws<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.CollectTracingRequest(huge)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_s_start_reads_its_id_and_hands_on_its_connection_at_the_first_byte_of_its_events()
    {
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => [.. Reply(ZabbixDotNetIpcClient.Ok, UInt64(0x1122334455667788)), .. "Nettrace!"u8]);

        (ulong session, Stream events) = await ZabbixDotNetIpcClient.CollectTracingAsync(port.Endpoint, ZabbixDotNetSessionPlan.For(10, DotNetTesting.Settings(), false), TimeProvider.System, Ct);
        using var read = new MemoryStream();
        await using (events) await events.CopyToAsync(read, Ct);

        Assert.Equal(0x1122334455667788UL, session);
        Assert.Equal("Nettrace!"u8.ToArray(), read.ToArray());
    }

    [Fact]
    public async Task A_session_whose_runtime_never_answers_its_start_fails_at_the_start_deadline()
    {
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => null);    // the request is read and never answered
        var time = new FakeTimeProvider();
        var sessions = new ZabbixDotNetEventPipeSessions(time);

        Task<IZabbixDotNetSession> start = sessions.StartAsync(port.Endpoint, ZabbixDotNetSessionPlan.For(10, DotNetTesting.Settings(), false), _ => { }, Ct);
        time.Advance(ZabbixDotNetEventPipeSessions.StartDeadline);

        TimeoutException late = await Assert.ThrowsAsync<TimeoutException>(() => start.WaitAsync(DotNetTesting.Guard, Ct));
        Assert.IsAssignableFrom<OperationCanceledException>(late.InnerException);
    }

    [Fact]
    public async Task A_pipe_that_accepts_no_connection_fails_at_the_connect_deadline_saying_so()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A diagnostics port is a named pipe on Windows only.");
        var time = new FakeTimeProvider();
        var missing = new ZabbixDotNetEndpoint(Environment.ProcessId, "zbx-" + Guid.NewGuid().ToString("N")[..8], null, DateTimeOffset.UnixEpoch, IsPipe: true);

        Task<ZabbixDotNetProcessInfo> asked = ZabbixDotNetIpcClient.ProcessInfoAsync(missing, time, Ct);
        time.Advance(ZabbixDotNetIpcClient.ConnectDeadline);

        TimeoutException late = await Assert.ThrowsAsync<TimeoutException>(() => asked.WaitAsync(DotNetTesting.Guard, Ct));
        Assert.Contains("accepted no connection within 5 seconds", late.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_whose_stream_has_ended_stops_without_StopTracing()
    {
        // The stream ends with the reply, as when the process exits: a stop to its pipe would wait out the deadline.
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, UInt64(42)));
        IZabbixDotNetSession session = await new ZabbixDotNetEventPipeSessions(TimeProvider.System).StartAsync(port.Endpoint, ZabbixDotNetSessionPlan.For(10, DotNetTesting.Settings(), false), _ => { }, Ct);
        await Task.WhenAny(session.Completion).WaitAsync(DotNetTesting.Guard, Ct);

        await session.DisposeAsync();

        Assert.DoesNotContain(ZabbixDotNetIpcClient.StopTracing, port.Commands);
    }

    [Fact]
    public async Task A_session_s_disposal_ends_once_its_reading_thread_has()
    {
        // The stream stays open and quiet: only the session's close ends the read.
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, UInt64(42)), holdOpen: true);
        IZabbixDotNetSession session = await new ZabbixDotNetEventPipeSessions(TimeProvider.System).StartAsync(port.Endpoint, ZabbixDotNetSessionPlan.For(10, DotNetTesting.Settings(), false), _ => { }, Ct);

        await session.DisposeAsync().AsTask().WaitAsync(DotNetTesting.Guard, Ct);

        Assert.True(session.Completion.IsCompleted);
    }

    [Fact]
    public async Task A_runtime_that_refuses_the_session_answers_its_HRESULT()
    {
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => ErrorReply(unchecked((int)0x80131515)));

        ZabbixDotNetIpcException refused = await Assert.ThrowsAsync<ZabbixDotNetIpcException>(
            () => ZabbixDotNetIpcClient.CollectTracingAsync(port.Endpoint, ZabbixDotNetSessionPlan.For(9, DotNetTesting.Settings(), false), TimeProvider.System, Ct));

        Assert.Equal(unchecked((int)0x80131515), refused.HResult);
    }

    [Fact]
    public async Task A_stop_is_StopTracing_with_the_session_s_id_on_a_connection_of_its_own_and_its_error_reply_throws()
    {
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(request => request.Message.Length == 28 && request.Message[20] == 0x88
            ? Reply(ZabbixDotNetIpcClient.Ok, UInt64(0x1122334455667788))
            : ErrorReply(unchecked((int)0x80004005)));

        await ZabbixDotNetIpcClient.StopTracingAsync(port.Endpoint, 0x1122334455667788, TimeProvider.System, Ct);
        ZabbixDotNetIpcException failed = await Assert.ThrowsAsync<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.StopTracingAsync(port.Endpoint, 42, TimeProvider.System, Ct));

        Assert.Equal(Request(0x02, 0x01, UInt64(0x1122334455667788)), port.Requests[0]);
        Assert.Equal(unchecked((int)0x80004005), failed.HResult);
    }

    [Fact]
    public async Task A_socket_another_process_holds_under_a_port_s_name_is_refused_before_any_command()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A Windows port is a named pipe, whose server's process has a test of its own.");
        // The test's own process listens, under a name that gives another process: a port planted for that process.
        int named = Environment.ProcessId + 1;
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(1, (ulong)named, Guid.NewGuid(), "c", "Linux", "x64", "A", "8.0.1", "r")), named);

        ZabbixDotNetIpcException refused = await Assert.ThrowsAsync<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ProcessInfoAsync(port.Endpoint, TimeProvider.System, Ct));

        Assert.Equal(Environment.ProcessId, refused.PeerProcessId);
        Assert.Empty(port.Commands);
    }

    [Fact]
    public async Task A_socket_the_named_process_holds_is_used()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A Windows port is a named pipe.");
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(1, 9, Guid.NewGuid(), "c", "Linux", "x64", "A", "8.0.1", "r")));
        int? peer;
        // The port answers one connection at a time: this one closes before the agent's.
        using (var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(port.Endpoint.Address), Ct);
            peer = ZabbixDotNetIpcClient.PeerProcessId(socket);
        }

        Assert.Equal(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? Environment.ProcessId : null, peer);
        Assert.Equal(9L, (await ZabbixDotNetIpcClient.ProcessInfoAsync(port.Endpoint, TimeProvider.System, Ct)).ProcessId);
    }

    // The Windows counterpart of the socket's peer: the fake's pipe server is this test's own process, and the port's name
    // gives this process, so the agent may ask it. The attribute is for the analyzer, which doesn't read SkipUnless.
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task A_pipe_the_named_process_serves_is_used()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A diagnostics port is a named pipe on Windows only.");
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(1, 9, Guid.NewGuid(), "c", "Windows", "x64", "A", "10.0.1", "win-x64")));
        int server;
        using (var pipe = new NamedPipeClientStream(".", port.Endpoint.Address, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
        {
            await pipe.ConnectAsync(Ct);
            server = ZabbixDotNetIpcClient.ServerProcessId(pipe);
        }

        Assert.Equal(Environment.ProcessId, server);
        Assert.Equal(9L, (await ZabbixDotNetIpcClient.ProcessInfoAsync(port.Endpoint, TimeProvider.System, Ct)).ProcessId);
    }

    // Anyone who may create a pipe can create one of a runtime's name, so the name alone doesn't say who serves it.
    [Fact]
    public async Task A_pipe_another_process_serves_under_a_port_s_name_is_refused_before_any_command()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A diagnostics port is a named pipe on Windows only.");
        // The test's own process serves, under a name that gives another process: a port planted for that process.
        int named = Environment.ProcessId + 1;
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(1, (ulong)named, Guid.NewGuid(), "c", "Windows", "x64", "A", "10.0.1", "win-x64")), named);

        ZabbixDotNetIpcException refused = await Assert.ThrowsAsync<ZabbixDotNetIpcException>(() => ZabbixDotNetIpcClient.ProcessInfoAsync(port.Endpoint, TimeProvider.System, Ct));

        Assert.Equal(Environment.ProcessId, refused.PeerProcessId);
        Assert.Empty(port.Commands);
    }

    // The sidecar's peer, 0, needs a process in a PID namespace the agent's can't see: the rule is tested, not the kernel.
    [Theory]
    [InlineData(4120, 4120, true, true)]
    [InlineData(4120, 4120, false, true)]
    [InlineData(0, 1, true, true)]                                                          // a sidecar's application, which Linux gives as 0
    [InlineData(0, 1, false, false)]                                                        // macOS has no namespaces: 0 is no process
    [InlineData(31337, 7, true, true)]                                                      // seen from the host: its own id, the last NSpid, is the name's
    [InlineData(31337, 8, true, false)]
    [InlineData(4121, 4120, true, false)]
    [InlineData(4121, 4120, false, false)]
    public void A_socket_s_peer_is_the_named_process_by_its_id_its_own_namespace_s_id_or_on_Linux_none(int peer, int named, bool linux, bool used)
        => Assert.Equal(used, ZabbixDotNetIpcClient.IsNamedProcess(peer, named, linux ? id => id == 31337 ? 7 : id : null));

    [Theory]
    [InlineData("NSpid:\t31337\t7", 7)]
    [InlineData("NSpid:\t4120", 4120)]
    [InlineData("NSpid:", null)]
    [InlineData("NSpid:\tx", null)]
    public void A_process_s_id_in_its_own_namespace_is_the_last_on_its_NSpid_line(string line, int? id)
        => Assert.Equal(id, ZabbixDotNetIpcClient.LastNamespaceId(line));

    [Fact]
    public async Task A_pipe_is_opened_at_the_identification_level_so_its_server_can_t_act_as_the_agent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A diagnostics port is a named pipe on Windows only.");
        await using FakeDiagnosticsPort port = FakeDiagnosticsPort.Start(_ => Reply(ZabbixDotNetIpcClient.Ok, ProcessInfo(1, 9, Guid.NewGuid(), "c", "Windows", "x64", "A", "10.0.1", "win-x64")));

        await ZabbixDotNetIpcClient.ProcessInfoAsync(port.Endpoint, TimeProvider.System, Ct);

        // Identification lets the server learn who the client is and nothing more: it holds an identification token, or is
        // refused the impersonation outright (None). Impersonation or Delegation would let it act as the agent.
        Assert.True(Assert.Single(port.ClientLevels) < TokenImpersonationLevel.Impersonation, $"the server could act as the client at {port.ClientLevels[0]}");
    }

    // ---- the protocol's layout, written here from ipc-protocol.md ----

    // A request: the header, its size counting it, the command set and id, and the payload.
    internal static byte[] Request(byte commandSet, byte commandId, byte[] payload)
    {
        byte[] header = new byte[ZabbixDotNetIpcClient.HeaderSize];
        ZabbixDotNetIpcClient.WriteHeader(header, (ushort)(ZabbixDotNetIpcClient.HeaderSize + payload.Length), commandSet, commandId);
        return [.. header, .. payload];
    }

    internal static byte[] UInt32(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    internal static byte[] UInt64(ulong value)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return bytes;
    }

    // A request's string: its code units' count with the terminating NUL, then the units and the NUL; the empty string is one NUL.
    internal static byte[] Utf16(string text) => [.. UInt32((uint)text.Length + 1), .. Encoding.Unicode.GetBytes(text + "\0")];

    internal static byte[] Reply(byte commandId, byte[] payload)
    {
        byte[] header = new byte[ZabbixDotNetIpcClient.HeaderSize];
        ZabbixDotNetIpcClient.WriteHeader(header, (ushort)(ZabbixDotNetIpcClient.HeaderSize + payload.Length), ZabbixDotNetIpcClient.ServerCommands, commandId);
        return [.. header, .. payload];
    }

    internal static byte[] ErrorReply(int hresult)
    {
        byte[] payload = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(payload, hresult);
        return Reply(ZabbixDotNetIpcClient.Error, payload);
    }

    // A string: its code units' count, the NUL included, then the units; the empty string is a count of 0.
    internal static byte[] String(string text)
    {
        if (text.Length == 0) return [0, 0, 0, 0];
        byte[] units = Encoding.Unicode.GetBytes(text + "\0");
        byte[] count = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(count, (uint)(units.Length / 2));
        return [.. count, .. units];
    }

    internal static byte[] ProcessInfo(uint? version, ulong pid, Guid cookie, string commandLine, string os, string architecture, string entry, string product, string? rid)
    {
        var payload = new List<byte>();
        if (version is { } v)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, v);
            payload.AddRange(bytes);
        }
        byte[] id = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(id, pid);
        payload.AddRange(id);
        payload.AddRange(cookie.ToByteArray());
        foreach (string text in new[] { commandLine, os, architecture, entry, product }) payload.AddRange(String(text));
        if (rid is not null) payload.AddRange(String(rid));
        return [.. payload];
    }

    // The ProcessEnvironment continuation: a count of entries, then each NAME=VALUE as a string.
    internal static byte[] EnvironmentBlock(string[] entries)
    {
        byte[] count = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(count, (uint)entries.Length);
        return [.. count, .. entries.SelectMany(String)];
    }
}

/// <summary>
/// A diagnostics port a test serves: a Unix domain socket in the temporary directory, or a named pipe on Windows. Each
/// connection's request, its header and its payload, is read and answered with what <c>reply</c> gives, or held open when it
/// gives nothing; on Windows the pipe's server then records the level at which the client let it act as the client.
/// </summary>
internal sealed class FakeDiagnosticsPort : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly List<byte> _commands = [];
    private readonly List<byte[]> _requests = [];
    private readonly List<TokenImpersonationLevel> _levels = [];
    private readonly Func<FakeRequest, byte[]?> _reply;
    private readonly Socket? _listener;
    private readonly Task _serving;
    private readonly List<IAsyncDisposable> _held = [];
    private readonly List<Task> _answering = [];
    private readonly bool _holdOpen;

    private FakeDiagnosticsPort(Func<FakeRequest, byte[]?> reply, int processId, bool holdOpen)
    {
        _reply = reply;
        _holdOpen = holdOpen;
        string name = "zbx-" + Guid.NewGuid().ToString("N")[..8];
        if (OperatingSystem.IsWindows())
        {
            Endpoint = new ZabbixDotNetEndpoint(processId, name, null, DateTimeOffset.UnixEpoch, IsPipe: true);
            _serving = ServePipesAsync(name);
            return;
        }
        string path = Path.Combine(Path.GetTempPath(), name);
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(path));
        _listener.Listen(16);
        Endpoint = new ZabbixDotNetEndpoint(processId, path, 1, DateTimeOffset.UnixEpoch, IsPipe: false);
        _serving = ServeSocketsAsync(_listener);
    }

    public ZabbixDotNetEndpoint Endpoint { get; }

    /// <summary>The command ids asked, in order.</summary>
    public IReadOnlyList<byte> Commands
    {
        get
        {
            lock (_commands) return [.. _commands];
        }
    }

    /// <summary>The requests, each its header and payload, in order.</summary>
    public IReadOnlyList<byte[]> Requests
    {
        get
        {
            lock (_commands) return [.. _requests];
        }
    }

    /// <summary>On Windows, the level each pipe client let the server act as it at, in order.</summary>
    public IReadOnlyList<TokenImpersonationLevel> ClientLevels
    {
        get
        {
            lock (_commands) return [.. _levels];
        }
    }

    /// <summary>
    /// A port served by the test's own process, under its process id unless <paramref name="processId"/> names another; with
    /// <paramref name="holdOpen"/>, each connection stays open after its reply, as a session's stream does.
    /// </summary>
    public static FakeDiagnosticsPort Start(Func<FakeRequest, byte[]?> reply, int? processId = null, bool holdOpen = false) => new(reply, processId ?? Environment.ProcessId, holdOpen);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener?.Dispose();
        try { await _serving.WaitAsync(DotNetTesting.Guard); }
        catch (OperationCanceledException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        Task[] answering;
        lock (_answering) answering = [.. _answering];
        await Task.WhenAll(answering).WaitAsync(DotNetTesting.Guard);
        IAsyncDisposable[] held;
        lock (_held) held = [.. _held];
        foreach (IAsyncDisposable connection in held) await connection.DisposeAsync();
        if (!OperatingSystem.IsWindows()) File.Delete(Endpoint.Address);
        _stop.Dispose();
    }

    private async Task ServeSocketsAsync(Socket listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket accepted = await listener.AcceptAsync(_stop.Token);
            var connection = new NetworkStream(accepted, ownsSocket: true);
            try
            {
                await AnswerAsync(connection);
            }
            catch (EndOfStreamException)
            {
                await connection.DisposeAsync();                                         // closed before its request, as the agent closes a port another process holds
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Each connection's answer owns its pipe and disposes it, or holds it for the port to dispose; the port awaits every answer when it stops.")]
    private async Task ServePipesAsync(string name)
    {
        while (!_stop.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            try
            {
                await pipe.WaitForConnectionAsync(_stop.Token);
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }
            // Each connection is answered on its own, as a runtime's server answers them: a client may hold one, a session's
            // stream, while it opens another, its stop.
            lock (_answering) _answering.Add(AnswerPipeAsync(pipe));
        }
    }

    private async Task AnswerPipeAsync(NamedPipeServerStream pipe)
    {
        try
        {
            await AnswerAsync(pipe);
        }
        catch (Exception ended) when (ended is IOException or OperationCanceledException or ObjectDisposedException)
        {
            await pipe.DisposeAsync();                                                   // the client went, or the port stops
        }
    }

    private async Task AnswerAsync(Stream connection)
    {
        byte[] header = new byte[ZabbixDotNetIpcClient.HeaderSize];
        await connection.ReadExactlyAsync(header, _stop.Token);
        byte[] payload = new byte[Math.Max(0, BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(14)) - ZabbixDotNetIpcClient.HeaderSize)];
        await connection.ReadExactlyAsync(payload, _stop.Token);
        byte[] message = [.. header, .. payload];
        lock (_commands)
        {
            _commands.Add(header[17]);
            _requests.Add(message);
        }
        // A pipe's server may act as its client once it has read from it, at the level the client allowed (Identification: who
        // it is, and nothing done as it).
        if (OperatingSystem.IsWindows() && connection is NamedPipeServerStream pipe)
        {
            TokenImpersonationLevel level = ClientLevel(pipe);
            lock (_commands) _levels.Add(level);
        }
        if (_reply(new FakeRequest(header[16], header[17], message)) is not { } reply)
        {
            lock (_held) _held.Add(connection);
            return;
        }
        await connection.WriteAsync(reply, _stop.Token);
        await connection.FlushAsync(_stop.Token);
        if (_holdOpen)
        {
            lock (_held) _held.Add(connection);
            return;
        }
        // A pipe's server waits for its client to read the reply before it closes, as the pipe's documentation asks before a
        // disconnect (FlushFileBuffers, which WaitForPipeDrain is; a flush only empties the stream's own buffer). A
        // socket's close leaves what was written readable.
        if (OperatingSystem.IsWindows() && connection is NamedPipeServerStream drained) drained.WaitForPipeDrain();
        await connection.DisposeAsync();
    }

    // The level the pipe's client let the server act as it at: the token the server holds while it runs as the client. A
    // client that allowed only Identification may have the impersonation refused outright (an unelevated server is), which
    // is the same answer, a server that can't act as it: None, and the connection is still answered.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static TokenImpersonationLevel ClientLevel(NamedPipeServerStream pipe)
    {
        TokenImpersonationLevel level = TokenImpersonationLevel.None;
        try
        {
            pipe.RunAsClient(() =>
            {
                using WindowsIdentity? client = WindowsIdentity.GetCurrent(ifImpersonating: true);
                level = client?.ImpersonationLevel ?? TokenImpersonationLevel.None;
            });
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            level = TokenImpersonationLevel.None;
        }
        return level;
    }
}

/// <summary>A request a fake port read: its command, and the whole message, header and payload.</summary>
/// <param name="CommandSet">The command set.</param>
/// <param name="CommandId">The command.</param>
/// <param name="Message">The message's bytes.</param>
internal readonly record struct FakeRequest(byte CommandSet, byte CommandId, byte[] Message);
