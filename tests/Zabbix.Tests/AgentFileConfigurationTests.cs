// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// A Zabbix agent's own configuration file as a configuration source: <c>zabbix_agentd.conf</c> and
/// <c>zabbix_agent2.conf</c> read as Zabbix's agents read them (comments, <c>Include</c> with its wildcard, the last of a
/// repeated parameter, the errors they report), written into the <c>Zabbix:ActiveAgents</c> and <c>Zabbix:PassiveAgents</c>
/// rows, and bound by the agents' own doors.
/// </summary>
public sealed class AgentFileConfigurationTests : IDisposable
{
    // The SDK's sentence before Zabbix's agent's own words.
    private const string Refuses = "Zabbix's agent refuses this configuration: ";

    private const string Psk = "1f87b595725ac58dd977beef14b97461a7c1045b9a1c963065002c5473194952";

    // The parameters zabbix_agentd's package sets, with the comment blocks it writes around them, as its manual describes
    // the file: options documented as comments, a few set, and the drop-in folder included last.
    private const string PackagedAgentd = """
        # This is a configuration file for Zabbix agent daemon (Unix)
        # To get more information about Zabbix, visit the manual.

        ############ GENERAL PARAMETERS #################

        ### Option: PidFile
        #	Name of PID file.
        #
        # Mandatory: no
        # Default:
        # PidFile=/tmp/zabbix_agentd.pid

        PidFile=/run/zabbix/zabbix_agentd.pid

        ### Option: LogFile
        #	Log file name for LogType 'file' parameter.
        #
        # Mandatory: yes, if LogType is set to file, otherwise no
        # Default:
        # LogFile=

        LogFile=/var/log/zabbix/zabbix_agentd.log

        ### Option: LogFileSize
        #	Maximum size of log file in MB.
        #	0 - disable automatic log rotation.
        #
        # Mandatory: no
        # Range: 0-1024
        # Default:
        # LogFileSize=1

        LogFileSize=0

        ##### Passive checks related

        ### Option: Server
        #	List of comma delimited IP addresses, optionally in CIDR notation, or DNS names of Zabbix servers and Zabbix proxies.
        #
        # Mandatory: yes, if StartAgents is not explicitly set to 0
        # Default:
        # Server=

        Server=127.0.0.1

        ### Option: ListenPort
        #	Agent will listen on this port for connections from the server.
        #
        # Mandatory: no
        # Range: 1024-32767
        # Default:
        # ListenPort=10050

        ##### Active checks related

        ### Option: ServerActive
        #	Zabbix server/proxy address or cluster configuration to get active checks from.
        #
        # Mandatory: no
        # Default:
        # ServerActive=

        ServerActive=127.0.0.1

        ### Option: Hostname
        #	List of comma delimited unique, case sensitive hostnames.
        #
        # Mandatory: no
        # Default:
        # Hostname=

        Hostname=Zabbix server

        ### Option: Include
        #	You may include individual files or all files in a directory in the configuration file.
        #
        # Mandatory: no
        # Default:
        # Include=

        Include=zabbix_agentd.d/*.conf
        """;

    // zabbix_agent2's package: the same general parameters, and the agent's own sockets and plugin settings.
    private const string PackagedAgent2 = """
        # This is a configuration file for Zabbix agent 2 (Unix)

        ### Option: PidFile
        # Default:
        # PidFile=/tmp/zabbix_agent2.pid

        PidFile=/run/zabbix/zabbix_agent2.pid

        LogFile=/var/log/zabbix/zabbix_agent2.log

        LogFileSize=0

        Server=127.0.0.1

        ServerActive=127.0.0.1

        Hostname=Zabbix server

        Include=zabbix_agent2.d/*.conf

        PluginSocket=/run/zabbix/agent.plugin.sock

        ControlSocket=/run/zabbix/agent.sock

        Plugins.SystemRun.LogRemoteCommands=0

        Include=zabbix_agent2.d/plugins.d/*.conf
        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("zbx-agent-file-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string Write(string relative, string text)
    {
        string path = Path.Combine(_folder.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        return path;
    }

    // A host whose configuration is the file alone, with the agents' doors registered: their options as the agents get them.
    private static (ZabbixActiveAgentOptions? Active, ZabbixPassiveAgentOptions? Passive) Bind(Action<IConfigurationBuilder> source, string name = "web-01")
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        source(builder.Configuration);
        bool active = builder.Configuration.GetSection("Zabbix:ActiveAgents:" + name).Exists();
        bool passive = builder.Configuration.GetSection("Zabbix:PassiveAgents:" + name).Exists();
        builder.AddZabbixActiveAgent(name);
        builder.AddZabbixPassiveAgent(name);
        using IHost host = builder.Build();
        return (active ? host.Services.GetRequiredService<IOptionsMonitor<ZabbixActiveAgentOptions>>().Get(name) : null,
            passive ? host.Services.GetRequiredService<IOptionsMonitor<ZabbixPassiveAgentOptions>>().Get(name) : null);
    }

    private static IConfigurationRoot Read(string path, string name = "web-01") => new ConfigurationBuilder().AddZabbixAgentFile(path, name).Build();

    // The failure the file's provider reports, as FileConfigurationProvider wraps it: the inner exception is Zabbix's own message.
    private static string Refusal(string path)
    {
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => Read(path));
        return Assert.IsType<FormatException>(failure.InnerException).Message;
    }

    [Fact]
    public void The_packaged_zabbix_agentd_conf_binds_an_active_and_a_passive_agent()
    {
        string path = Write("zabbix_agentd.conf", PackagedAgentd);
        Write("zabbix_agentd.d/userparameter_mysql.conf", "UserParameter=mysql.ping,mysqladmin ping | grep -c alive\n");

        (ZabbixActiveAgentOptions? active, ZabbixPassiveAgentOptions? passive) = Bind(configuration => configuration.AddZabbixAgentFile(path, "web-01"));

        Assert.NotNull(active);
        Assert.Equal("Zabbix server", active.HostName);
        Assert.Equal("127.0.0.1", active.ServerActive);
        Assert.NotNull(passive);
        Assert.Equal("Zabbix server", passive.HostName);
        Assert.Equal(["127.0.0.1"], passive.AllowedPeers);
        Assert.Equal(10050, passive.Port);
    }

    [Fact]
    public void The_packaged_zabbix_agent2_conf_binds_with_its_sockets_and_plugin_settings_passed_over()
    {
        string path = Write("zabbix_agent2.conf", PackagedAgent2);
        Write("zabbix_agent2.d/plugins.d/mongodb.conf", "Plugins.MongoDB.System.Path=/usr/sbin/zabbix-agent2-plugin/mongodb\n");

        (ZabbixActiveAgentOptions? active, ZabbixPassiveAgentOptions? passive) = Bind(configuration => configuration.AddZabbixAgentFile(path, "web-01"));

        Assert.Equal("Zabbix server", active?.HostName);
        Assert.Equal("127.0.0.1", active?.ServerActive);
        Assert.Equal(["127.0.0.1"], passive?.AllowedPeers);
    }

    [Fact]
    public void Every_mapped_parameter_reaches_the_options_through_the_agents_binding()
    {
        string pskFile = Write("agent.psk", Psk + "\n");
        string path = Write("zabbix_agentd.conf", $"""
            Hostname=web-01.example
            HostMetadata=Linux web
            ServerActive=zbx-01:10051;zbx-02 , zbx-dr
            Server=10.0.0.0/8, zbx-01
            ListenIP=127.0.0.1, ::1
            ListenPort=20050
            RefreshActiveChecks=120
            HeartbeatFrequency=0
            Timeout=7
            BufferSend=2
            BufferSize=500
            AllowKey=system.run[/usr/bin/uptime]
            DenyKey=vfs.file.contents[/etc/shadow]
            EnableRemoteCommands=0
            TLSConnect=psk
            TLSAccept=unencrypted,psk,cert
            TLSPSKIdentity=web-01 psk
            TLSPSKFile={pskFile}
            TLSCAFile=/etc/zabbix/ca.pem
            TLSCertFile=/etc/zabbix/agent.crt
            TLSKeyFile=/etc/zabbix/agent.key
            TLSCRLFile=/etc/zabbix/crl.pem
            TLSServerCertIssuer=CN=Zabbix CA
            TLSServerCertSubject=CN=zbx-01
            """);

        (ZabbixActiveAgentOptions? active, ZabbixPassiveAgentOptions? passive) = Bind(configuration => configuration.AddZabbixAgentFile(path, "web-01"));

        Assert.NotNull(active);
        Assert.Equal("web-01.example", active.HostName);
        Assert.Equal("Linux web", active.HostMetadata);
        Assert.Equal("zbx-01:10051;zbx-02,zbx-dr", active.ServerActive);
        Assert.Equal(TimeSpan.FromMinutes(2), active.RefreshInterval);
        Assert.Equal(TimeSpan.Zero, active.HeartbeatInterval);
        Assert.Equal(TimeSpan.FromSeconds(7), active.CheckTimeout);
        Assert.Equal(TimeSpan.FromSeconds(7), active.Connection.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(2), active.Send.FlushInterval);
        Assert.Equal(500, active.Send.BatchSize);
        Assert.Equal(["AllowKey=system.run[/usr/bin/uptime]", "DenyKey=vfs.file.contents[/etc/shadow]", "DenyKey=system.run[*]"], active.KeyRules);
        Assert.Equal(ZabbixTlsConnectMode.Psk, active.Connection.Tls?.Mode);
        Assert.Equal("web-01 psk", active.Connection.Tls?.PskIdentity);
        Assert.Equal(Psk, active.Connection.Tls?.Psk);
        Assert.Null(active.Connection.Tls?.CertificateFile);                     // TLSConnect=psk: the certificate is the listener's
        Assert.Equal("127.0.0.1", active.ListenAddress);                         // ListenIP's first address, which active checks sends
        Assert.Equal(20050, active.ListenPort);

        Assert.NotNull(passive);
        Assert.Equal("web-01.example", passive.HostName);
        Assert.Equal(["10.0.0.0/8,zbx-01"], passive.AllowedPeers);
        Assert.Equal("127.0.0.1,::1", passive.Address);
        Assert.Equal(20050, passive.Port);
        Assert.Equal(TimeSpan.FromSeconds(7), passive.CheckTimeout);
        Assert.Equal(active.KeyRules, passive.KeyRules);
        Assert.Equal(ZabbixTlsAcceptModes.Unencrypted | ZabbixTlsAcceptModes.Psk | ZabbixTlsAcceptModes.Certificate, passive.TlsAccept);
        Assert.Equal(ZabbixTlsConnectMode.Unencrypted, passive.Tls?.Mode);
        Assert.Equal("web-01 psk", passive.Tls?.PskIdentity);
        Assert.Equal(Psk, passive.Tls?.Psk);
        Assert.Equal("/etc/zabbix/ca.pem", passive.Tls?.CaFile);
        Assert.Equal("/etc/zabbix/agent.crt", passive.Tls?.CertificateFile);
        Assert.Equal("/etc/zabbix/agent.key", passive.Tls?.KeyFile);
        Assert.Equal("/etc/zabbix/crl.pem", passive.Tls?.CrlFile);
        Assert.Equal("CN=Zabbix CA", passive.Tls?.PeerCertificateIssuer);
        Assert.Equal("CN=zbx-01", passive.Tls?.PeerCertificateSubject);
    }

    [Fact]
    public void A_certificate_connection_takes_the_certificate_files_and_pins()
    {
        string path = Write("zabbix_agentd.conf", """
            ServerActive=zbx-01
            TLSConnect=cert
            TLSCAFile=/etc/zabbix/ca.pem
            TLSCertFile=/etc/zabbix/agent.crt
            TLSKeyFile=/etc/zabbix/agent.key
            TLSCRLFile=/etc/zabbix/crl.pem
            TLSServerCertIssuer=CN=Zabbix CA
            TLSServerCertSubject=CN=zbx-01
            """);

        (ZabbixActiveAgentOptions? active, ZabbixPassiveAgentOptions? passive) = Bind(configuration => configuration.AddZabbixAgentFile(path, "web-01"));

        ZabbixTlsOptions? tls = active?.Connection.Tls;
        Assert.Equal(ZabbixTlsConnectMode.Certificate, tls?.Mode);
        Assert.Equal(("/etc/zabbix/ca.pem", "/etc/zabbix/agent.crt", "/etc/zabbix/agent.key", "/etc/zabbix/crl.pem"), (tls?.CaFile, tls?.CertificateFile, tls?.KeyFile, tls?.CrlFile));
        Assert.Equal(("CN=Zabbix CA", "CN=zbx-01"), (tls?.PeerCertificateIssuer, tls?.PeerCertificateSubject));
        Assert.Null(passive);                                                     // no Server: Zabbix's agent doesn't listen
    }

    [Fact]
    public void A_push_agent_bound_to_the_active_row_takes_the_server_the_host_and_the_batching_and_passes_the_rest_over()
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\nHostname=web-01.example\nRefreshActiveChecks=30\nBufferSend=3\nAllowKey=app.*\n");
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddZabbixAgentFile(path, "web-01");

        builder.Services.AddZabbixPushAgent("web-01").Bind(builder.Configuration.GetSection("Zabbix:ActiveAgents:web-01"));
        using IHost host = builder.Build();
        ZabbixPushAgentOptions options = host.Services.GetRequiredService<IOptionsMonitor<ZabbixPushAgentOptions>>().Get("web-01");

        Assert.Equal(("zbx-01", "web-01.example", TimeSpan.FromSeconds(3)), (options.ServerActive, options.HostName, options.Send.FlushInterval));
    }

    [Fact]
    public void A_file_writes_only_the_rows_it_turns_on()
    {
        string passiveOnly = Write("passive.conf", "Server=zbx-01\nHostname=web-01\n");
        string activeOnly = Write("active.conf", "Server=zbx-01\nStartAgents=0\nServerActive=zbx-01\n");

        IConfigurationRoot passive = Read(passiveOnly);
        IConfigurationRoot active = Read(activeOnly);

        Assert.False(passive.GetSection("Zabbix:ActiveAgents:web-01").Exists());
        Assert.Equal("zbx-01", passive["Zabbix:PassiveAgents:web-01:AllowedPeers:0"]);
        Assert.False(active.GetSection("Zabbix:PassiveAgents:web-01").Exists());
        Assert.Equal("zbx-01", active["Zabbix:ActiveAgents:web-01:ServerActive"]);
    }

    /// <summary>
    /// One program for every host: <c>AddZabbixAgents</c> and <c>AddZabbixPassiveAgents</c> start the agents of the rows the file
    /// wrote, and only those, so a file without <c>Server</c> registers no passive agent to fail its validation.
    /// </summary>
    [Theory]
    [InlineData("Server=127.0.0.1\nServerActive=127.0.0.1\n", true, true)]
    [InlineData("ServerActive=127.0.0.1\n", true, false)]
    [InlineData("Server=127.0.0.1\n", false, true)]
    [InlineData("Server=127.0.0.1\nServerActive=127.0.0.1\nStartAgents=0\n", true, false)]
    public void One_program_starts_the_agents_the_file_turns_on_and_no_other(string file, bool active, bool passive)
    {
        string path = Write("zabbix_agentd.conf", file + "Hostname=web-01\n");
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddZabbixAgentFile(path, "web-01");
        builder.AddZabbixAgents();
        builder.AddZabbixPassiveAgents();
        var services = new ServiceCollection();
        IConfiguration document = new ConfigurationBuilder().AddZabbixAgentFile(path, "web-01").Build();
        services.AddZabbixAgents(document).AddZabbixPassiveAgents(document);

        using IHost host = builder.Build();
        using ServiceProvider provider = services.BuildServiceProvider();

        foreach (IServiceProvider registered in new IServiceProvider[] { host.Services, provider })
        {
            Assert.Equal(active, registered.GetKeyedService<ZabbixActiveAgent>("web-01") is not null);
            Assert.Equal(passive, registered.GetKeyedService<ZabbixPassiveAgent>("web-01") is not null);
            Assert.Equal((active ? 1 : 0) + (passive ? 1 : 0), registered.GetServices<IHostedService>().Count());
            registered.GetRequiredService<IStartupValidator>().Validate();                         // what the start checks first
        }
    }

    [Fact]
    public void Include_reads_a_file_a_folder_and_a_wildcard_relative_to_the_file_and_rules_keep_their_order()
    {
        string path = Write("zabbix_agentd.conf", """
            ServerActive=zbx-01
            AllowKey=app.first
            Include=one.conf
            Include=folder
            Include=pattern/*.conf
            DenyKey=app.last
            """);
        Write("one.conf", "AllowKey=app.one\nInclude=nested/two.conf\n");
        Write("nested/two.conf", "AllowKey=app.two\n");
        Write("folder/a", "AllowKey=app.folder.a\n");
        Write("folder/b.txt", "AllowKey=app.folder.b\n");
        Write("pattern/c.conf", "AllowKey=app.pattern.c\n");
        Write("pattern/c.conf.bak", "AllowKey=app.pattern.backup\n");
        Write("pattern/d.conf", "AllowKey=app.pattern.d\n");

        IConfigurationRoot configuration = Read(path);

        Assert.Equal(["AllowKey=app.first", "AllowKey=app.one", "AllowKey=app.two", "AllowKey=app.folder.a", "AllowKey=app.folder.b",
                "AllowKey=app.pattern.c", "AllowKey=app.pattern.d", "DenyKey=app.last"],
            configuration.GetSection("Zabbix:ActiveAgents:web-01:KeyRules").GetChildren().OrderBy(rule => int.Parse(rule.Key, System.Globalization.CultureInfo.InvariantCulture)).Select(rule => rule.Value));
    }

    [Fact]
    public void An_absolute_include_is_read_as_written()
    {
        string included = Write("elsewhere/hostname.conf", "Hostname=from-include\n");
        string path = Write("zabbix_agentd.conf", $"ServerActive=zbx-01\nInclude={included}\n");

        Assert.Equal("from-include", Read(path)["Zabbix:ActiveAgents:web-01:HostName"]);
    }

    [Fact]
    public void A_parameter_given_twice_takes_the_last_value_as_zabbixs_agents_do()
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\nHostname=first\nInclude=later.conf\n");
        Write("later.conf", "Hostname=second\n");

        Assert.Equal("second", Read(path)["Zabbix:ActiveAgents:web-01:HostName"]);
    }

    [Fact]
    public void A_whole_value_in_braces_is_read_from_the_environment_and_an_unset_one_is_as_if_the_line_were_absent()
    {
        string variable = "ZBX_TEST_HOSTNAME_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        Environment.SetEnvironmentVariable(variable, "from-environment");
        try
        {
            string path = Write("zabbix_agentd.conf", $"ServerActive=zbx-01\nHostname=${{{variable}}}\nHostMetadata=${{{variable}_UNSET}}\n");

            IConfigurationRoot configuration = Read(path);

            Assert.Equal("from-environment", configuration["Zabbix:ActiveAgents:web-01:HostName"]);
            Assert.Null(configuration["Zabbix:ActiveAgents:web-01:HostMetadata"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Theory]
    [InlineData("30s", 30)]
    [InlineData("2m", 120)]
    [InlineData("1h", 3_600)]
    [InlineData("1d", 86_400)]
    [InlineData("1K", 1_024)]
    public void A_number_takes_the_suffixes_both_agents_read(string written, int seconds)
    {
        string path = Write("zabbix_agentd.conf", $"ServerActive=zbx-01\nRefreshActiveChecks={written}\n");

        (ZabbixActiveAgentOptions? active, _) = Bind(configuration => configuration.AddZabbixAgentFile(path, "web-01"));

        Assert.Equal(TimeSpan.FromSeconds(seconds), active?.RefreshInterval);
    }

    [Theory]
    [InlineData("RefreshActiveChecks=1w", "wrong value of \"RefreshActiveChecks\" in config file \"{0}\", line 2")]
    [InlineData("RefreshActiveChecks=1G", "wrong value of \"RefreshActiveChecks\" in config file \"{0}\", line 2")]
    [InlineData("RefreshActiveChecks=9999999T", "wrong value of \"RefreshActiveChecks\" in config file \"{0}\", line 2")]
    [InlineData("RefreshActiveChecks=5x", "wrong value of \"RefreshActiveChecks\" in config file \"{0}\", line 2")]
    [InlineData("hostname=web-01", "unknown parameter \"hostname\" in config file \"{0}\", line 2")]
    [InlineData("NoSuchParameter=1", "unknown parameter \"NoSuchParameter\" in config file \"{0}\", line 2")]
    [InlineData("Hostname", "invalid entry \"Hostname\" (not following \"parameter=value\" notation) in config file \"{0}\", line 2")]
    [InlineData("RefreshActiveChecks=0", "wrong value of \"RefreshActiveChecks\" in config file \"{0}\", line 2")]
    [InlineData("Timeout=31", "wrong value of \"Timeout\" in config file \"{0}\", line 2")]
    [InlineData("ListenPort=port", "wrong value of \"ListenPort\" in config file \"{0}\", line 2")]
    [InlineData("TLSConnect=tls", "wrong value of \"TLSConnect\" in config file \"{0}\", line 2")]
    [InlineData("TLSAccept=psk,none", "wrong value of \"TLSAccept\" in config file \"{0}\", line 2")]
    public void A_line_zabbixs_agent_refuses_is_refused_with_its_message(string line, string message)
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\n" + line + "\n");

        Assert.Equal(Refuses + string.Format(System.Globalization.CultureInfo.InvariantCulture, message, path), Refusal(path));
    }

    [Fact]
    public void Without_a_hostname_both_rows_take_the_machines_host_name_as_zabbixs_agent_computes_it()
    {
        string path = Write("zabbix_agentd.conf", "Server=zbx-01\nServerActive=zbx-01\n");

        (ZabbixActiveAgentOptions? active, ZabbixPassiveAgentOptions? passive) = Bind(configuration => configuration.AddZabbixAgentFile(path, "edge"), "edge");

        // HostnameItem's default, system.hostname: the whole name on Linux and macOS, the NetBIOS name on Windows; not the rows' name.
        string machine = OperatingSystem.IsWindows() ? Environment.MachineName : System.Net.Dns.GetHostName();
        Assert.Equal(machine, active?.HostName);
        Assert.Equal(machine, passive?.HostName);
    }

    [Fact]
    public void A_hostname_item_of_system_hostname_is_answered_as_the_bundled_item_answers_it()
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\nHostnameItem=system.hostname[shorthost,lower]\n");

        // Zabbix's "lower" transform lowercases the name; nothing is normalized for comparison.
#pragma warning disable CA1308
        Assert.Equal(System.Net.Dns.GetHostName().Split('.')[0].ToLowerInvariant(), Read(path)["Zabbix:ActiveAgents:web-01:HostName"]);
#pragma warning restore CA1308
    }

    [Fact]
    public void A_hostname_item_the_sdk_cannot_answer_is_refused_naming_it_unless_a_hostname_is_set()
    {
        string refused = Write("refused.conf", "ServerActive=zbx-01\nHostnameItem=system.run[hostname -s]\n");
        string named = Write("named.conf", "ServerActive=zbx-01\nHostname=web-01.example\nHostnameItem=system.run[hostname -s]\n");

        string message = Refusal(refused);

        Assert.Contains("HostnameItem", message, StringComparison.Ordinal);
        Assert.Contains("set Hostname", message, StringComparison.Ordinal);
        Assert.EndsWith($"in config file \"{refused}\", line 2", message, StringComparison.Ordinal);
        Assert.Equal("web-01.example", Read(named)["Zabbix:ActiveAgents:web-01:HostName"]);         // Hostname wins, as upstream's does
    }

    [Fact]
    public void A_host_metadata_item_is_written_when_the_file_sets_no_host_metadata_and_left_out_when_it_does()
    {
        string item = Write("item.conf", "ServerActive=zbx-01\nHostMetadataItem=system.uname\n");
        string both = Write("both.conf", "ServerActive=zbx-01\nHostMetadata=Linux web\nHostMetadataItem=system.uname\n");

        (ZabbixActiveAgentOptions? fromItem, _) = Bind(configuration => configuration.AddZabbixAgentFile(item, "web-01"));
        (ZabbixActiveAgentOptions? fromBoth, _) = Bind(configuration => configuration.AddZabbixAgentFile(both, "web-01"));

        Assert.Equal((null, "system.uname"), (fromItem?.HostMetadata, fromItem?.HostMetadataItem));
        Assert.Equal(("Linux web", null), (fromBoth?.HostMetadata, fromBoth?.HostMetadataItem));
    }

    [Fact]
    public void Several_host_names_are_refused_because_an_agent_answers_for_one()
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\nHostname=web-01,web-02\n");

        Assert.Contains("Hostname", Refusal(path), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("AllowKeyRegexp=^system\\.run\\[.*\\]$")]
    [InlineData("DenyKeyRegexp=^vfs\\.file\\..*$")]
    public void A_regular_expression_key_rule_is_refused_because_leaving_it_out_would_change_what_the_agent_answers(string line)
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\n" + line + "\n");

        Assert.Contains(line[..line.IndexOf('=', StringComparison.Ordinal)], Refusal(path), StringComparison.Ordinal);
    }

    [Fact]
    public void An_include_that_is_missing_or_a_wildcard_short_of_the_last_component_is_refused()
    {
        string missing = Write("missing.conf", "Include=nowhere.conf\n");
        string early = Write("early.conf", "Include=parts*/agent.conf\n");
        string bare = Write("bare.conf", "Include=*.conf\n");

        Assert.Equal(Refuses + Path.Combine(_folder.FullName, "nowhere.conf") + ": No such file or directory", Refusal(missing));
        Assert.Equal(Refuses + "parts*/agent.conf: glob pattern should be the last component of the path", Refusal(early));
        Assert.Equal(Refuses + "*.conf: path should be absolute", Refusal(bare));
    }

    // An Include's split into a folder and a pattern, as text on every system: Windows takes a backslash where it takes a
    // forward slash, and a root keeps its separator; elsewhere only a forward slash separates.
    [Theory]
    [InlineData(@"zabbix_agentd.d\*.conf", true, "zabbix_agentd.d", "*.conf")]
    [InlineData(@".\zabbix_agent2.d\plugins.d\*.conf", true, @".\zabbix_agent2.d\plugins.d", "*.conf")]
    [InlineData(@"C:\zabbix\conf.d\*.conf", true, @"C:\zabbix\conf.d", "*.conf")]
    [InlineData(@"C:/zabbix/conf.d/*.conf", true, "C:/zabbix/conf.d", "*.conf")]
    [InlineData(@"\\server\share\*.conf", true, @"\\server\share", "*.conf")]
    [InlineData(@"C:\*.conf", true, @"C:\", "*.conf")]
    [InlineData(@"\*.conf", true, @"\", "*.conf")]
    [InlineData("zabbix_agentd.d/*.conf", true, "zabbix_agentd.d", "*.conf")]
    [InlineData("zabbix_agentd.d/*.conf", false, "zabbix_agentd.d", "*.conf")]
    [InlineData("/etc/zabbix/zabbix_agentd.d/*.conf", false, "/etc/zabbix/zabbix_agentd.d", "*.conf")]
    [InlineData("/*.conf", false, "/", "*.conf")]
    [InlineData(@"conf\d/*.conf", false, @"conf\d", "*.conf")]
    [InlineData(@"C:\zabbix\agent.conf", true, @"C:\zabbix\agent.conf", null)]
    public void An_includes_folder_and_pattern_are_split_at_the_systems_separators(string value, bool windows, string path, string? pattern)
        => Assert.Equal((path, pattern), Community.Zabbix.Hosting.ZabbixAgentFile.SplitInclude(value, windows));

    [Theory]
    [InlineData(@"zabbix_agentd.d\*.conf")]
    [InlineData(@"C:\zabbix\conf.d\*.conf")]
    [InlineData(@"\\server\share\*.conf")]
    public void A_backslash_include_with_a_wildcard_is_one_relative_file_name_outside_windows_and_refused_as_zabbix_refuses_it(string value)
    {
        FormatException refused = Assert.Throws<FormatException>(() => Community.Zabbix.Hosting.ZabbixAgentFile.SplitInclude(value, windows: false));

        Assert.Equal(Refuses + value + ": path should be absolute", refused.Message);
    }

    [Fact]
    public void A_wildcard_before_a_backslash_on_windows_is_refused_as_short_of_the_last_component()
    {
        FormatException refused = Assert.Throws<FormatException>(() => Community.Zabbix.Hosting.ZabbixAgentFile.SplitInclude(@"C:\parts*\agent.conf", windows: true));

        Assert.Equal(Refuses + @"C:\parts*\agent.conf: glob pattern should be the last component of the path", refused.Message);
    }

    [Theory]
    [InlineData("zabbix_agentd.d", true, false)]
    [InlineData(@".\zabbix_agentd.d", true, false)]
    [InlineData(@"C:\zabbix\conf.d", true, true)]
    [InlineData(@"C:\", true, true)]
    [InlineData(@"\\server\share", true, true)]
    [InlineData("/etc/zabbix", true, true)]
    [InlineData("/etc/zabbix", false, true)]
    [InlineData(@"\\server\share", false, false)]
    [InlineData(@"C:\zabbix\conf.d", false, false)]
    public void An_includes_folder_is_rooted_as_the_system_roots_it_with_a_unc_root_rooted_on_windows(string path, bool windows, bool rooted)
        => Assert.Equal(rooted, Community.Zabbix.Hosting.ZabbixAgentFile.IsRooted(path, windows));

    [Fact]
    public void An_includes_pattern_ignores_case_on_windows_only()
    {
        Assert.Matches(Community.Zabbix.Hosting.ZabbixAgentFile.Glob("*.conf", windows: true), "USERPARAMETERS.CONF");
        Assert.DoesNotMatch(Community.Zabbix.Hosting.ZabbixAgentFile.Glob("*.conf", windows: false), "USERPARAMETERS.CONF");
        Assert.Matches(Community.Zabbix.Hosting.ZabbixAgentFile.Glob("*.conf", windows: false), "userparameters.conf");
    }

    [Fact]
    public void On_windows_a_relative_include_with_a_backslash_and_a_wildcard_reads_the_matching_files()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A backslash separates a path only on Windows; elsewhere the text tests hold the split.");
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\nInclude=zabbix_agentd.d\\*.conf\n");
        Write("zabbix_agentd.d/a.conf", "AllowKey=app.a\n");
        Write("zabbix_agentd.d/b.conf", "AllowKey=app.b\n");
        Write("zabbix_agentd.d/c.txt", "AllowKey=app.c\n");

        AssertRules(Read(path), @"zabbix_agentd.d\*.conf", Path.Combine(_folder.FullName, "zabbix_agentd.d"), ["AllowKey=app.a", "AllowKey=app.b"]);
    }

    [Fact]
    public void On_windows_an_absolute_include_with_backslashes_and_a_wildcard_reads_the_matching_files()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "A backslash separates a path only on Windows; elsewhere the text tests hold the split.");
        string folder = Path.Combine(_folder.FullName, "conf.d");
        string include = folder.Replace('/', '\\') + @"\*.conf";
        string path = Write("zabbix_agentd.conf", $"ServerActive=zbx-01\nInclude={include}\n");
        Write("conf.d/a.conf", "AllowKey=app.a\n");
        Write("conf.d/b.conf.bak", "AllowKey=app.backup\n");

        AssertRules(Read(path), include, folder, ["AllowKey=app.a"]);
    }

    // The key rules the file gave, with what a failure needs to be read where it ran: the pattern, the folder and its files.
    private static void AssertRules(IConfigurationRoot configuration, string include, string folder, string[] expected)
    {
        string[] rules = [.. configuration.GetSection("Zabbix:ActiveAgents:web-01:KeyRules").GetChildren()
            .OrderBy(rule => int.Parse(rule.Key, System.Globalization.CultureInfo.InvariantCulture)).Select(rule => rule.Value!)];
        string files = Directory.Exists(folder) ? string.Join(", ", Directory.EnumerateFiles(folder).Select(Path.GetFileName)) : "(no folder)";
        Assert.True(rules.SequenceEqual(expected),
            $"Include={include} in folder {folder} with files [{files}] gave [{string.Join(", ", rules)}], not [{string.Join(", ", expected)}].");
    }

    [Fact]
    public void An_include_that_includes_itself_is_refused_after_ten_levels()
    {
        string path = Write("zabbix_agentd.conf", "Include=zabbix_agentd.conf\n");

        Assert.StartsWith(Refuses + "Recursion detected! Skipped processing of '", Refusal(path), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_file_fails_unless_it_is_optional()
    {
        string path = Path.Combine(_folder.FullName, "absent.conf");

        Assert.Throws<FileNotFoundException>(() => Read(path));
        Assert.Empty(new ConfigurationBuilder().AddZabbixAgentFile(path, "web-01", optional: true).Build().AsEnumerable());
    }

    [Fact]
    public async Task A_change_to_the_file_is_read_again_when_reload_on_change_is_asked()
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\nHostname=before\n");
        IConfigurationRoot configuration = new ConfigurationBuilder().AddZabbixAgentFile(path, "web-01", optional: false, reloadOnChange: true).Build();
        var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable _ = Microsoft.Extensions.Primitives.ChangeToken.OnChange(configuration.GetReloadToken, () =>
        {
            if (configuration["Zabbix:ActiveAgents:web-01:HostName"] == "after") reloaded.TrySetResult();
        });

        Write("zabbix_agentd.conf", "ServerActive=zbx-01\nHostname=after\n");
        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(30), TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal("after", configuration["Zabbix:ActiveAgents:web-01:HostName"]);
    }

    [Fact]
    public void A_stream_is_read_as_a_file_without_a_location()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("ServerActive=zbx-01\nHostname=from-stream\n"));

        IConfigurationRoot configuration = new ConfigurationBuilder().AddZabbixAgentStream(stream, "web-01").Build();

        Assert.Equal("from-stream", configuration["Zabbix:ActiveAgents:web-01:HostName"]);
    }

    [Fact]
    public void The_source_can_be_set_up_by_hand_with_a_file_provider()
    {
        string path = Write("zabbix_agentd.conf", "ServerActive=zbx-01\n");

        IConfigurationRoot configuration = new ConfigurationBuilder().AddZabbixAgentFile(source =>
        {
            source.Path = "zabbix_agentd.conf";
            source.Name = "db-01";
            source.FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(_folder.FullName);
        }).Build();

        Assert.Equal("zbx-01", configuration["Zabbix:ActiveAgents:db-01:ServerActive"]);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void A_name_is_required_and_cannot_hold_the_key_delimiter()
    {
        var builder = new ConfigurationBuilder();

        Assert.Throws<ArgumentException>(() => builder.AddZabbixAgentFile("zabbix_agentd.conf", ""));
        Assert.Throws<ArgumentException>(() => builder.AddZabbixAgentFile("zabbix_agentd.conf", "web:01"));
        Assert.Throws<ArgumentException>(() => builder.AddZabbixAgentFile("", "web-01"));
        Assert.Throws<ArgumentNullException>(() => ((IConfigurationBuilder)null!).AddZabbixAgentFile("zabbix_agentd.conf", "web-01"));
        Assert.Throws<InvalidOperationException>(() => builder.AddZabbixAgentFile(source => source.Path = "zabbix_agentd.conf").Build());
    }
}
