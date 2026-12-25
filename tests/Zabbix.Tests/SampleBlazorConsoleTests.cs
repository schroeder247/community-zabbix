// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Sockets;
using BlazorConsole.Management;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix.Tests;

/// <summary>
/// The BlazorConsole sample (samples/BlazorConsole) with settings and a file of the test's: the agents and proxies the
/// configuration gives and a person adds, changes, stops and removes, the one that keeps running when new settings are refused,
/// and what the page shows of their work. Those that connect to a server connect to a port nothing listens on.
/// </summary>
public sealed class SampleBlazorConsoleTests : IAsyncDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("blazor-console-").FullName;
    private readonly SettingsFile _file;
    private readonly ComponentFactory _factory;
    private readonly ComponentManager _manager;
    private readonly int _port = FreePort();

    public SampleBlazorConsoleTests()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SettingsFile"] = Path.Combine(_folder, "saved", "console.json"),
            ["Components:0:Kind"] = "ActiveProxy",
            ["Components:0:Name"] = "sample_site",
            ["Components:0:Servers:0"] = "127.0.0.1:1",
            ["Components:0:Port"] = $"{_port}",
            ["Components:0:AllowedPeers:0"] = "127.0.0.1",
            ["Components:0:OfflineHours"] = "2",
            ["Psk:bad-key"] = "not hexadecimal",
        }).Build();
        _file = new SettingsFile(configuration);
        _factory = new ComponentFactory(configuration, NullLoggerFactory.Instance);
        _manager = NewManager();
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private ManagedComponent Site => Assert.IsType<ManagedComponent>(_manager.Find(ComponentKind.ActiveProxy, "sample_site"));

    public async ValueTask DisposeAsync()
    {
        await _manager.StopAsync(CancellationToken.None);
        _manager.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task The_configuration_s_run_until_a_person_saves_others()
    {
        ComponentSettings configured = Assert.Single(await _file.ReadAsync(Cancel));
        Assert.Equal((ComponentKind.ActiveProxy, "sample_site", _port, 2, true), (configured.Kind, configured.Name, configured.Port, configured.OfflineHours, configured.Runs));
        Assert.Equal(["127.0.0.1:1"], configured.Servers);
        Assert.Equal(["127.0.0.1"], configured.AllowedPeers);

        await _file.WriteAsync([configured with { Name = "other", Servers = ["a:10051", "b:10051"] }, ComponentSettings.For(ComponentKind.PushAgent)]);

        IReadOnlyList<ComponentSettings> saved = await _file.ReadAsync(Cancel);
        Assert.Equal(["other", ""], saved.Select(settings => settings.Name));
        Assert.Equal(["a:10051", "b:10051"], saved[0].Servers);
        Assert.Equal(ComponentKind.PushAgent, saved[1].Kind);
        Assert.Equal([_file.Path], Directory.GetFiles(Path.GetDirectoryName(_file.Path)!));
    }

    [Fact]
    public async Task An_unreadable_file_leaves_the_page_to_say_so_and_is_never_written_over()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file.Path)!);
        await File.WriteAllTextAsync(_file.Path, "{", Cancel);

        await _manager.StartAsync(Cancel);

        Assert.Empty(_manager.Components);
        Assert.Contains(_file.Path, _manager.Failure, StringComparison.Ordinal);
        Assert.Equal(_manager.Failure, await _manager.AddAsync(New(ComponentKind.PushAgent, "sample-push-01")));
        Assert.Equal("{", await File.ReadAllTextAsync(_file.Path, Cancel));
    }

    [Theory]
    [InlineData(ComponentKind.ActiveAgent, typeof(ZabbixActiveAgent))]
    [InlineData(ComponentKind.PassiveAgent, typeof(ZabbixPassiveAgent))]
    [InlineData(ComponentKind.PushAgent, typeof(ZabbixPushAgent))]
    [InlineData(ComponentKind.ActiveProxy, typeof(ZabbixActiveProxy))]
    [InlineData(ComponentKind.PassiveProxy, typeof(ZabbixPassiveProxy))]
    public async Task Each_kind_is_added_runs_again_after_a_restart_and_is_removed(ComponentKind kind, Type expected)
    {
        ComponentSettings settings = New(kind, "added");
        Assert.Null(await _manager.AddAsync(settings));
        Assert.Contains("already", await _manager.AddAsync(settings), StringComparison.Ordinal);
        ManagedComponent added = Assert.Single(_manager.Components);
        Assert.IsType(expected, added.Current);
        Assert.NotEqual(ComponentHealth.Stopped, ComponentState.Of(added).Health);
        await _manager.StopAsync(Cancel);

        using ComponentManager restarted = NewManager();
        await restarted.StartAsync(Cancel);
        ManagedComponent again = Assert.Single(restarted.Components);
        Assert.IsType(expected, again.Current);

        Assert.Null(await restarted.RemoveAsync(again));
        Assert.Null(again.Current);
        Assert.Empty(await _file.ReadAsync(Cancel));
    }

    [Fact]
    public async Task New_settings_replace_the_one_that_runs_and_are_saved()
    {
        await _manager.StartAsync(Cancel);
        ZabbixComponent? first = Site.Current;

        Assert.Null(await _manager.ChangeAsync(Site, Site.Settings with { Name = "other" }));

        ManagedComponent renamed = Assert.Single(_manager.Components);
        Assert.NotNull(renamed.Current);
        Assert.NotSame(first, renamed.Current);
        Assert.Equal("other", Assert.Single(await _file.ReadAsync(Cancel)).Name);
        Assert.True(await AnswersAsync(_port));
    }

    [Fact]
    public async Task Refused_settings_leave_the_one_that_runs_alone()
    {
        await _manager.StartAsync(Cancel);
        ZabbixComponent? running = Site.Current;

        string? refused = await _manager.ChangeAsync(Site, Site.Settings with { AllowedPeers = ["10.0.0.0/99"] });

        Assert.Contains("10.0.0.0/99", refused, StringComparison.Ordinal);
        Assert.Same(running, Site.Current);
        Assert.False(File.Exists(_file.Path));
    }

    [Fact]
    public async Task A_port_in_use_brings_back_what_ran()
    {
        using TcpListener other = TcpListener.Create(0);           // both address families, as the proxy listens: Windows gives each its own port
        other.Start();
        await _manager.StartAsync(Cancel);

        string? refused = await _manager.ChangeAsync(Site, Site.Settings with { Port = ((IPEndPoint)other.LocalEndpoint).Port });

        Assert.NotNull(refused);
        Assert.Equal(_port, Site.Settings.Port);
        Assert.True(await AnswersAsync(_port));
        Assert.False(File.Exists(_file.Path));
    }

    [Fact]
    public async Task One_that_a_person_stops_stays_stopped_until_they_start_it()
    {
        await _manager.StartAsync(Cancel);

        Assert.Null(await _manager.ChangeAsync(Site, Site.Settings with { Runs = false }));
        Assert.Equal(ComponentHealth.Stopped, ComponentState.Of(Site).Health);
        Assert.False(await AnswersAsync(_port));

        using ComponentManager restarted = NewManager();
        await restarted.StartAsync(Cancel);
        Assert.Null(Assert.Single(restarted.Components).Current);

        Assert.Null(await _manager.ChangeAsync(Site, Site.Settings with { Runs = true }));
        Assert.True(await AnswersAsync(_port));
    }

    [Fact]
    public async Task One_that_can_t_start_says_why_and_the_others_run()
    {
        await _file.WriteAsync([New(ComponentKind.PushAgent, "bad-key"), New(ComponentKind.PushAgent, "good")]);

        await _manager.StartAsync(Cancel);

        ManagedComponent bad = Assert.IsType<ManagedComponent>(_manager.Find(ComponentKind.PushAgent, "bad-key"));
        Assert.Equal(ComponentHealth.Bad, ComponentState.Of(bad).Health);
        Assert.NotNull(bad.Failure);
        Assert.NotNull(_manager.Find(ComponentKind.PushAgent, "good")?.Current);
    }

    [Fact]
    public async Task An_agent_answers_the_sample_s_items_and_each_answer_is_noted()
    {
        ComponentSettings settings = New(ComponentKind.PassiveAgent, "sample-passive-01") with { AnswersZabbixKeys = false, DeniedKeys = ["app.version"] };
        Assert.Null(await _manager.AddAsync(settings));
        ManagedComponent agent = Assert.Single(_manager.Components);
        ZabbixItemDictionary items = Assert.IsType<ZabbixItemDictionary>(agent.Items);

        Assert.True((await items.AnswerAsync(AppItems.Memory.Key, TimeSpan.FromSeconds(10), Cancel)).IsSupported);
        Assert.False((await items.AnswerAsync(AppItems.Version.Key, TimeSpan.FromSeconds(10), Cancel)).IsSupported);
        Assert.False((await items.AnswerAsync(ZabbixItemKey.Parse("system.uptime"), TimeSpan.FromSeconds(10), Cancel)).IsSupported);

        ActivityValue noted = Assert.Single(agent.Activity.Values);
        Assert.Equal(("sample-passive-01", "app.memory", true), (noted.Host, noted.Key, noted.IsSupported));
    }

    [Fact]
    public void The_page_s_lists_keep_the_newest_and_the_count_counts_them_all()
    {
        var activity = new ComponentActivity();
        for (int i = 0; i <= ComponentActivity.Kept; i++) activity.Add(new ActivityValue(DateTimeOffset.UnixEpoch, "web-01", "app.requests", $"{i}", IsSupported: true));

        Assert.Equal(ComponentActivity.Kept, activity.Values.Count);
        Assert.Equal($"{ComponentActivity.Kept}", activity.Values[0].Text);
        Assert.Equal(ComponentActivity.Kept + 1, activity.ValueCount);

        activity.Restart();
        Assert.Empty(activity.Values);
        Assert.Equal(0, activity.ValueCount);
    }

    [Fact]
    public void Each_one_s_log_holds_its_own_events_from_information_up()
    {
        var (mine, other) = (new ComponentActivity(), new ComponentActivity());
        using var logging = new ActivityLoggerFactory(NullLoggerFactory.Instance, mine);
        using var others = new ActivityLoggerFactory(NullLoggerFactory.Instance, other);
        ILogger logger = logging.CreateLogger("Community.Zabbix.Proxy");
        logger.Log(LogLevel.Warning, new EventId(7001), "kept", new IOException("why"), (text, _) => text);
        logger.Log(LogLevel.Debug, new EventId(1), "left out", exception: null, (text, _) => text);
        others.CreateLogger("Community.Zabbix.Proxy").Log(LogLevel.Warning, new EventId(2), "another's", exception: null, (text, _) => text);

        ActivityLine line = Assert.Single(mine.Lines);
        Assert.Equal((7001, "kept (why)"), (line.EventId, line.Message));
    }

    private ComponentManager NewManager() => new(_factory, _file, NullLogger<ComponentManager>.Instance);

    private ComponentSettings New(ComponentKind kind, string name) => ComponentSettings.For(kind) with
    {
        Name = name,
        Servers = kind == ComponentKind.PassiveProxy ? ["127.0.0.1"] : ["127.0.0.1:1"],
        Port = _port,
        AllowedPeers = ["127.0.0.1"],
    };

    private static async Task<bool> AnswersAsync(int port)
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, Cancel);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    // A port that was free a moment ago: what the page starts listens on it, so it can't be held (ClosedPorts).
    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
