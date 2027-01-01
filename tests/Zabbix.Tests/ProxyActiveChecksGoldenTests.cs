// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.Tests;

/// <summary>
/// A proxy tells an agent what the server would have told it. <c>Golden/proxy-config-*.json</c> hold, for one host with
/// every kind of macro and regular expression in its keys, the configuration a server sent a proxy and the same server's own
/// answer to that host's agent, captured from 7.0.33, 7.4.17 and 8.0.0.
/// </summary>
public sealed class ProxyActiveChecksGoldenTests
{
    private const string Key = "1f87b595725ac58dd977beef14b97461";

    private static JsonDocument Golden(string file) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Golden", file)));

    private static ZabbixProxyConfiguration Merge(ZabbixProxyConfiguration held, string reply)
    {
        using JsonDocument document = JsonDocument.Parse(reply);
        return held.Merge(document.RootElement);
    }

    private static async Task<JsonElement> AskAsync(ZabbixProxyConfiguration config, string host, ZabbixConnectionSecurity? security = null, Action<int>? offered = null)
    {
        await using var autoregistration = new ZabbixMemoryStore<ZabbixProxyAutoregistrationItem>();
        var request = new ZabbixRequest(Encoding.UTF8.GetBytes($$"""{"request":"active checks","host":"{{host}}"}"""), new IPEndPoint(IPAddress.Loopback, 40000), security ?? ZabbixConnectionSecurity.Unencrypted);
        using JsonDocument answer = JsonDocument.Parse(await ZabbixProxyPaging.ActiveChecksAsync(request, config, new ZabbixProxyAgents(() => "proxy-01", TimeProvider.System), autoregistration, CancellationToken.None));
        offered?.Invoke(autoregistration.Count);
        return answer.RootElement.Clone();
    }

    private static string[] Rows(JsonElement answer, string array, params string[] members)
        => [.. answer.GetProperty(array).EnumerateArray().Select(row => string.Join(" | ", members.Select(member => row.GetProperty(member).ToString()))).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("7.0.33")]
    [InlineData("7.4.17")]
    [InlineData("8.0.0")]
    public async Task A_proxy_answers_an_agent_what_the_server_that_sent_its_configuration_answers(string version)
    {
        using JsonDocument golden = Golden($"proxy-config-{version}.json");
        JsonElement server = golden.RootElement.GetProperty("answer");

        JsonElement proxy = await AskAsync(ZabbixProxyConfiguration.Empty.Merge(golden.RootElement.GetProperty("config")), "gold");

        string[] item = ["itemid", "key", "delay", "timeout", "lastlogsize", "mtime"];
        Assert.True(server.GetProperty("data").GetArrayLength() > 60);
        Assert.Equal(Rows(server, "data", item), Rows(proxy, "data", item));
        string[] expression = ["name", "expression", "expression_type", "exp_delimiter", "case_sensitive"];
        Assert.Equal(Rows(server, "regexp", expression), Rows(proxy, "regexp", expression));
    }

    [Fact]
    public void A_macro_function_gives_what_the_servers_give()
    {
        // 14 values by 37 calls, on which 7.0.33, 7.4.17 and 8.0.0 agreed.
        using JsonDocument golden = Golden("macro-functions.json");
        string[] functions = [.. golden.RootElement.GetProperty("functions").EnumerateArray().Select(function => function.GetString()!)];
        var macros = golden.RootElement.GetProperty("macros").EnumerateObject().ToList();
        string rows = string.Join(',', macros.Select((macro, i) => $"[{i + 1},10,{JsonSerializer.Serialize("{$" + macro.Name + "}")},{JsonSerializer.Serialize(macro.Value.GetString())},0]"));
        ZabbixProxyConfiguration config = Merge(ZabbixProxyConfiguration.Empty, """
            {"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},
             "hostmacro":{"fields":["hostmacroid","hostid","macro","value","type"],"data":[@rows]}}}
            """.Replace("@rows", rows, StringComparison.Ordinal));
        var wrong = new List<string>();
        int cases = 0;
        foreach (JsonProperty macro in macros)
        {
            JsonElement results = golden.RootElement.GetProperty("results").GetProperty(macro.Name);
            for (int i = 0; i < functions.Length; i++, cases++)
            {
                string expression = $"{{{{${macro.Name}}}.{functions[i]}}}";
                var item = new ZabbixProxyConfigurationItem(1UL, 10UL, $"k[\"{expression.Replace("\"", "\\\"", StringComparison.Ordinal)}\"]", ZabbixItemType.ZabbixActive, ZabbixItemStatus.Active, [], allowTraps: false);
                string resolved = config.ResolveKey(item).ToString();
                if (resolved != $"k[{results[i].GetString()}]") wrong.Add($"{expression}: {resolved}, the servers k[{results[i].GetString()}]");
            }
        }

        Assert.Equal(macros.Count * functions.Length, cases);
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void A_vault_macro_is_the_secret_the_server_sent_and_its_path_is_never_taken_for_the_value()
    {
        const string tables = """
            "hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},
            "globalmacro":{"fields":["globalmacroid","macro","value","type"],"data":[[1,"{$GLOBAL}","secret/zabbix:token",2]]},
            "hostmacro":{"fields":["hostmacroid","hostid","macro","value","type"],"data":[[1,10,"{$PASSWORD}","secret/zabbix:password",2],[2,10,"{$PLAIN}","secret/zabbix:password",0]]}
            """;
        const string text = "{$PASSWORD} {$GLOBAL} {$PLAIN}";

        ZabbixProxyConfiguration without = Merge(ZabbixProxyConfiguration.Empty, $$"""{"full_sync":1,"macro.secrets":{},"config_revision":1,"data":{ {{tables}} } }""");
        ZabbixProxyConfiguration with = Merge(without, """{"config_revision":2,"macro.secrets":{"secret/zabbix":{"password":"p1","token":"t1"}},"data":{}}""");
        ZabbixProxyConfiguration rotated = Merge(with, """{"config_revision":3,"macro.secrets":{"secret/zabbix":{"password":"p2"}}}""");

        Assert.Equal("*UNKNOWN* *UNKNOWN* secret/zabbix:password", without.ResolveMacros(text, without.HostsByName["web-01"]));
        Assert.Equal("p1 t1 secret/zabbix:password", with.ResolveMacros(text, with.HostsByName["web-01"]));
        Assert.Equal("p2 *UNKNOWN* secret/zabbix:password", rotated.ResolveMacros(text, rotated.HostsByName["web-01"]));
        Assert.Equal("secret/zabbix:password", rotated.HostMacros[10UL]["{$PASSWORD}"]);     // what is shown is the path
    }

    [Fact]
    public async Task A_log_item_goes_on_from_where_the_server_says_its_log_was_read_to()
    {
        ZabbixProxyConfiguration config = Merge(ZabbixProxyConfiguration.Empty, """
            {"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[10,"web-01",0]]},
             "items":{"fields":["itemid","type","hostid","key_","status","trapper_hosts","allow_traps","delay"],"data":[[101,7,10,"log[/x]",0,"",0,"30s"]]},
             "item_rtdata":{"fields":["itemid","lastlogsize","mtime"],"data":[[101,4096,1700000000]]}}}
            """);

        JsonElement answer = await AskAsync(config, "web-01");

        Assert.Equal(["4096 | 1700000000"], Rows(answer, "data", "lastlogsize", "mtime"));
    }

    [Fact]
    public void The_regular_expressions_are_replaced_whole_and_kept_when_not_sent()
    {
        const string sent = """
            "regexps":{"fields":["regexpid","name"],"data":[[1,"Errors"],[2,"Quiet"]]},
            "expressions":{"fields":["expressionid","regexpid","expression","expression_type","exp_delimiter","case_sensitive"],
             "data":[[1,1,"error,fail",1,",",0],[2,1,"^DEBUG",4,"",1],[3,2,"noise",2,"",1]]}
            """;
        ZabbixProxyConfiguration held = Merge(ZabbixProxyConfiguration.Empty, $$"""{"full_sync":1,"config_revision":1,"data":{ {{sent}} } }""");
        ZabbixProxyConfiguration kept = Merge(held, """{"config_revision":2,"data":{"drules":{"fields":["druleid"],"data":[]}}}""");
        ZabbixProxyConfiguration replaced = Merge(kept, """{"config_revision":3,"data":{"regexps":{"fields":["regexpid","name"],"data":[]},"expressions":{"fields":["expressionid"],"data":[]}}}""");
        ZabbixGlobalRegularExpression errors = kept.GlobalRegularExpressions["Errors"];
        ZabbixGlobalRegularExpression quiet = kept.GlobalRegularExpressions["Quiet"];

        Assert.Equal(["Errors", "Quiet"], kept.GlobalRegularExpressions.Keys.Order());
        Assert.Equal((true, true, false, false), (errors.IsMatch("an Error"), errors.IsMatch("debug: FAIL"), errors.IsMatch("DEBUG error"), errors.IsMatch("fine")));
        Assert.Equal((true, false, true), (quiet.IsMatch("signal"), quiet.IsMatch("noise"), quiet.IsMatch("NOISE")));
        Assert.Empty(replaced.GlobalRegularExpressions);
    }

    // autoreg_tls_accept as 7.0 sends it (a column) and as 7.4 and 8.0 do (a row).
    [Theory]
    [InlineData("""{"config":{"fields":["configid","autoreg_tls_accept"],"data":[[1,2]]}""")]
    [InlineData("""{"settings":{"fields":["name","type","value_str","value_int"],"data":[["autoreg_tls_accept",2,"",2]]}""")]
    public async Task A_host_registers_only_over_a_connection_autoregistration_accepts(string accept)
    {
        ZabbixProxyConfiguration config = Merge(ZabbixProxyConfiguration.Empty, $$"""
            {"full_sync":1,"config_revision":1,"data":{{accept}},
             "hosts":{"fields":["hostid","host","status","tls_accept","tls_psk_identity","tls_psk"],"data":[[10,"web-01",0,2,"web-01-key","{{Key}}"]]},
             "config_autoreg_tls":{"fields":["autoreg_tlsid","tls_psk_identity","tls_psk"],"data":[[1,"registration","{{Key}}"]]} } }
            """);
        var offered = new List<int>();

        JsonElement clear = await AskAsync(config, "new-01", ZabbixConnectionSecurity.Unencrypted, offered.Add);
        JsonElement another = await AskAsync(config, "new-01", ZabbixConnectionSecurity.FromPsk("web-01-key"), offered.Add);
        await AskAsync(config, "new-01", ZabbixConnectionSecurity.FromPsk("registration"), offered.Add);

        Assert.Equal([0, 0, 1], offered);
        Assert.Contains("connection of type \"unencrypted\" is not allowed for autoregistration", clear.GetProperty("info").GetString(), StringComparison.Ordinal);
        Assert.Contains("not the one configured for autoregistration", another.GetProperty("info").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_host_s_key_is_never_shown()
    {
        ZabbixProxyConfiguration config = Merge(ZabbixProxyConfiguration.Empty, $$"""
            {"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status","tls_accept","tls_psk_identity","tls_psk"],"data":[[10,"web-01",0,2,"web-01-key","{{Key}}"]]} } }
            """);

        Assert.Equal(Key, config.FindPsk("web-01-key"));
        Assert.Null(config.FindPsk("WEB-01-KEY"));
        Assert.DoesNotContain(Key, config.HostsByName["web-01"].ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Key, JsonSerializer.Serialize(config.HostsByName["web-01"]), StringComparison.Ordinal);
    }
}
