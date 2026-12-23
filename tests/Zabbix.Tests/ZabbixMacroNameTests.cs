// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Text.Json;

namespace Community.Zabbix.Tests;

public sealed class ZabbixMacroNameTests
{
    [Theory]
    [InlineData("SNMP_COMMUNITY", "SNMP_COMMUNITY", null, false, "{$SNMP_COMMUNITY}")]
    [InlineData("snmp_community", "SNMP_COMMUNITY", null, false, "{$SNMP_COMMUNITY}")]
    [InlineData("$SNMP_COMMUNITY", "SNMP_COMMUNITY", null, false, "{$SNMP_COMMUNITY}")]
    [InlineData("{$SNMP_COMMUNITY}", "SNMP_COMMUNITY", null, false, "{$SNMP_COMMUNITY}")]
    [InlineData("LOW_SPACE_LIMIT:/tmp", "LOW_SPACE_LIMIT", "/tmp", false, "{$LOW_SPACE_LIMIT:\"/tmp\"}")]
    [InlineData("{$LOW_SPACE_LIMIT:\"/tmp\"}", "LOW_SPACE_LIMIT", "/tmp", false, "{$LOW_SPACE_LIMIT:\"/tmp\"}")]
    [InlineData("{$PASS: \"a \\\"b\\\" }\"}", "PASS", "a \"b\" }", false, "{$PASS:\"a \\\"b\\\" }\"}")]
    [InlineData("PASS:regex:\"^db\"", "PASS", "^db", true, "{$PASS:regex:\"^db\"}")]
    [InlineData("{$IF.SPEED:regex:^eth}", "IF.SPEED", "^eth", true, "{$IF.SPEED:regex:\"^eth\"}")]
    public void A_name_is_written_bare_or_in_braces_and_sent_in_braces(string text, string name, string? context, bool regex, string wire)
    {
        ZabbixMacroName macro = text;

        Assert.Equal(name, macro.Name);
        Assert.Equal(context, macro.Context);
        Assert.Equal(regex, macro.IsRegexContext);
        Assert.Equal(wire, macro.ToString());
        Assert.Equal(macro, ZabbixMacroName.Parse(wire));
        Assert.Equal(macro, ZabbixMacroName.Parse(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{$}")]
    [InlineData("{$SNMP")]
    [InlineData("SNMP COMMUNITY")]
    [InlineData("{#FSNAME}")]
    [InlineData("A:b}")]
    [InlineData("A:\"unclosed")]
    public void Anything_else_is_refused(string text)
    {
        Assert.False(ZabbixMacroName.TryParse(text, out _));
        Assert.Throws<FormatException>(() => ZabbixMacroName.Parse(text));
    }

    [Fact]
    public void A_context_is_added_fluently_and_sent_in_quotes()
    {
        ZabbixMacroName macro = ZabbixMacroName.FromString("LOW_SPACE_LIMIT");

        Assert.Equal("{$LOW_SPACE_LIMIT:\"/tmp\"}", macro.WithContext("/tmp").ToString());
        Assert.Equal("{$LOW_SPACE_LIMIT:\" spaced\"}", macro.WithContext(" spaced").ToString());
        Assert.Equal("{$LOW_SPACE_LIMIT:regex:\"^/var\"}", macro.WithRegexContext("^/var").ToString());
        Assert.NotEqual(macro.WithContext("^/var"), macro.WithRegexContext("^/var"));
    }

    [Fact]
    public void A_pair_takes_the_bare_name_and_sends_it_in_braces()
    {
        ZabbixHostMacroRequest[] macros = [("SNMP_COMMUNITY", "public"), ("{$PASS:\"db\"}", "secret")];

        string json = JsonSerializer.Serialize(macros[0].Macro);

        Assert.Equal("\"{$SNMP_COMMUNITY}\"", json);
        Assert.Equal("SNMP_COMMUNITY", macros[0].Macro.Name);
        Assert.Equal("db", macros[1].Macro.Context);
    }

    [Theory]
    [InlineData("\"{$SNMP_COMMUNITY}\"", "SNMP_COMMUNITY")]
    [InlineData("\"{$PASS:\\\"db\\\"}\"", "PASS")]
    [InlineData("\"not a macro\"", "")]
    public void A_reply_is_kept_as_the_server_wrote_it(string json, string name)
    {
        ZabbixMacroName macro = JsonSerializer.Deserialize<ZabbixMacroName>(json);

        Assert.Equal(name, macro.Name);
        Assert.Equal(JsonSerializer.Deserialize<string>(json), macro.ToString());
    }

    [Fact]
    public void A_bare_name_in_json_is_put_in_braces()
    {
        Assert.Equal("{$SNMP_COMMUNITY}", JsonSerializer.Deserialize<ZabbixMacroName>("\"SNMP_COMMUNITY\"").ToString());
        Assert.Equal("{#FSNAME}", JsonSerializer.Deserialize<ZabbixLldMacroName>("\"FSNAME\"").ToString());
    }

    [Theory]
    [InlineData("FSNAME")]
    [InlineData("fsname")]
    [InlineData("#FSNAME")]
    [InlineData("{#FSNAME}")]
    public void An_lld_macro_is_written_bare_or_in_braces_and_sent_in_braces(string text)
    {
        ZabbixLldMacroName macro = text;

        Assert.Equal("FSNAME", macro.Name);
        Assert.Equal("{#FSNAME}", macro.ToString());
        Assert.Equal("\"{#FSNAME}\"", JsonSerializer.Serialize(macro));
        Assert.Equal(macro, JsonSerializer.Deserialize<ZabbixLldMacroName>("\"{#FSNAME}\""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{#}")]
    [InlineData("{$FSNAME}")]
    [InlineData("FS NAME")]
    public void Anything_else_is_no_lld_macro(string text)
    {
        Assert.False(ZabbixLldMacroName.TryParse(text, out _));
        Assert.Throws<FormatException>(() => ZabbixLldMacroName.Parse(text));
    }
}
