// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Tests;

/// <summary>
/// The item key access rules (docs/adr/0009-bundled-items.md §3): Zabbix's <c>AllowKey</c> and <c>DenyKey</c>, matched
/// as <c>zbx_check_request_access_rules</c> matches them, and held against Zabbix's own golden cases
/// (<c>tests/libs/zbxsysinfo/zbx_check_key_access_rules.yaml</c>): a final <c>*</c> parameter matches the parameters that
/// remain, none included.
/// </summary>
public sealed class KeyRulesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, bool> PatternTable => new()
    {
        { "*", "vfs.file.contents[/etc/passwd]", true },
        { "*", "agent.ping", true },
        { "vfs.file.*", "vfs.file.size", true },
        { "vfs.file.*", "vfs.file.contents[]", false },
        { "vfs.*.contents", "vfs.mount.point.file.contents", true },
        { "vfs.*.contents", "vfs.contents", false },
        { "vfs.*.contents", "vfs.file.contents[]", false },
        { "vfs.file.*[*]", "vfs.file.size.bytes[]", true },
        { "vfs.file.*[*]", "vfs.file.size[/var/log/zabbix_agent.log,bytes]", true },
        { "vfs.file.*[*]", "vfs.file.get.custom", false },
        { "vfs.file.contents", "vfs.file.contents", true },
        { "vfs.file.contents", "vfs.file.contents[/etc/passwd]", false },
        { "vfs.file.contents[]", "vfs.file.contents[]", true },
        { "vfs.file.contents[]", "vfs.file.contents", false },
        { "vfs.file.contents[*]", "vfs.file.contents[]", true },
        { "vfs.file.contents[*]", "vfs.file.contents[/path/to/file]", true },
        { "vfs.file.contents[*]", "vfs.file.contents", false },
        { "vfs.file.contents[/etc/passwd,*]", "vfs.file.contents[/etc/passwd,]", true },
        { "vfs.file.contents[/etc/passwd,*]", "vfs.file.contents[/etc/passwd,utf8]", true },
        { "vfs.file.contents[/etc/passwd,*]", "vfs.file.contents[/etc/passwd]", true },
        { "vfs.file.contents[/etc/passwd,*]", "vfs.file.contents[/var/log/zabbix_server.log]", false },
        { "test[a,*]", "test[a]", true },
        { "test[a,*]", "test[a,anything]", true },
        { "test[a,*]", "test[]", false },
        { "vfs.file.contents[/etc/passwd,*]", "vfs.file.contents[]", false },
        { "vfs.file.contents[*passwd*]", "vfs.file.contents[/etc/passwd]", true },
        { "vfs.file.contents[*passwd*]", "vfs.file.contents[/etc/passwd,]", false },
        { "vfs.file.contents[*passwd*]", "vfs.file.contents[/etc/passwd,utf8]", false },
        { "vfs.file.contents[*passwd*,*]", "vfs.file.contents[/etc/passwd,]", true },
        { "vfs.file.contents[*passwd*,*]", "vfs.file.contents[/etc/passwd]", true },
        { "vfs.file.contents[*passwd*,*]", "vfs.file.contents[/tmp/test]", false },
        { "vfs.file.contents[/etc/passwd,utf8]", "vfs.file.contents[/etc/passwd,utf8]", true },
        { "vfs.file.contents[/etc/passwd,utf8]", "vfs.file.contents[/etc/passwd,]", false },
        { "vfs.file.contents[/etc/passwd,utf8]", "vfs.file.contents[/etc/passwd,utf16]", false },
    };

    [Theory]
    [MemberData(nameof(PatternTable))]
    public void A_deny_rule_matches_the_keys_Zabbix_s_pattern_table_says_it_matches(string pattern, string key, bool matches)
    {
        ZabbixKeyRules rules = ZabbixKeyRules.Parse(["DenyKey=" + pattern]);

        Assert.Equal(!matches, rules.Allows(Key(key)));
    }

    [Fact]
    public void The_first_rule_that_matches_decides()
    {
        ZabbixKeyRules rules = ZabbixKeyRules.Parse(["DenyKey=vfs.file.contents[/etc/shadow]", "AllowKey=vfs.file.*[*]", "AllowKey=agent.*", "DenyKey=*"]);

        Assert.True(rules.Allows(Key("vfs.file.contents[/etc/passwd]")));
        Assert.False(rules.Allows(Key("vfs.file.contents[/etc/shadow]")));
        Assert.True(rules.Allows(Key("agent.ping")));
        Assert.False(rules.Allows(Key("proc.num")));
    }

    [Fact]
    public void System_run_is_denied_unless_a_rule_allows_it()
    {
        Assert.False(ZabbixKeyRules.Default.Allows(Key("system.run[ls]")));
        Assert.True(ZabbixKeyRules.Default.Allows(Key("system.uname")));
        Assert.Equal(["DenyKey=system.run[*]"], ZabbixKeyRules.Default.Rules);

        ZabbixKeyRules allowed = ZabbixKeyRules.Parse(["AllowKey=system.run[uptime]"]);

        Assert.True(allowed.Allows(Key("system.run[uptime]")));
        Assert.False(allowed.Allows(Key("system.run[rm -rf /]")));
    }

    [Fact]
    public void Rules_that_change_nothing_are_dropped_as_Zabbix_drops_them()
    {
        // A trailing AllowKey is the default; a rule after DenyKey=* can never match; a repeated pattern is ignored.
        ZabbixKeyRules rules = ZabbixKeyRules.Parse(["DenyKey=vfs.file.contents[*]", "DenyKey=vfs.file.contents[*]", "AllowKey=agent.*"]);

        Assert.Equal(["DenyKey=vfs.file.contents[*]", "DenyKey=system.run[*]"], rules.Rules);
        Assert.Equal(["DenyKey=*"], ZabbixKeyRules.Parse(["DenyKey=*", "AllowKey=agent.ping"]).Rules);
    }

    [Theory]
    [InlineData("AllowKey=agent.*")]
    [InlineData("AllowKey=*")]
    public void Rules_that_allow_every_key_are_refused_as_Zabbix_s_agent_refuses_to_start(string rule)
    {
        FormatException refused = Assert.Throws<FormatException>(() => ZabbixKeyRules.Parse([rule]));

        Assert.Contains("match all keys", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Deny=agent.ping")]
    [InlineData("DenyKey=")]
    [InlineData("DenyKey=vfs.file.contents[*")]
    [InlineData("DenyKey=vfs.file.contents*utf8]")]
    public void A_line_that_is_not_one_rule_is_refused(string rule)
    {
        Assert.Throws<FormatException>(() => ZabbixKeyRules.Parse([rule]));
    }

    [Fact]
    public async Task A_denied_key_is_answered_as_one_nobody_answers()
    {
        ZabbixItemDictionary handlers = ZabbixItemDictionary.BuiltIn("edge-01");
        handlers.KeyRules = ZabbixKeyRules.Parse(["DenyKey=agent.version"]);

        ZabbixAgentAnswer denied = await handlers.AnswerAsync(Key("agent.version"), TimeSpan.FromSeconds(3), Ct);
        ZabbixAgentAnswer allowed = await handlers.AnswerAsync(Key("agent.ping"), TimeSpan.FromSeconds(3), Ct);

        Assert.Equal("This agent does not answer the key.", denied.Error);
        Assert.Equal("1", allowed.Value);
    }

    [Fact]
    public void An_agent_s_options_refuse_rules_that_do_not_parse()
    {
        var options = new ZabbixActiveAgentOptions();
        options.KeyRules.Add("Deny=agent.ping");

        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        bool valid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(options, new(options), results, validateAllProperties: true);

        Assert.False(valid);
        Assert.Contains(results, result => result.MemberNames.Contains(nameof(ZabbixActiveAgentOptions.KeyRules)));
    }

    [Fact]
    public void The_verbs_write_Zabbix_s_lines_in_the_order_of_the_calls_on_an_active_and_a_passive_agent()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveAgent("web-01").AddServerActive("zbx-server-01").AllowKey("agent.*").DenyKey("*");
        services.AddZabbixPassiveAgent("db-01").AllowPeer(IPAddress.Loopback).AllowKey("agent.*").DenyKey("*");
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Equal(["AllowKey=agent.*", "DenyKey=*"], provider.GetRequiredService<IOptionsMonitor<ZabbixActiveAgentOptions>>().Get("web-01").KeyRules);
        Assert.Equal(["AllowKey=agent.*", "DenyKey=*"], provider.GetRequiredService<IOptionsMonitor<ZabbixPassiveAgentOptions>>().Get("db-01").KeyRules);
    }

    [Fact]
    public void A_typed_key_is_the_pattern_its_text_spells_and_a_line_of_text_keeps_its_place_among_the_verbs()
    {
        var services = new ServiceCollection();
        services.AddZabbixActiveAgent("edge-01")
            .AddServerActive("zbx-server-01")
            .Configure(o => o.KeyRules.Add("DenyKey=vfs.dir.*[*]"))                                // the text form, in call order
            .DenyKey(ZabbixItemKeys.File.Contents("/etc/shadow").Key)
            .DenyKey(ZabbixItemKey.Parse("vfs.file.contents[*]"))
            .AllowKey(ZabbixItemKey.Parse("system.run[uptime]"));
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Equal(
            ["DenyKey=vfs.dir.*[*]", "DenyKey=vfs.file.contents[/etc/shadow]", "DenyKey=vfs.file.contents[*]", "AllowKey=system.run[uptime]"],
            provider.GetRequiredService<IOptionsMonitor<ZabbixActiveAgentOptions>>().Get("edge-01").KeyRules);
    }

    [Fact]
    public async Task A_standalone_builder_keeps_its_type_through_the_verbs_and_its_agent_denies_what_they_deny()
    {
        await using ZabbixPassiveAgent agent = ZabbixPassiveAgent.CreateBuilder("edge-01")
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .DenyKey("agent.version")
            .Build();
        ZabbixKeyRules rules = ZabbixKeyRules.Parse(agent.Options.KeyRules);
        ZabbixItemDictionary handlers = ZabbixItemDictionary.BuiltIn("edge-01");
        handlers.KeyRules = rules;

        ZabbixAgentAnswer denied = await handlers.AnswerAsync(Key("agent.version"), TimeSpan.FromSeconds(3), Ct);

        Assert.Equal(["DenyKey=agent.version"], agent.Options.KeyRules);
        Assert.Equal("This agent does not answer the key.", denied.Error);
    }

    [Fact]
    public void A_pattern_that_is_not_one_item_key_is_refused_at_the_verb_with_the_rule_s_reason()
    {
        IZabbixActiveAgentBuilder active = new ServiceCollection().AddZabbixActiveAgent("edge-01");
        IZabbixPassiveAgentBuilder passive = new ServiceCollection().AddZabbixPassiveAgent("edge-01");

        ArgumentException text = Assert.Throws<ArgumentException>(() => active.DenyKey("a["));
        ArgumentException empty = Assert.Throws<ArgumentException>(() => passive.AllowKey(default(ZabbixItemKey)));
        ArgumentException prefixed = Assert.Throws<ArgumentException>(() => passive.DenyKey("DenyKey=agent.ping"));
        Assert.Throws<ArgumentNullException>(() => active.AllowKey((string)null!));

        Assert.Equal("key", text.ParamName);
        Assert.Contains("'DenyKey=a['", text.Message, StringComparison.Ordinal);
        Assert.Equal("key", empty.ParamName);
        Assert.Equal("key", prefixed.ParamName);
    }

    private static ZabbixItemKey Key(string text) => ZabbixItemKey.Parse(text);
}
