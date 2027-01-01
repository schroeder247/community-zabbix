// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Text.Json;
using Community.Zabbix.PowerShell.Commands;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Every request the configuration commands send, in order and in full, and what they write: the commands call the SDK's
/// configuration document, host copy and trapper lookup, and these hold them to the requests and the text they made
/// when the module did the work itself.
/// </summary>
public sealed class ConfigurationCommandRequestTests
{
    private const string Export = """{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","name":"Web server","items":[{"name":"web-01","key":"k"}]}],"triggers":[{"name":"t","expression":"last(/web-01/k)=0"}]}}""";

    // The requests after the connection's own (apiinfo.version and the user.* calls), as method and compact parameters.
    private static string[] Sent(FakeZabbix server)
        => [.. server.Calls
            .Where(call => !call.Method.StartsWith("apiinfo.", StringComparison.Ordinal) && !call.Method.StartsWith("user.", StringComparison.Ordinal))
            .Select(call => call.Method + " " + JsonSerializer.Serialize(call.Params))];

    private static string Renamed(string to)
        => "{\"zabbix_export\":{\"version\":\"7.0\",\"hosts\":[{\"host\":\"" + to + "\",\"name\":\"" + to + "\",\"items\":[{\"name\":\"web-01\",\"key\":\"k\"}]}],\"triggers\":[{\"name\":\"t\",\"expression\":\"last(/" + to + "/k)=0\"}]}}";

    [Theory]
    [InlineData("Copy-ZbxHost -Id 10084 -NewName web-02 -Confirm:$false")]
    [InlineData("Copy-ZbxHost -Id 10084 web-02 -Confirm:$false")]
    public async Task Copy_ZbxHost_reads_the_source_exports_it_and_imports_it_renamed_creating_what_is_missing(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01","name":"Web server"}]""");
        server.On("configuration.export", JsonSerializer.Serialize(Export));
        server.On("configuration.import", "true");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.Empty(run.Errors);
        Assert.Empty(run.Output);
        // The SDK's copy reads one host and always reads the copy back, which it returns; without -PassThru the command
        // writes nothing of it.
        string rules = """{"discoveryRules":{"createMissing":true,"updateExisting":false},"graphs":{"createMissing":true,"updateExisting":false},"hosts":{"createMissing":true,"updateExisting":false},"httptests":{"createMissing":true,"updateExisting":false},"items":{"createMissing":true,"updateExisting":false},"templateLinkage":{"createMissing":true},"triggers":{"createMissing":true,"updateExisting":false},"valueMaps":{"createMissing":true,"updateExisting":false}}""";
        Assert.Equal(
            [
                """host.get {"hostids":["10084"],"limit":2}""",
                """configuration.export {"format":"json","options":{"hosts":["10084"]}}""",
                "configuration.import {\"format\":\"json\",\"source\":" + JsonSerializer.Serialize(Renamed("web-02")) + ",\"rules\":" + rules + "}",
                """host.get {"filter":{"host":"web-02"},"limit":2}""",
            ],
            Sent(server));
    }

    [Fact]
    public async Task Copy_ZbxHost_Force_updates_what_exists_and_PassThru_reads_the_copy_back_by_name()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01","name":"Web server"}]""");
        server.On("configuration.export", JsonSerializer.Serialize(Export));
        server.On("configuration.import", "true");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Copy-ZbxHost -Id 10084 -NewName web-02 -Force -PassThru -Confirm:$false");

        Assert.Empty(run.Errors);
        Assert.Equal(10084UL, Assert.IsType<ZabbixHost>(Assert.Single(run.Output).BaseObject).HostId);
        string[] sent = Sent(server);
        Assert.Equal(4, sent.Length);
        Assert.Equal(
            "configuration.import {\"format\":\"json\",\"source\":" + JsonSerializer.Serialize(Renamed("web-02")) + ",\"rules\":"
            + """{"discoveryRules":{"createMissing":true,"updateExisting":true},"graphs":{"createMissing":true,"updateExisting":true},"hosts":{"createMissing":true,"updateExisting":true},"httptests":{"createMissing":true,"updateExisting":true},"items":{"createMissing":true,"updateExisting":true},"templateLinkage":{"createMissing":true},"triggers":{"createMissing":true,"updateExisting":true},"valueMaps":{"createMissing":true,"updateExisting":true}}""" + "}",
            sent[2]);
        Assert.Equal("""host.get {"filter":{"host":"web-02"},"limit":2}""", sent[3]);
    }

    [Theory]
    [InlineData("Copy-ZbxTemplate -Id 1 -NewName tpl-copy -Confirm:$false")]
    [InlineData("Copy-ZbxTemplate -Id 1 tpl-copy -Confirm:$false")]
    public async Task Copy_ZbxTemplate_exports_the_template_and_imports_it_renamed(string command)
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("template.get", """[{"templateid":"1","host":"tpl-app","name":"Application"}]""");
        server.On("configuration.export", JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","templates":[{"template":"tpl-app","name":"Application","items":[{"key":"k"}]}],"graphs":[{"name":"g","graph_items":[{"item":{"host":"tpl-app","key":"k"}}]}]}}"""));
        server.On("configuration.import", "true");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(command);

        Assert.Empty(run.Errors);
        string[] sent = Sent(server);
        Assert.Equal("""configuration.export {"format":"json","options":{"templates":["1"]}}""", sent[1]);
        using JsonDocument import = JsonDocument.Parse(sent[2]["configuration.import ".Length..]);
        Assert.Equal(
            """{"zabbix_export":{"version":"7.0","templates":[{"template":"tpl-copy","name":"tpl-copy","items":[{"key":"k"}]}],"graphs":[{"name":"g","graph_items":[{"item":{"host":"tpl-copy","key":"k"}}]}]}}""",
            import.RootElement.GetProperty("source").GetString());
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" -Force -PassThru", true)]
    public async Task Copy_ZbxTemplate_reads_the_source_exports_it_imports_it_renamed_and_reads_the_copy_back(string switches, bool force)
    {
        const string export = """{"zabbix_export":{"version":"7.0","templates":[{"template":"tpl-app","name":"Application","items":[{"key":"k"}]}]}}""";
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("template.get", """[{"templateid":"1","host":"tpl-app","name":"Application"}]""");
        server.On("configuration.export", JsonSerializer.Serialize(export));
        server.On("configuration.import", "true");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Copy-ZbxTemplate -Id 1 -NewName tpl-copy -Confirm:$false" + switches);

        Assert.Empty(run.Errors);
        Assert.Equal(force ? 1 : 0, run.Output.Count);
        string update = force ? "true" : "false";
        string rules = "{\"discoveryRules\":{\"createMissing\":true,\"updateExisting\":" + update + "},\"graphs\":{\"createMissing\":true,\"updateExisting\":" + update
            + "},\"httptests\":{\"createMissing\":true,\"updateExisting\":" + update + "},\"items\":{\"createMissing\":true,\"updateExisting\":" + update
            + "},\"templateLinkage\":{\"createMissing\":true},\"templates\":{\"createMissing\":true,\"updateExisting\":" + update + "},\"templateDashboards\":{\"createMissing\":true,\"updateExisting\":" + update
            + "},\"triggers\":{\"createMissing\":true,\"updateExisting\":" + update + "},\"valueMaps\":{\"createMissing\":true,\"updateExisting\":" + update + "}}";
        string[] sent = Sent(server);
        Assert.Equal(
            [
                """template.get {"templateids":["1"]}""",
                """configuration.export {"format":"json","options":{"templates":["1"]}}""",
                "configuration.import {\"format\":\"json\",\"source\":" + JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","templates":[{"template":"tpl-copy","name":"tpl-copy","items":[{"key":"k"}]}]}}""") + ",\"rules\":" + rules + "}",
                """template.get {"filter":{"host":"tpl-copy"},"limit":2}""",
            ],
            sent);
    }

    [Theory]
    [InlineData("Copy-ZbxHost web-01, web-03 -NewName web-02 -Confirm:$false", "host.get", "hostid", "host", "web-03")]
    [InlineData("'web-01', 'web-03' | Copy-ZbxHost -NewName web-02 -Confirm:$false", "host.get", "hostid", "host", "web-03")]
    [InlineData("Copy-ZbxTemplate web-01, web-03 -NewName web-02 -Confirm:$false", "template.get", "templateid", "templates", "web-03")]
    public async Task A_copy_of_several_sources_to_one_NewName_copies_the_first_and_refuses_each_other(string script, string get, string idField, string exported, string refused)
    {
        // Two sources imported under one name would be merged into one copy: the second import finds the first copy and
        // adds what it lacks.
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On(get, request =>
        {
            string all = $$"""[{"{{idField}}":"1","host":"web-01","name":"web-01"},{"{{idField}}":"3","host":"web-03","name":"web-03"}]""";
            string text = request.GetRawText();
            return text.Contains("\"3\"", StringComparison.Ordinal) || text.Contains("web-03", StringComparison.Ordinal) && !text.Contains("web-01", StringComparison.Ordinal)
                ? $$"""[{"{{idField}}":"3","host":"web-03","name":"web-03"}]"""
                : text.Contains("\"1\"", StringComparison.Ordinal) || text.Contains("web-02", StringComparison.Ordinal) || text.Contains("web-01", StringComparison.Ordinal) && !text.Contains("web-03", StringComparison.Ordinal)
                    ? $$"""[{"{{idField}}":"1","host":"web-01","name":"web-01"}]"""
                    : all;
        });
        server.On("configuration.export", request => JsonSerializer.Serialize(exported == "host"
            ? """{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","name":"web-01"}]}}"""
            : """{"zabbix_export":{"version":"7.0","templates":[{"template":"web-01","name":"web-01"}]}}"""));
        server.On("configuration.import", "true");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke(script);

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Equal("ZabbixCopyNeedsOneSource," + (get == "host.get" ? typeof(CopyZbxHostCommand) : typeof(CopyZbxTemplateCommand)).FullName, error.FullyQualifiedErrorId);
        Assert.Equal(ErrorCategory.InvalidArgument, error.CategoryInfo.Category);
        Assert.Contains(refused, error.Exception.Message, StringComparison.Ordinal);
        Assert.Contains(refused, error.TargetObject?.ToString(), StringComparison.Ordinal);
        Assert.Single(server.ParamsOf("configuration.export"));
        Assert.Single(server.ParamsOf("configuration.import"));
    }

    [Fact]
    public async Task Export_ZbxConfiguration_writes_one_exports_json_as_the_server_wrote_it()
    {
        const string written = "{\n    \"zabbix_export\": {\"version\": \"7.0\", \"hosts\": [{\"host\": \"web-01\"}]}\n}";
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01"}]""");
        server.On("configuration.export", JsonSerializer.Serialize(written));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Export-ZbxConfiguration -HostReference web-01");

        Assert.Empty(run.Errors);
        Assert.Equal(written, Assert.Single(run.Output).BaseObject);
        Assert.Equal("""configuration.export {"format":"json","options":{"hosts":["10084"]}}""", Sent(server)[^1]);
    }

    [Fact]
    public async Task Export_ZbxConfiguration_merges_json_batches_into_one_compact_document_and_redacts_it()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hostgroup.get", """[{"groupid":"7","name":"Web servers"}]""");
        server.On("host.get", FakeZabbix.Hosts(("1", "h1"), ("2", "h2"), ("3", "h3")));
        server.On("configuration.export", parameters =>
        {
            string[] hosts = [.. parameters.GetProperty("options").GetProperty("hosts").EnumerateArray().Select(id => id.GetString()!)];
            return JsonSerializer.Serialize("{\"zabbix_export\": {\"version\": \"7.0\", \"host_groups\": [{\"name\": \"Web servers\"}], \"hosts\": ["
                + string.Join(", ", hosts.Select(id => "{\"host\": \"h" + id + "\", \"ipmi_password\": \"s" + id + "\"}")) + "]}}");
        });
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Export-ZbxConfiguration -HostGroup 'Web servers' -BatchSize 2 -WarningAction SilentlyContinue");

        Assert.Empty(run.Errors);
        Assert.Equal(
            """{"zabbix_export":{"version":"7.0","host_groups":[{"name": "Web servers"}],"hosts":[{"host": "h1", "ipmi_password": "***REDACTED***"},{"host": "h2", "ipmi_password": "***REDACTED***"},{"host": "h3", "ipmi_password": "***REDACTED***"}]}}""",
            Assert.Single(run.Output).BaseObject);
        string[] exports = [.. Sent(server).Where(call => call.StartsWith("configuration.export", StringComparison.Ordinal))];
        Assert.Equal(
            [
                """configuration.export {"format":"json","options":{"hosts":["1","2"],"host_groups":["7"]}}""",
                """configuration.export {"format":"json","options":{"hosts":["3"]}}""",
            ],
            exports);
    }

    [Fact]
    public async Task Export_ZbxConfiguration_refuses_json_it_cannot_read_with_the_readers_message()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("host.get", """[{"hostid":"10084","host":"web-01"}]""");
        server.On("configuration.export", JsonSerializer.Serialize("""{"zabbix_export": """));
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Export-ZbxConfiguration -HostReference web-01");

        Assert.Empty(run.Output);
        ErrorRecord error = Assert.Single(run.Errors);
        Assert.StartsWith("ZabbixConfigurationUnredactable,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        Assert.Equal(
            "The document cannot be read as JSON, so its secrets cannot be found: Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. LineNumber: 0 | BytePositionInLine: 18.",
            error.Exception.Message);
    }

    [Fact]
    public void Test_ZbxConfiguration_counts_json_secrets_and_none_in_json_it_cannot_read()
    {
        using Shell shell = Shell.Open();

        Run run = shell.Invoke("""
            '{"zabbix_export":{"hosts":[{"ipmi_password":"a","items":[{"password":"b","ssl_key_password":""}]}]}}' | Test-ZbxConfiguration
            '{"zabbix_export":{"hosts":[{"ipmi_password":"a"' | Test-ZbxConfiguration
            """);

        Assert.Empty(run.Errors);
        Assert.Equal([2, 0], run.Output.Select(o => ((ZabbixConfigurationTestResult)o.BaseObject).PlaintextSecretCount));
    }

    [Fact]
    public async Task The_trapper_from_the_api_is_the_active_ha_nodes_address_and_its_port_else_the_default()
    {
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("hanode.get", """[{"address":"","status":"3"},{"address":"zabbix-a","status":"3"}]""");
        using Shell shell = Shell.Open();
        shell.Connect(server);

        Run run = shell.Invoke("Resolve-ZbxTestTrapper");

        Assert.Empty(run.Errors);
        Assert.Equal(["zabbix-a:10051"], run.Output.Select(o => ZabbixEndPoint.Format((System.Net.DnsEndPoint)o.BaseObject)));
        Assert.Equal(["""hanode.get {"filter":{"status":3},"output":["address","port","status"]}"""], Sent(server));
    }
}
