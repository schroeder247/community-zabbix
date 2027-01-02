// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text.Json;
using Community.Zabbix.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// ADR 0023, section 2: a configuration document in JSON is the SDK's, so a program exports, merges, redacts, renames,
/// imports and copies as a script does, with the same calls; and the export formats are the model's enum, written as
/// the strings the API takes.
/// </summary>
public sealed class ConfigurationDocumentTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed record Api(ZabbixClient Zabbix, FakeZabbixApi Script, ServiceProvider Provider) : IDisposable
    {
        public void Dispose() => Provider.Dispose();
    }

    private static Api Build(Func<FakeZabbixApi, FakeZabbixApi> script)
    {
        var services = new ServiceCollection();
        FakeZabbixApi fake = script(new FakeZabbixApi());
        services.AddSingleton(fake);
        services.AddZabbixClient().Configure(options => { options.Endpoint = new Uri("https://zbx.example/api_jsonrpc.php"); options.ApiToken = "tok"; });
        services.AddZabbixClient().UseFakeApi(fake);
        ServiceProvider provider = services.BuildValidated();
        return new Api(provider.GetRequiredService<ZabbixClient>(), provider.GetRequiredService<FakeZabbixApi>(), provider);
    }

    // The calls the fake saw after the client's own version read, as method and compact parameters.
    private static string[] Sent(FakeZabbixApi api)
        => [.. api.Calls.Where(call => call.Method != new ZabbixApiMethod("apiinfo.version")).Select(call => call.Method + " " + JsonSerializer.Serialize(call.Parameters))];

    [Theory]
    [InlineData(ZabbixConfigurationFormat.Json, "json")]
    [InlineData(ZabbixConfigurationFormat.Xml, "xml")]
    [InlineData(ZabbixConfigurationFormat.Yaml, "yaml")]
    public async Task A_format_is_sent_as_the_lowercase_string_the_api_takes(ZabbixConfigurationFormat format, string wire)
    {
        using Api api = Build(script => script.On("configuration.export", "\"<zabbix_export/>\""));

        await api.Zabbix.Configuration.ExportAsync(new ZabbixConfigurationExportRequest(format, new ZabbixConfigurationExportOptionRequest { Hosts = [1] }), Cancel);

        Assert.Equal(wire, Assert.Single(api.Script.ParamsOf("configuration.export")).GetProperty("format").GetString());
        Assert.Equal(format, JsonSerializer.Deserialize<ZabbixConfigurationFormat>("\"" + wire + "\""));
    }

    [Fact]
    public void The_model_has_the_three_formats_the_import_takes_and_json_is_the_default()
    {
        Assert.Equal([ZabbixConfigurationFormat.Json, ZabbixConfigurationFormat.Xml, ZabbixConfigurationFormat.Yaml], Enum.GetValues<ZabbixConfigurationFormat>());
        Assert.Equal(ZabbixConfigurationFormat.Json, default);
    }

    [Fact]
    public void A_document_keeps_its_text_as_it_was_read()
    {
        const string json = "{\n  \"zabbix_export\": {\"version\": \"7.0\", \"hosts\": [{\"host\": \"web-01\"}]}\n}";

        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse(json);

        Assert.Equal(json, document.ToString());
        Assert.Equal(0, document.SecretCount);
        Assert.Same(document, document.Redact());
    }

    [Theory]
    [InlineData("""{"zabbix_export": """)]
    [InlineData("zabbix_export:\n  version: '7.0'\n")]
    [InlineData("""{"a":1} {"b":2}""")]
    [InlineData("")]
    public void Text_that_is_not_one_json_value_is_refused(string text)
        => Assert.ThrowsAny<JsonException>(() => ZabbixConfigurationDocument.Parse(text));

    [Fact]
    public void Redact_replaces_each_secret_value_whole_and_keeps_the_rest_byte_for_byte()
    {
        const string json = """{"password":"p1", "ipmi_password" : "p\"2", "client_secret":{"a":[1,2]},"details":{"authpassphrase":17},"name":"kept","password":"","privpassphrase":null}""";

        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse(json);
        ZabbixConfigurationDocument redacted = document.Redact();

        Assert.Equal(4, document.SecretCount);
        Assert.Equal(
            """{"password":"***REDACTED***", "ipmi_password" : "***REDACTED***", "client_secret":"***REDACTED***","details":{"authpassphrase":"***REDACTED***"},"name":"kept","password":"","privpassphrase":null}""",
            redacted.ToString());
        Assert.Equal(0, redacted.SecretCount);
        Assert.Equal(4, redacted.RedactedSecretCount);
        Assert.Equal(4, ZabbixConfigurationDocument.Parse(redacted.ToString()).RedactedSecretCount);   // the placeholder is no secret, and is counted
        Assert.Equal(0, ZabbixConfigurationDocument.Parse(redacted.ToString()).SecretCount);
    }

    [Fact]
    public void A_community_is_a_secret_and_a_secret_that_is_only_a_user_macro_is_kept()
    {
        // An SNMP interface's community is a password in all but name. A value that is one user macro discloses nothing (the
        // macro's value is kept apart, a secret macro's never exported) and an import needs it, so it stays; a value that
        // only starts with one does not.
        const string json = """{"details":{"community":"public","authpassphrase":"{$SNMP_AUTH}"},"snmp_community":"{$SNMP_COMMUNITY:\"core\"}","password":"{$PASS}x"}""";

        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse(json);

        Assert.Equal(2, document.SecretCount);
        Assert.Equal(
            """{"details":{"community":"***REDACTED***","authpassphrase":"{$SNMP_AUTH}"},"snmp_community":"{$SNMP_COMMUNITY:\"core\"}","password":"***REDACTED***"}""",
            document.Redact().ToString());
    }

    [Theory]
    [InlineData("{$PASS}", false)]
    [InlineData("{$PASS:\"db\"}", false)]
    [InlineData("{$PASS: \"db\"}", false)]                                                   // a space before the context, as the API reads it
    [InlineData("{$PASS:regex:\"^db\"}", false)]
    [InlineData("{$PASS:db}", false)]
    [InlineData("{#SNMP_COMMUNITY}", false)]                                                  // a host prototype's LLD macro: discovered, not a secret
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("***REDACTED***", false)]                                                     // already redacted
    [InlineData("hunter2", true)]
    [InlineData("{$PASS}x", true)]
    [InlineData("{$pass}", true)]                                                             // not a macro: a name is upper case
    [InlineData("{{$PASS}.regsub(\"(.*)\", \\1)}", true)]                                     // a macro function's text is more than the macro
    public void A_secret_s_value_is_plaintext_unless_it_is_empty_one_macro_as_the_api_reads_one_or_the_placeholder(string? value, bool plaintext)
        => Assert.Equal(plaintext, ZabbixConfigurationDocument.IsPlaintextSecret(value));

    [Fact]
    public void A_secret_that_is_one_macro_with_a_spaced_or_regex_context_or_an_lld_macro_is_kept()
    {
        // The SDK's own macro grammar reads these as macros (ZabbixMacroGrammar): their names disclose nothing, and an
        // import of the redacted document needs them as they are.
        const string json = """{"details":{"community":"{#SNMP_COMMUNITY}","authpassphrase":"{$AUTH: \"core\"}","privpassphrase":"{$PRIV:regex:\"^c\"}"},"password":"hunter2"}""";

        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse(json);

        Assert.Equal(1, document.SecretCount);
        Assert.Equal(json.Replace("hunter2", "***REDACTED***", StringComparison.Ordinal), document.Redact().ToString());
    }

    [Fact]
    public void The_secret_fields_are_every_one_an_export_writes_and_no_public_label()
    {
        IReadOnlySet<string> fields = ZabbixConfigurationDocument.SecretFields;

        Assert.Superset(new HashSet<string>(StringComparer.Ordinal) { "password", "ipmi_password", "ssl_key_password", "http_password", "client_secret", "authpassphrase", "privpassphrase", "community" }, new HashSet<string>(fields, StringComparer.Ordinal));
        Assert.DoesNotContain("tls_psk_identity", fields);
        Assert.DoesNotContain("token_url", fields);
    }

    [Fact]
    public void Merge_writes_each_section_once_in_order_and_each_element_once_as_the_server_wrote_it()
    {
        ZabbixConfigurationDocument first = ZabbixConfigurationDocument.Parse("""{"zabbix_export": {"version": "7.0", "host_groups": [{"name": "Web"}], "hosts": [{"host": "a"}]}}""");
        ZabbixConfigurationDocument second = ZabbixConfigurationDocument.Parse("""{"zabbix_export": {"version": "7.4", "host_groups": [{"name": "Web"}], "hosts": [{"host": "b"}], "triggers": [{"expression": "x"}]}}""");

        ZabbixConfigurationDocument merged = ZabbixConfigurationDocument.Merge([first, second]);

        Assert.Equal(
            """{"zabbix_export":{"version":"7.0","host_groups":[{"name": "Web"}],"hosts":[{"host": "a"},{"host": "b"}],"triggers":[{"expression": "x"}]}}""",
            merged.ToString());
    }

    [Fact]
    public void Merge_refuses_a_document_that_is_not_an_export()
        => Assert.Throws<InvalidDataException>(() => ZabbixConfigurationDocument.Merge([ZabbixConfigurationDocument.Parse("""{"hosts":[]}""")]));

    [Fact]
    public void RenameHost_renames_the_host_and_its_references_and_nothing_else()
    {
        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse("""
            {"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","name":"Web server","items":[{"name":"web-01","key":"k"}]},{"host":"db-01","name":"db-01"}],
             "graphs":[{"name":"g","graph_items":[{"item":{"host":"web-01","key":"k"}}]}],
             "triggers":[{"name":"web-01 down","expression":"last(/web-01/k)=0","recovery_expression":"last(/web-01/k)=1"}]}}
            """);

        string renamed = document.RenameHost("web-01", "we\"b-02").ToString();

        Assert.Equal(
            """{"zabbix_export":{"version":"7.0","hosts":[{"host":"COPY","name":"COPY","items":[{"name":"web-01","key":"k"}]},{"host":"db-01","name":"db-01"}],"graphs":[{"name":"g","graph_items":[{"item":{"host":"COPY","key":"k"}}]}],"triggers":[{"name":"web-01 down","expression":"last(/COPY/k)=0","recovery_expression":"last(/COPY/k)=1"}]}}""".Replace("COPY", "we\\u0022b-02", StringComparison.Ordinal),
            renamed);
        Assert.Throws<InvalidDataException>(() => document.RenameHost("no-such", "x"));
    }

    [Fact]
    public void RenameHost_renames_the_host_in_a_calculated_formula_and_in_an_event_name_s_expression_macros()
    {
        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse("""
            {"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","name":"web-01","items":[
              {"name":"Sum","type":"CALCULATED","key":"sum","params":"last(/web-01/a)+last(//b)+last(/db-01/k[/web-01/x])"},
              {"name":"Script","type":"SCRIPT","key":"s","params":"return '/web-01/a';"}]}],
             "triggers":[{"name":"t","expression":"last(/web-01/a)=0","event_name":"/web-01/ is at {?last(/web-01/k[\"}\"])+{$X}} and {?last(/db-01/a)} {ITEM.VALUE}"}]}}
            """);

        using JsonDocument renamed = JsonDocument.Parse(document.RenameHost("web-01", "web-02").ToString());

        JsonElement export = renamed.RootElement.GetProperty("zabbix_export");
        JsonElement items = export.GetProperty("hosts")[0].GetProperty("items");
        Assert.Equal("last(/web-02/a)+last(//b)+last(/db-01/k[/web-01/x])", items[0].GetProperty("params").GetString());
        Assert.Equal("return '/web-01/a';", items[1].GetProperty("params").GetString());
        Assert.Equal("/web-01/ is at {?last(/web-02/k[\"}\"])+{$X}} and {?last(/db-01/a)} {ITEM.VALUE}", export.GetProperty("triggers")[0].GetProperty("event_name").GetString());
    }

    [Theory]
    [InlineData("slack_bot_token", "xoxb-1", true)]
    [InlineData("apiKey", "k", true)]
    [InlineData("Authorization", "Bearer abc", true)]
    [InlineData("{$DB.PASSWORD}", "hunter2", true)]
    [InlineData("{$DB.PASSWORD:\"prod\"}", "hunter2", true)]
    [InlineData("token_url", "https://idp.example/token", false)]                             // about a token, not one
    [InlineData("password_length", "12", false)]
    [InlineData("{$PORT:\"password\"}", "8080", false)]                                       // the context doesn't say what the value is
    [InlineData("Authorization", "Bearer {$TOKEN}", false)]                                   // the secret is in the macro
    [InlineData("api_key", "<put your key here>", false)]                                     // a stock media type's prompt
    [InlineData("slack_token", "", false)]
    [InlineData("slack_token", null, false)]
    [InlineData("slack_token", "***REDACTED***", false)]
    public void A_named_value_is_a_plaintext_secret_when_its_name_says_so(string name, string? value, bool plaintext)
        => Assert.Equal(plaintext, ZabbixConfigurationDocument.IsPlaintextSecret(name, value));

    [Fact]
    public void Redact_hides_the_value_of_a_pair_named_for_a_secret_and_no_other_pair_s()
    {
        const string json = """{"media_types":[{"name":"token","parameters":[{"name":"bot_token","value":"hush"},{"value":"kept"},{"name":"channel","value":"ops"},{"name":"api_key","value":"{$KEY}"}]}],"macros":[{"macro":"{$DB.PASSWORD}","value":"hush"}],"name":"password","inner":{"value":"kept"}}""";

        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse(json);

        Assert.Equal(2, document.SecretCount);
        Assert.Equal(json.Replace("hush", "***REDACTED***", StringComparison.Ordinal), document.Redact().ToString());
    }

    [Fact]
    public void A_renamed_template_s_trigger_names_its_items_keys_as_they_are()
    {
        // "/nginx/" is also a path in the item's key: only an item query's host is the template's name, so the copy's
        // trigger must still name vfs.file.exists[/etc/nginx/nginx.conf], the key its item keeps.
        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse("""
            {"zabbix_export":{"version":"7.0","templates":[{"uuid":"aaaa","template":"nginx","name":"nginx","groups":[{"name":"Templates"}],
             "items":[{"uuid":"bbbb","name":"conf present","type":"ZABBIX_PASSIVE","key":"vfs.file.exists[/etc/nginx/nginx.conf]",
              "triggers":[{"uuid":"cccc","expression":"last(/nginx/vfs.file.exists[/etc/nginx/nginx.conf])=0","name":"nginx.conf missing"}]}]}]}}
            """);

        using JsonDocument renamed = JsonDocument.Parse(document.RenameTemplate("nginx", "nginx-copy").ToString());

        JsonElement item = renamed.RootElement.GetProperty("zabbix_export").GetProperty("templates")[0].GetProperty("items")[0];
        Assert.Equal("vfs.file.exists[/etc/nginx/nginx.conf]", item.GetProperty("key").GetString());
        Assert.Equal("last(/nginx-copy/vfs.file.exists[/etc/nginx/nginx.conf])=0", item.GetProperty("triggers")[0].GetProperty("expression").GetString());
    }

    [Theory]
    [InlineData("last(/web/k)=0", "last(/copy/k)=0")]
    [InlineData("last( /web/k,#3)>avg(/web/k2, 5m)", "last( /copy/k,#3)>avg(/copy/k2, 5m)")]                             // after "(" or ",", and white space
    [InlineData("last(/web/k)/last(//k)", "last(/copy/k)/last(//k)")]                                                    // a division is not a query
    [InlineData("find(/web/log[\"/web/x\",/web/,[a,/web/]],,\"like\",\"(/web/\")=1", "find(/copy/log[\"/web/x\",/web/,[a,/web/]],,\"like\",\"(/web/\")=1")] // key parameters, quoted or not, and a string
    [InlineData("find(/web/k[\"a\\\"],(/web/\"],,\"like\",\"\\\"(/web/\")=1", "find(/copy/k[\"a\\\"],(/web/\"],,\"like\",\"\\\"(/web/\")=1")] // an escaped quote inside either
    [InlineData("count(last_foreach(/web/k?[group=\"x],(/web/\"]))>0", "count(last_foreach(/copy/k?[group=\"x],(/web/\"]))>0")] // a query's filter
    [InlineData("last(/web-01/k)=0", "last(/web-01/k)=0")]                                                               // another host
    public void An_expression_s_item_queries_are_renamed_and_the_same_text_elsewhere_is_not(string expression, string renamed)
        => Assert.Equal(renamed, ZabbixExportRename.RenameInExpression(expression, "web", "copy"));

    [Fact]
    public void RenameTemplate_gives_every_part_but_the_groups_a_new_uuid()
    {
        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse("""
            {"zabbix_export":{"template_groups":[{"uuid":"g0","name":"Templates"}],
             "templates":[{"uuid":"t0","template":"tpl-app","name":"Application","items":[{"uuid":"i0","key":"k"}]}]}}
            """);

        using JsonDocument renamed = JsonDocument.Parse(document.RenameTemplate("tpl-app", "tpl-copy").ToString());

        JsonElement export = renamed.RootElement.GetProperty("zabbix_export");
        JsonElement template = export.GetProperty("templates")[0];
        Assert.Equal("tpl-copy", template.GetProperty("template").GetString());
        Assert.Equal("tpl-copy", template.GetProperty("name").GetString());
        Assert.NotEqual("t0", template.GetProperty("uuid").GetString());
        Assert.NotEqual("i0", template.GetProperty("items")[0].GetProperty("uuid").GetString());
        Assert.Equal("g0", export.GetProperty("template_groups")[0].GetProperty("uuid").GetString());
    }

    [Fact]
    public async Task ExportDocumentAsync_exports_in_one_call_what_one_batch_holds_and_keeps_the_servers_text()
    {
        const string written = "{\n  \"zabbix_export\": {\"version\": \"7.0\"}\n}";
        using Api api = Build(script => script.On("configuration.export", JsonSerializer.Serialize(written)));

        ZabbixConfigurationDocument document = await api.Zabbix.Configuration.ExportDocumentAsync(
            new ZabbixConfigurationExportOptionRequest { Hosts = [.. Enumerable.Range(1, 20).Select(id => (ulong)id)], Maps = [5] }, Cancel);

        Assert.Equal(written, document.ToString());
        Assert.Single(api.Script.ParamsOf("configuration.export"));
    }

    [Fact]
    public async Task ExportDocumentAsync_exports_twenty_at_a_time_with_the_other_options_in_the_first_call_and_merges_the_answers()
    {
        using Api api = Build(script => script.On("configuration.export", parameters => JsonSerializer.Serialize(
            "{\"zabbix_export\":{\"version\":\"7.0\",\"hosts\":["
            + string.Join(',', (parameters.GetProperty("options").TryGetProperty("hosts", out JsonElement hosts) ? hosts.EnumerateArray().Select(id => "{\"host\":\"h" + id.GetString() + "\"}") : []))
            + "]}}")));

        ZabbixConfigurationDocument document = await api.Zabbix.Configuration.ExportDocumentAsync(
            new ZabbixConfigurationExportOptionRequest { Templates = [100], Hosts = [.. Enumerable.Range(1, 25).Select(id => (ulong)id)], Maps = [5] }, Cancel);

        JsonElement[] calls = [.. api.Script.ParamsOf("configuration.export")];
        Assert.Equal(2, calls.Length);
        Assert.All(calls, call => Assert.Equal("json", call.GetProperty("format").GetString()));
        Assert.Equal(["100"], calls[0].GetProperty("options").GetProperty("templates").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal(19, calls[0].GetProperty("options").GetProperty("hosts").GetArrayLength());
        Assert.True(calls[0].GetProperty("options").TryGetProperty("maps", out _));
        Assert.False(calls[1].GetProperty("options").TryGetProperty("maps", out _));
        Assert.False(calls[1].GetProperty("options").TryGetProperty("templates", out _));
        Assert.Equal(6, calls[1].GetProperty("options").GetProperty("hosts").GetArrayLength());
        using JsonDocument merged = JsonDocument.Parse(document.ToString());
        Assert.Equal(25, merged.RootElement.GetProperty("zabbix_export").GetProperty("hosts").GetArrayLength());
    }

    [Fact]
    public async Task ExportDocumentAsync_takes_the_batch_size_it_is_given_and_refuses_none()
    {
        using Api api = Build(script => script.On("configuration.export", JsonSerializer.Serialize("""{"zabbix_export":{"hosts":[]}}""")));
        var options = new ZabbixConfigurationExportOptionRequest { Hosts = [1, 2, 3, 4, 5] };

        await api.Zabbix.Configuration.ExportDocumentAsync(options, 2, Cancel);

        Assert.Equal([2, 2, 1], api.Script.ParamsOf("configuration.export").Select(call => call.GetProperty("options").GetProperty("hosts").GetArrayLength()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => api.Zabbix.Configuration.ExportDocumentAsync(options, 0, Cancel));
    }

    [Fact]
    public async Task ImportDocumentAsync_imports_json_creating_and_updating_on_every_version_and_deleting_nothing()
    {
        using Api api = Build(script => script.On("configuration.import", "true"));
        ZabbixConfigurationDocument document = ZabbixConfigurationDocument.Parse("""{"zabbix_export":{"version":"7.0"}}""");

        await api.Zabbix.Configuration.ImportDocumentAsync(document, Cancel);
        await api.Zabbix.Configuration.ImportDocumentAsync(document, new ZabbixConfigurationImportRuleRequest { Hosts = new() { CreateMissing = true } }, Cancel);

        JsonElement[] calls = [.. api.Script.ParamsOf("configuration.import")];
        Assert.All(calls, call => Assert.Equal("json", call.GetProperty("format").GetString()));
        Assert.All(calls, call => Assert.Equal(document.ToString(), call.GetProperty("source").GetString()));
        JsonElement rules = calls[0].GetProperty("rules");
        Assert.Equal(
            ["discoveryRules", "graphs", "host_groups", "template_groups", "hosts", "httptests", "images", "items", "maps", "mediaTypes", "templateLinkage", "templates", "templateDashboards", "triggers", "valueMaps"],
            rules.EnumerateObject().Select(rule => rule.Name));
        Assert.DoesNotContain("deleteMissing", rules.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("""{"hosts":{"createMissing":true}}""", calls[1].GetProperty("rules").GetRawText());
    }

    [Fact]
    public async Task ImportDocumentAsync_refuses_a_redacted_document_before_anything_is_sent()
    {
        // Imported under rules that update what exists, a redacted export would set each host's IPMI password, each SNMP
        // community, to "***REDACTED***": the document is refused unless the caller says it wants the placeholders.
        using Api api = Build(script => script.On("configuration.import", "true"));
        ZabbixConfigurationDocument export = ZabbixConfigurationDocument.Parse("""{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","ipmi_password":"hunter2","interfaces":[{"details":{"community":"public"}}]}]}}""");
        ZabbixConfigurationDocument redacted = export.Redact();
        ZabbixConfigurationDocument read = ZabbixConfigurationDocument.Parse(redacted.ToString());           // a redacted file, read back
        var rules = new ZabbixConfigurationImportRuleRequest { Hosts = new() { CreateMissing = true, UpdateExisting = true } };

        ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(() => api.Zabbix.Configuration.ImportDocumentAsync(redacted, Cancel));
        await Assert.ThrowsAsync<ArgumentException>(() => api.Zabbix.Configuration.ImportDocumentAsync(read, rules, Cancel));
        Assert.Empty(api.Script.ParamsOf("configuration.import"));

        await api.Zabbix.Configuration.ImportDocumentAsync(read, rules, allowRedacted: true, Cancel);
        await api.Zabbix.Configuration.ImportDocumentAsync(export, Cancel);

        Assert.Equal("document", refused.ParamName);
        Assert.Contains("allowRedacted", refused.Message, StringComparison.Ordinal);
        Assert.Equal([redacted.ToString(), export.ToString()], api.Script.ParamsOf("configuration.import").Select(call => call.GetProperty("source").GetString()));
    }

    /// <summary>
    /// The rules an import follows when none are named are public (<see cref="ZabbixConfigurationImportRuleRequest.CreateAndUpdate"/>),
    /// so allowing a redacted document doesn't ask the caller to write them out: the overload without rules sends the same.
    /// </summary>
    [Fact]
    public async Task ImportDocumentAsync_allows_a_redacted_document_under_the_default_rules_without_naming_them()
    {
        using Api api = Build(script => script.On("configuration.import", "true"));
        ZabbixConfigurationDocument redacted = ZabbixConfigurationDocument.Parse("""{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","ipmi_password":"hunter2"}]}}""").Redact();

        await api.Zabbix.Configuration.ImportDocumentAsync(redacted, allowRedacted: true, Cancel);
        await api.Zabbix.Configuration.ImportDocumentAsync(redacted, ZabbixConfigurationImportRuleRequest.CreateAndUpdate, allowRedacted: true, Cancel);
        await Assert.ThrowsAsync<ArgumentException>(() => api.Zabbix.Configuration.ImportDocumentAsync(redacted, allowRedacted: false, Cancel));

        JsonElement[] sent = [.. api.Script.ParamsOf("configuration.import")];
        Assert.Equal(2, sent.Length);
        Assert.Equal(sent[1].GetProperty("rules").GetRawText(), sent[0].GetProperty("rules").GetRawText());
        Assert.True(sent[0].GetProperty("rules").GetProperty("hosts").GetProperty("createMissing").GetBoolean());
        Assert.False(sent[0].GetProperty("rules").GetProperty("hosts").TryGetProperty("deleteMissing", out _));
        Assert.True(ZabbixConfigurationImportRuleRequest.CreateAndUpdate.Dashboards is null);
    }

    [Fact]
    public async Task CopyAsync_reads_the_host_exports_it_imports_it_renamed_and_reads_the_copy_back()
    {
        using Api api = Build(script => script
            .On("host.get", parameters => parameters.TryGetProperty("hostids", out _)
                ? """[{"hostid":"10084","host":"web-01","name":"Web server"}]"""
                : """[{"hostid":"10090","host":"web-02","name":"web-02"}]""")
            .On("configuration.export", JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-01","name":"Web server"}],"triggers":[{"expression":"last(/web-01/k)=0"}]}}"""))
            .On("configuration.import", "true"));

        ZabbixHost copy = await api.Zabbix.Hosts.ById(10084).CopyAsync("web-02", Cancel);

        Assert.Equal(10090UL, copy.HostId);
        Assert.Equal(
            [
                """host.get {"hostids":["10084"],"limit":2}""",
                """configuration.export {"format":"json","options":{"hosts":["10084"]}}""",
                "configuration.import {\"format\":\"json\",\"source\":" + JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","hosts":[{"host":"web-02","name":"web-02"}],"triggers":[{"expression":"last(/web-02/k)=0"}]}}""")
                    + ""","rules":{"discoveryRules":{"createMissing":true,"updateExisting":false},"graphs":{"createMissing":true,"updateExisting":false},"hosts":{"createMissing":true,"updateExisting":false},"httptests":{"createMissing":true,"updateExisting":false},"items":{"createMissing":true,"updateExisting":false},"templateLinkage":{"createMissing":true},"triggers":{"createMissing":true,"updateExisting":false},"valueMaps":{"createMissing":true,"updateExisting":false}}}""",
                """host.get {"filter":{"host":"web-02"},"limit":2}""",
            ],
            Sent(api.Script));
    }

    [Fact]
    public async Task CopyAsync_of_a_host_that_does_not_exist_exports_nothing()
    {
        using Api api = Build(script => script.On("host.get", "[]"));

        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => api.Zabbix.Hosts.ByName("no-such").CopyAsync("web-02", Cancel));

        Assert.Empty(api.Script.ParamsOf("configuration.export"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => api.Zabbix.Hosts.ByName("web-01").CopyAsync("web-02", null!, Cancel));
    }

    [Fact]
    public async Task A_template_copy_reads_the_template_exports_it_imports_it_renamed_under_the_rules_and_reads_the_copy_back()
    {
        using Api api = Build(script => script
            .On("template.get", parameters => parameters.TryGetProperty("templateids", out _)
                ? """[{"templateid":"1","host":"tpl-app","name":"Application"}]"""
                : """[{"templateid":"2","host":"tpl-copy","name":"tpl-copy"}]""")
            .On("configuration.export", JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","templates":[{"template":"tpl-app","name":"Application"}]}}"""))
            .On("configuration.import", "true"));

        ZabbixTemplate copy = await api.Zabbix.Templates.CopyAsync(1, "tpl-copy", ZabbixTemplateClient.OverwriteCopyRules, Cancel);

        Assert.Equal(2UL, copy.TemplateId);
        Assert.Equal(
            [
                """template.get {"templateids":["1"]}""",
                """configuration.export {"format":"json","options":{"templates":["1"]}}""",
                "configuration.import {\"format\":\"json\",\"source\":" + JsonSerializer.Serialize("""{"zabbix_export":{"version":"7.0","templates":[{"template":"tpl-copy","name":"tpl-copy"}]}}""")
                    + ""","rules":{"discoveryRules":{"createMissing":true,"updateExisting":true},"graphs":{"createMissing":true,"updateExisting":true},"httptests":{"createMissing":true,"updateExisting":true},"items":{"createMissing":true,"updateExisting":true},"templateLinkage":{"createMissing":true},"templates":{"createMissing":true,"updateExisting":true},"templateDashboards":{"createMissing":true,"updateExisting":true},"triggers":{"createMissing":true,"updateExisting":true},"valueMaps":{"createMissing":true,"updateExisting":true}}}""",
                """template.get {"filter":{"host":"tpl-copy"},"limit":2}""",
            ],
            Sent(api.Script));
    }

    [Fact]
    public async Task A_template_copy_of_a_template_that_does_not_exist_exports_nothing()
    {
        using Api api = Build(script => script.On("template.get", "[]"));

        await Assert.ThrowsAsync<ZabbixNotFoundException>(() => api.Zabbix.Templates.CopyAsync(1, "tpl-copy", Cancel));

        Assert.Empty(api.Script.ParamsOf("configuration.export"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => api.Zabbix.Templates.CopyAsync(1, "tpl-copy", null!, Cancel));
        await Assert.ThrowsAsync<ArgumentException>(() => api.Zabbix.Templates.CopyAsync(1, " ", Cancel));
    }

    [Fact]
    public void The_copy_rule_sets_create_what_is_missing_and_only_the_overwrite_set_updates_what_exists()
    {
        Assert.Equal((true, false), (ZabbixHostResource.CopyRules.Hosts!.CreateMissing, ZabbixHostResource.CopyRules.Hosts.UpdateExisting));
        Assert.Equal((true, true), (ZabbixHostResource.OverwriteCopyRules.Items!.CreateMissing, ZabbixHostResource.OverwriteCopyRules.Items.UpdateExisting));
        Assert.Equal((true, false), (ZabbixTemplateClient.CopyRules.Templates!.CreateMissing, ZabbixTemplateClient.CopyRules.Templates.UpdateExisting));
        Assert.Equal((true, true), (ZabbixTemplateClient.OverwriteCopyRules.TemplateDashboards!.CreateMissing, ZabbixTemplateClient.OverwriteCopyRules.TemplateDashboards.UpdateExisting));
    }

    [Fact]
    public async Task GetTrapperNodesAsync_reads_the_active_nodes_with_an_address_and_their_port_else_the_default()
    {
        using Api api = Build(script => script.On("hanode.get", """[{"address":"","status":"3"},{"address":"zabbix-a","port":"10061","status":"3"},{"address":"zabbix-b","status":"3"}]"""));

        IReadOnlyList<DnsEndPoint> nodes = await api.Zabbix.GetTrapperNodesAsync(Cancel);

        Assert.Equal([new DnsEndPoint("zabbix-a", 10061), new DnsEndPoint("zabbix-b", 10051)], nodes);
        Assert.Equal(["""hanode.get {"filter":{"status":3},"output":["address","port","status"]}"""], Sent(api.Script));
    }

    [Fact]
    public async Task GetTrapperNodesAsync_names_none_when_the_api_names_no_active_node()
    {
        using Api api = Build(script => script.On("hanode.get", "[]"));

        Assert.Empty(await api.Zabbix.GetTrapperNodesAsync(Cancel));
    }
}
