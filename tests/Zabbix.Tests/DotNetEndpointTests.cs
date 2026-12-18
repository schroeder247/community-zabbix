// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.Sockets;
using Community.Zabbix.DotNet;

namespace Community.Zabbix.Tests;

/// <summary>
/// The scan for diagnostics ports by the protocol's naming: a runtime's socket <c>dotnet-diagnostic-{pid}-{key}-socket</c>, a
/// pipe <c>dotnet-diagnostic-{pid}</c>, never a dsrouter's; the agent's own port left out, by its process id and on Linux its
/// key, so another namespace's process with the agent's id is kept; a port in a folder whose path holds a comma or a space
/// kept, since the agent connects to the exact path itself; and a link or a file with content named like a port left out, since
/// a port is a socket.
/// </summary>
public sealed class DotNetEndpointTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("zbx-ports-");

    public void Dispose() => _directory.Delete(recursive: true);

    // A port's process may exit between the scan and the read of its start, the usual case for a short-lived tool: the
    // lookup answers none. The .NET 11 build asks Process.TryGetProcessById, which throws nothing for a process that is gone;
    // the .NET 10 build catches what GetProcessById throws (docs/adr/0029-target-frameworks.md).
    [Fact]
    public void A_process_that_is_gone_is_found_as_none_and_on_dotnet_11_without_an_exception()
    {
        int thread = Environment.CurrentManagedThreadId;
        int thrown = 0;
        void Count(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
        {
            if (Environment.CurrentManagedThreadId == thread) Interlocked.Increment(ref thrown);
        }

        AppDomain.CurrentDomain.FirstChanceException += Count;
        try
        {
            Assert.Null(ZabbixDotNetProcesses.Find(int.MaxValue));
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Count;
        }

#if NET11_0_OR_GREATER
        Assert.Equal(0, thrown);
#else
        Assert.NotEqual(0, thrown);
#endif
    }

    [Fact]
    public void A_running_process_is_found()
    {
        using System.Diagnostics.Process? self = ZabbixDotNetProcesses.Find(Environment.ProcessId);

        Assert.Equal(Environment.ProcessId, self?.Id);
    }

    [Theory]
    [InlineData("dotnet-diagnostic-1234-56789-socket", true, 1234, 56789UL)]
    [InlineData("dotnet-diagnostic-1-0-socket", true, 1, 0UL)]
    [InlineData("dotnet-diagnostic-dsrouter-1234-56789-socket", false, 0, 0UL)]
    [InlineData("dotnet-diagnostic-1234-socket", false, 0, 0UL)]
    [InlineData("dotnet-diagnostic-12a4-5-socket", false, 0, 0UL)]
    [InlineData("dotnet-diagnostic-1234-5-socket.bak", false, 0, 0UL)]
    [InlineData("dotnet-diagnostic-99999999999-5-socket", false, 0, 0UL)]
    public void A_socket_s_name_is_a_runtime_s_only_in_the_protocol_s_pattern(string name, bool runtime, int pid, ulong key)
    {
        bool read = ZabbixDotNetEndpointScanner.TryReadSocket(name, out int processId, out ulong start);

        Assert.Equal(runtime, read);
        if (runtime) Assert.Equal((pid, key), (processId, start));
    }

    [Theory]
    [InlineData("dotnet-diagnostic-4120", true)]
    [InlineData("dotnet-diagnostic-dsrouter-4120", false)]
    [InlineData("dotnet-diagnostic-", false)]
    [InlineData("other-4120", false)]
    public void A_pipe_s_name_is_a_runtime_s_only_in_the_protocol_s_pattern(string name, bool runtime)
        => Assert.Equal(runtime, ZabbixDotNetEndpointScanner.TryReadPipe(name, out _));

    [Fact]
    public void A_scan_keeps_runtime_sockets_and_leaves_out_dsrouter_s_other_files_and_the_agent_s_own()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A Windows port is a pipe, which the scan lists from the pipe namespace.");
        Touch("dotnet-diagnostic-100-1000-socket", "dotnet-diagnostic-200-2000-socket", "dotnet-diagnostic-dsrouter-300-3000-socket", "dotnet-diagnostic-other", "notes.txt",
            "dotnet-diagnostic-42-4200-socket", "dotnet-diagnostic-42-9999-socket");
        var linux = new ZabbixDotNetEndpointScanner(_directory.FullName, pipes: false, ownProcessId: 42, ownKey: 4200);
        var mac = new ZabbixDotNetEndpointScanner(_directory.FullName, pipes: false, ownProcessId: 42, ownKey: null);

        List<(int, ulong?)> onLinux = [.. linux.Scan().Select(endpoint => (endpoint.ProcessId, endpoint.Key)).Order()];
        List<(int, ulong?)> onMac = [.. mac.Scan().Select(endpoint => (endpoint.ProcessId, endpoint.Key)).Order()];

        // Another namespace's process with the agent's id, a sidecar's application, is kept where the key tells them apart.
        Assert.Equal([(42, 9999UL), (100, 1000UL), (200, 2000UL)], onLinux);
        Assert.Equal([(100, 1000UL), (200, 2000UL)], onMac);
    }

    [Fact]
    public void A_link_and_a_file_with_content_named_like_a_port_are_left_out_and_a_socket_is_kept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A Windows port is a pipe, which the scan lists from the pipe namespace.");
        string socket = Path.Combine(_directory.FullName, "dotnet-diagnostic-300-3000-socket");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socket));
        listener.Listen(1);
        // A link would lead the agent to whatever socket it names; a socket's size is zero, so a file with content is none.
        File.CreateSymbolicLink(Path.Combine(_directory.FullName, "dotnet-diagnostic-100-1000-socket"), socket);
        File.WriteAllText(Path.Combine(_directory.FullName, "dotnet-diagnostic-200-2000-socket"), "planted");
        var scanner = new ZabbixDotNetEndpointScanner(_directory.FullName, pipes: false, ownProcessId: 1, ownKey: null);

        Assert.Equal([300], scanner.Scan().Select(endpoint => endpoint.ProcessId));
    }

    [Fact]
    public void A_socket_s_endpoint_is_its_exact_path_its_identity_and_when_its_file_was_written()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A Windows port is a pipe, which the scan lists from the pipe namespace.");
        Touch("dotnet-diagnostic-100-1000-socket");
        var scanner = new ZabbixDotNetEndpointScanner(_directory.FullName, pipes: false, ownProcessId: 1, ownKey: null);

        ZabbixDotNetEndpoint endpoint = Assert.Single(scanner.Scan());

        Assert.Equal(Path.Combine(_directory.FullName, "dotnet-diagnostic-100-1000-socket"), endpoint.Address);
        Assert.Equal(endpoint.Address, endpoint.Identity);
        Assert.NotNull(endpoint.Created);
    }

    [Fact]
    public void A_pipe_s_identity_holds_its_process_s_start_so_a_reused_process_id_is_another_port()
    {
        var first = new ZabbixDotNetEndpoint(7, "dotnet-diagnostic-7", null, DateTimeOffset.UnixEpoch, IsPipe: true);
        ZabbixDotNetEndpoint reused = first with { Created = DateTimeOffset.UnixEpoch.AddHours(1) };

        Assert.NotEqual(first.Identity, reused.Identity);
    }

    [Fact]
    public void A_port_in_a_folder_whose_path_holds_a_comma_or_a_space_is_kept_at_its_exact_path()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A Windows port is a pipe, which the scan lists from the pipe namespace.");
        DirectoryInfo odd = _directory.CreateSubdirectory("a,b c%20");
        File.WriteAllText(Path.Combine(odd.FullName, "dotnet-diagnostic-100-1000-socket"), string.Empty);
        var scanner = new ZabbixDotNetEndpointScanner(odd.FullName, pipes: false, ownProcessId: 1, ownKey: null);

        ZabbixDotNetEndpoint endpoint = Assert.Single(scanner.Scan());

        Assert.Equal(Path.Combine(odd.FullName, "dotnet-diagnostic-100-1000-socket"), endpoint.Address);
    }

    [Theory]
    [InlineData("4120 (dotnet) S 1 4120 4120 0 -1 4194560 3049 0 0 0 64 16 0 0 20 0 21 0 785632 3266117632 22058", 785632UL)]
    [InlineData("77 (my (odd) app) R 1 77 77 0 -1 0 0 0 0 0 0 0 0 0 20 0 1 0 1234 0 0", 1234UL)]
    [InlineData("77 (short) R 1", null)]
    public void The_agent_s_own_key_is_field_22_of_its_stat_line_counted_after_the_command_s_name(string stat, ulong? start)
        => Assert.Equal(start, ZabbixDotNetEndpointScanner.StartInJiffies(stat));

    [Fact]
    public void A_scan_of_a_folder_that_isn_t_there_fails_as_the_registry_reports_it()
    {
        var scanner = new ZabbixDotNetEndpointScanner(Path.Combine(_directory.FullName, "missing"), pipes: false, ownProcessId: 1, ownKey: null);

        Assert.Throws<DirectoryNotFoundException>(() => scanner.Scan());
    }

    private void Touch(params string[] names)
    {
        foreach (string name in names) File.WriteAllText(Path.Combine(_directory.FullName, name), string.Empty);
    }
}
