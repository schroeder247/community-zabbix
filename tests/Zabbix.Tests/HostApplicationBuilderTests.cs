// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// The door on the host builder (docs/adr/0017-host-entry-points.md, section 1): each component binds its row of the
/// <c>Zabbix</c> document, then its connection string where it connects to one server, then the verbs chained on the
/// builder it returns; a component that ends with no server fails at start naming both places; the row is bound, so a
/// reload reaches the options monitor. Each runs over <c>Host.CreateEmptyApplicationBuilder</c> and in-memory configuration.
/// </summary>
public sealed class HostApplicationBuilderTests
{
    /// <summary>
    /// A component that connects to one server: its door, the row's path and key, the server spelled for a row, a
    /// connection string and a verb, and how to read the server its options end with.
    /// </summary>
    private sealed record Door(
        string Id,
        string Name,
        string Section,
        string Key,
        string FromSection,
        string FromConnectionString,
        string FromVerb,
        Action<HostApplicationBuilder, string> Add,
        Action<HostApplicationBuilder, string, string> AddWithVerb,
        Func<IServiceProvider, string, string?> Server,
        params (string Key, string Value)[] Rest)
    {
        public override string ToString() => Id;
    }

    private static readonly Door[] Doors =
    [
        new("client", "prod", "Zabbix:Clients:prod", "Endpoint", "https://section.example/", "https://cs.example/", "https://verb.example/",
            static (builder, name) => builder.AddZabbixClient(name),
            static (builder, name, verb) => builder.AddZabbixClient(name).Configure(options => options.Endpoint = new Uri(verb)),
            static (services, name) => Monitor<ZabbixClientOptions>(services, name).Endpoint?.ToString()),
        new("wire client", "trapper", "Zabbix:WireClients:trapper", "Server", "zbx-section", "zbx-cs-01;zbx-cs-02:10051", "zbx-verb:10051",
            static (builder, name) => builder.AddZabbixWireClient(name),
            static (builder, name, verb) => builder.AddZabbixWireClient(name).WithServer(verb),
            static (services, name) => Monitor<ZabbixWireClientOptions>(services, name).Server),
        new("push agent", "web-01", "Zabbix:PushAgents:web-01", "ServerActive", "zbx-section", "zbx-cs-01;zbx-cs-02:10051", "zbx-verb",
            static (builder, name) => builder.AddZabbixPushAgent(name),
            static (builder, name, verb) => builder.AddZabbixPushAgent(name).Configure(options => options.ServerActive = verb),
            static (services, name) => Monitor<ZabbixPushAgentOptions>(services, name).ServerActive),
        new("active agent", "roaming-01", "Zabbix:ActiveAgents:roaming-01", "ServerActive", "zbx-section", "zbx-cs-01;zbx-cs-02:10051", "zbx-verb",
            static (builder, name) => builder.AddZabbixActiveAgent(name),
            static (builder, name, verb) => builder.AddZabbixActiveAgent(name).Configure(options => options.ServerActive = verb),
            static (services, name) => Monitor<ZabbixActiveAgentOptions>(services, name).ServerActive),
        new("active proxy", "proxy-01", "Zabbix:Proxies:proxy-01", "Server", "zbx-section", "zbx-cs-01;zbx-cs-02:10051", "zbx-verb:10051",
            static (builder, name) => builder.AddZabbixActiveProxy(name),
            static (builder, name, verb) => builder.AddZabbixActiveProxy(name).WithServer(verb),
            static (services, name) => Monitor<ZabbixProxyOptions>(services, name).Server,
            ("Zabbix:Proxies:proxy-01:Trapper:AllowedPeers:0", "127.0.0.1")),
    ];

    public static TheoryData<string> DoorIds() => [.. Doors.Select(door => door.Id)];

    private static Door Of(string id) => Doors.Single(door => door.Id == id);

    private static T Monitor<T>(IServiceProvider services, string name) => services.GetRequiredService<IOptionsMonitor<T>>().Get(name);

    private static HostApplicationBuilder Builder(params (string Key, string Value)[] settings)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, (string?)setting.Value)));
        return builder;
    }

    [Theory]
    [MemberData(nameof(DoorIds))]
    public void A_component_takes_its_server_from_its_section_alone(string id)
    {
        Door door = Of(id);
        HostApplicationBuilder builder = Builder([.. door.Rest, ($"{door.Section}:{door.Key}", door.FromSection)]);
        door.Add(builder, door.Name);

        using IHost host = builder.Build();
        host.Services.GetRequiredService<IStartupValidator>().Validate();

        Assert.Equal(door.FromSection, door.Server(host.Services, door.Name));
    }

    [Theory]
    [MemberData(nameof(DoorIds))]
    public void A_component_takes_its_server_from_its_connection_string_alone(string id)
    {
        Door door = Of(id);
        HostApplicationBuilder builder = Builder([.. door.Rest, ($"ConnectionStrings:{door.Name}", door.FromConnectionString)]);
        door.Add(builder, door.Name);

        using IHost host = builder.Build();
        host.Services.GetRequiredService<IStartupValidator>().Validate();

        Assert.Equal(door.FromConnectionString, door.Server(host.Services, door.Name));
    }

    [Theory]
    [MemberData(nameof(DoorIds))]
    public void The_connection_string_applies_after_the_section(string id)
    {
        Door door = Of(id);
        HostApplicationBuilder builder = Builder([.. door.Rest, ($"{door.Section}:{door.Key}", door.FromSection), ($"ConnectionStrings:{door.Name}", door.FromConnectionString)]);
        door.Add(builder, door.Name);

        using IHost host = builder.Build();

        Assert.Equal(door.FromConnectionString, door.Server(host.Services, door.Name));
    }

    [Theory]
    [MemberData(nameof(DoorIds))]
    public async Task A_component_with_no_server_fails_at_start_naming_both_places(string id)
    {
        Door door = Of(id);
        HostApplicationBuilder builder = Builder(door.Rest);
        door.Add(builder, door.Name);

        using IHost host = builder.Build();
        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(TestContext.Current.CancellationToken));

        string message = thrown is AggregateException all ? string.Join(" ", all.InnerExceptions.Select(inner => inner.Message)) : thrown.Message;
        Assert.Contains($"{door.Section}:{door.Key}", message, StringComparison.Ordinal);
        Assert.Contains($"ConnectionStrings:{door.Name}", message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(DoorIds))]
    public void The_verbs_chained_on_the_returned_builder_apply_last(string id)
    {
        Door door = Of(id);
        HostApplicationBuilder builder = Builder([.. door.Rest, ($"{door.Section}:{door.Key}", door.FromSection), ($"ConnectionStrings:{door.Name}", door.FromConnectionString)]);
        door.AddWithVerb(builder, door.Name, door.FromVerb);

        using IHost host = builder.Build();

        Assert.Equal(door.FromVerb, door.Server(host.Services, door.Name));
    }

    [Theory]
    [MemberData(nameof(DoorIds))]
    public void A_reload_of_the_section_or_the_connection_string_reaches_the_options_monitor(string id)
    {
        Door door = Of(id);
        HostApplicationBuilder builder = Builder([.. door.Rest, ($"{door.Section}:{door.Key}", door.FromSection)]);
        door.Add(builder, door.Name);

        using IHost host = builder.Build();
        IConfigurationRoot configuration = (IConfigurationRoot)host.Services.GetRequiredService<IConfiguration>();
        Assert.Equal(door.FromSection, door.Server(host.Services, door.Name));

        configuration[$"{door.Section}:{door.Key}"] = door.FromVerb;
        configuration.Reload();
        Assert.Equal(door.FromVerb, door.Server(host.Services, door.Name));

        configuration[$"ConnectionStrings:{door.Name}"] = door.FromConnectionString;
        configuration.Reload();
        Assert.Equal(door.FromConnectionString, door.Server(host.Services, door.Name));
    }

    [Fact]
    public void A_client_connection_string_carries_its_endpoint_and_token()
    {
        HostApplicationBuilder builder = Builder(
            ("Zabbix:Clients:prod:MaxConnectionsPerServer", "7"),
            ("ConnectionStrings:prod", "endpoint=https://cs.example/api_jsonrpc.php; ApiToken=tok-cs"));
        builder.AddZabbixClient("prod");

        using IHost host = builder.Build();
        ZabbixClientOptions options = Monitor<ZabbixClientOptions>(host.Services, "prod");

        Assert.Equal(new Uri("https://cs.example/api_jsonrpc.php"), options.Endpoint);
        Assert.Equal("tok-cs", options.ApiToken);
        Assert.Equal(7, options.MaxConnectionsPerServer);                         // the section's other words still apply
    }

    [Fact]
    public async Task A_client_connection_string_with_an_unknown_key_fails_at_start_without_showing_its_text()
    {
        HostApplicationBuilder builder = Builder(("ConnectionStrings:prod", "Endpoint=https://cs.example/;Secret=secret-text"));
        builder.AddZabbixClient("prod");

        using IHost host = builder.Build();
        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("ConnectionStrings:prod", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-text", thrown.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_listening_components_bind_their_rows_and_read_no_connection_string()
    {
        HostApplicationBuilder builder = Builder(
            ("Zabbix:PassiveAgents:probe-01:Port", "20050"),
            ("Zabbix:PassiveAgents:probe-01:AllowedPeers:0", "127.0.0.1"),
            ("Zabbix:Proxies:proxy-02:Version", "7.4.15"),
            ("Zabbix:Proxies:proxy-02:Trapper:AllowedPeers:0", "127.0.0.1"),
            ("Zabbix:Listeners:intake:Port", "20051"),
            ("Zabbix:Listeners:intake:AllowedPeers:0", "127.0.0.1"),
            ("ConnectionStrings:probe-01", "zbx-ignored"));
        builder.AddZabbixPassiveAgent("probe-01");
        builder.AddZabbixPassiveProxy("proxy-02");
        builder.AddZabbixListener("intake");

        using IHost host = builder.Build();

        Assert.Equal(20050, Monitor<ZabbixPassiveAgentOptions>(host.Services, "probe-01").Port);
        Assert.Equal("7.4.15", Monitor<ZabbixProxyOptions>(host.Services, "proxy-02").Version);
        Assert.Equal(20051, Monitor<ZabbixListenerOptions>(host.Services, "intake").Port);
    }

    [Fact]
    public void Bind_with_a_section_path_reads_the_hosts_configuration_and_follows_a_reload()
    {
        HostApplicationBuilder builder = Builder(
            ("Elsewhere:prod:Endpoint", "https://path.example/"),
            ("Elsewhere:prod:Resilience:Retry:MaxRetryAttempts", "5"),
            ("Elsewhere:trapper:Server", "zbx-path"),
            ("Elsewhere:web-01:ServerActive", "zbx-path"),
            ("Elsewhere:roaming-01:ServerActive", "zbx-path"),
            ("Elsewhere:probe-01:Port", "20050"),
            ("Elsewhere:probe-01:AllowedPeers:0", "127.0.0.1"),
            ("Elsewhere:proxy-01:Server", "zbx-path"),
            ("Elsewhere:proxy-01:Trapper:AllowedPeers:0", "127.0.0.1"),
            ("Elsewhere:intake:Port", "20051"),
            ("Elsewhere:intake:AllowedPeers:0", "127.0.0.1"));
        builder.Services.AddZabbixClient("prod").BindConfiguration("Elsewhere:prod");
        builder.Services.AddZabbixWireClient("trapper").BindConfiguration("Elsewhere:trapper");
        builder.Services.AddZabbixPushAgent("web-01").BindConfiguration("Elsewhere:web-01");
        builder.Services.AddZabbixActiveAgent("roaming-01").BindConfiguration("Elsewhere:roaming-01");
        builder.Services.AddZabbixPassiveAgent("probe-01").BindConfiguration("Elsewhere:probe-01");
        builder.Services.AddZabbixActiveProxy("proxy-01").BindConfiguration("Elsewhere:proxy-01");
        builder.Services.AddZabbixListener("intake").BindConfiguration("Elsewhere:intake");

        using IHost host = builder.Build();
        IServiceProvider services = host.Services;

        Assert.Equal(new Uri("https://path.example/"), Monitor<ZabbixClientOptions>(services, "prod").Endpoint);
        Assert.Equal(5, Monitor<Microsoft.Extensions.Http.Resilience.HttpStandardResilienceOptions>(services, ZabbixHttp.GetResilienceName("prod")).Retry.MaxRetryAttempts);
        Assert.Equal("zbx-path", Monitor<ZabbixWireClientOptions>(services, "trapper").Server);
        Assert.Equal("zbx-path", Monitor<ZabbixPushAgentOptions>(services, "web-01").ServerActive);
        Assert.Equal("zbx-path", Monitor<ZabbixActiveAgentOptions>(services, "roaming-01").ServerActive);
        Assert.Equal(20050, Monitor<ZabbixPassiveAgentOptions>(services, "probe-01").Port);
        Assert.Equal("zbx-path", Monitor<ZabbixProxyOptions>(services, "proxy-01").Server);
        Assert.Equal(20051, Monitor<ZabbixListenerOptions>(services, "intake").Port);

        IConfigurationRoot configuration = (IConfigurationRoot)services.GetRequiredService<IConfiguration>();
        configuration["Elsewhere:web-01:ServerActive"] = "zbx-reloaded";
        configuration.Reload();
        Assert.Equal("zbx-reloaded", Monitor<ZabbixPushAgentOptions>(services, "web-01").ServerActive);
    }

    [Fact]
    public void The_document_wide_doors_register_every_row_with_its_connection_string()
    {
        HostApplicationBuilder builder = Builder(
            ("Zabbix:Clients:prod:Endpoint", "https://prod.example/"),
            ("Zabbix:Clients:staging:MaxConnectionsPerServer", "3"),
            ("ConnectionStrings:staging", "https://staging.example/"),
            ("Zabbix:WireClients:trapper:Server", "zbx-wire"),
            ("Zabbix:PushAgents:web-01:ServerActive", "zbx-push"),
            ("Zabbix:PushAgents:web-01:Trapper:Port", "0"),
            ("Zabbix:PushAgents:web-01:Trapper:AllowedPeers:0", "127.0.0.1"),
            ("Zabbix:ActiveAgents:roaming-01:Hostname", "roamer"),
            ("ConnectionStrings:roaming-01", "zbx-active"),
            ("Zabbix:PassiveAgents:probe-01:Port", "20050"),
            ("Zabbix:PassiveAgents:probe-01:AllowedPeers:0", "127.0.0.1"),
            ("Zabbix:Proxies:proxy-01:Mode", "Passive"),
            ("Zabbix:Proxies:proxy-01:Version", "7.4.15"),
            ("Zabbix:Proxies:proxy-01:Trapper:AllowedPeers:0", "127.0.0.1"),
            ("Zabbix:Proxies:proxy-02:Server", "zbx-proxy"),
            ("Zabbix:Proxies:proxy-02:Trapper:AllowedPeers:0", "127.0.0.1"));
        builder.AddZabbixClients().AddZabbixWireClients().AddZabbixAgents().AddZabbixProxies();

        using IHost host = builder.Build();
        IServiceProvider services = host.Services;
        services.GetRequiredService<IStartupValidator>().Validate();

        Assert.Equal(new Uri("https://prod.example/"), Monitor<ZabbixClientOptions>(services, "prod").Endpoint);
        Assert.Equal(new Uri("https://staging.example/"), Monitor<ZabbixClientOptions>(services, "staging").Endpoint);
        Assert.Equal(3, Monitor<ZabbixClientOptions>(services, "staging").MaxConnectionsPerServer);
        Assert.Equal("zbx-wire", Monitor<ZabbixWireClientOptions>(services, "trapper").Server);
        Assert.Equal("zbx-push", Monitor<ZabbixPushAgentOptions>(services, "web-01").ServerActive);
        Assert.Equal("zbx-active", Monitor<ZabbixActiveAgentOptions>(services, "roaming-01").ServerActive);
        Assert.Equal(20050, Monitor<ZabbixPassiveAgentOptions>(services, "probe-01").Port);
        Assert.Equal("7.4.15", Monitor<ZabbixProxyOptions>(services, "proxy-01").Version);
        Assert.NotNull(services.GetKeyedService<ZabbixPassiveProxy>("proxy-01"));
        Assert.Equal("zbx-proxy", Monitor<ZabbixProxyOptions>(services, "proxy-02").Server);
        Assert.NotNull(services.GetKeyedService<ZabbixActiveProxy>("proxy-02"));
    }

    [Fact]
    public void The_unnamed_wire_client_reads_its_row_then_its_connection_string_and_is_the_plain_type()
    {
        HostApplicationBuilder fromRow = Builder(("Zabbix:WireClient:Server", "zbx-row"));
        fromRow.AddZabbixWireClient();
        using IHost rowHost = fromRow.Build();
        rowHost.Services.GetRequiredService<IStartupValidator>().Validate();
        Assert.Equal("zbx-row", Monitor<ZabbixWireClientOptions>(rowHost.Services, Options.DefaultName).Server);
        Assert.NotNull(rowHost.Services.GetRequiredService<ZabbixWireClient>());

        HostApplicationBuilder both = Builder(("Zabbix:WireClient:Server", "zbx-row"), ("ConnectionStrings:ZabbixWire", "zbx-cs-01;zbx-cs-02:10051"));
        both.AddZabbixWireClient();
        using IHost bothHost = both.Build();
        Assert.Equal("zbx-cs-01;zbx-cs-02:10051", Monitor<ZabbixWireClientOptions>(bothHost.Services, Options.DefaultName).Server);
    }

    [Fact]
    public async Task The_unnamed_wire_client_with_no_server_fails_at_start_naming_both_places()
    {
        HostApplicationBuilder builder = Builder();
        builder.AddZabbixWireClient();
        using IHost host = builder.Build();

        OptionsValidationException failed = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains(failed.Failures, failure => failure.Contains("Zabbix:WireClient:Server", StringComparison.Ordinal) && failure.Contains("ConnectionStrings:ZabbixWire", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_wire_client_on_the_host_builder_registers_the_unnamed_row_too_when_the_document_has_one()
    {
        HostApplicationBuilder builder = Builder(("Zabbix:WireClient:Server", "zbx-one"), ("Zabbix:WireClients:trapper:Server", "zbx-trapper"));
        builder.AddZabbixWireClients();
        using IHost host = builder.Build();

        Assert.Equal("zbx-one", Monitor<ZabbixWireClientOptions>(host.Services, Options.DefaultName).Server);
        Assert.Equal("zbx-trapper", Monitor<ZabbixWireClientOptions>(host.Services, "trapper").Server);
        Assert.NotNull(host.Services.GetRequiredService<ZabbixWireClient>());
    }

    [Fact]
    public void The_door_adds_no_health_check()
    {
        HostApplicationBuilder builder = Builder(("ConnectionStrings:web-01", "zbx-server-01"), ("ConnectionStrings:prod", "https://prod.example/"));
        builder.Services.AddHealthChecks();
        builder.AddZabbixPushAgent("web-01");
        builder.AddZabbixClient("prod");

        using IHost host = builder.Build();

        Assert.Empty(host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations);
    }

    [Fact]
    public void A_door_called_twice_for_one_name_registers_its_check_once()
    {
        HostApplicationBuilder builder = Builder();
        builder.AddZabbixPushAgent("web-01");
        builder.AddZabbixPushAgent("web-01");

        using IHost host = builder.Build();
        OptionsValidationException thrown = Assert.Throws<OptionsValidationException>(() => host.Services.GetRequiredService<IOptionsMonitor<ZabbixPushAgentOptions>>().Get("web-01"));

        Assert.Single(thrown.Failures, failure => failure.Contains("ConnectionStrings:web-01", StringComparison.Ordinal));
    }
}
