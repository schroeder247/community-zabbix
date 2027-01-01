// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Hosting;
using Community.Zabbix.Protocol;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.Tests;

/// <summary>
/// One id type across the packages: the API writes an id as a decimal string, the framed protocol as a number, and an id
/// read from either joins one read from the other with no conversion.
/// </summary>
public sealed class ZabbixIdTests
{
    [Theory]
    [InlineData("42\0")]
    [InlineData("42\0\0")]
    [InlineData("\0")]
    public void A_typed_id_requires_digits_to_the_end(string input)
    {
        Assert.False(ZabbixHostId.TryParse(input, null, out ZabbixHostId id));
        Assert.Equal(default, id);
        Assert.Throws<FormatException>(() => ZabbixHostId.Parse(input.AsSpan(), null));
        Assert.False(ZabbixHostId.TryParse(Encoding.UTF8.GetBytes(input), null, out id));
        Assert.Equal(default, id);
        Assert.Throws<FormatException>(() => ZabbixHostId.Parse(Encoding.UTF8.GetBytes(input), null));
        Assert.False(ZabbixIds.TryParse(Encoding.UTF8.GetBytes(input), out ulong number));
        Assert.Equal(0UL, number);
        string json = JsonSerializer.Serialize(input);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ZabbixHost>($$"""{"hostid":{{json}}}""", ZabbixJson.Options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize($$"""[{"hostid":{{json}}}]""", ZabbixIdRead.Ids("hostid")));
        Assert.True(RefusesAsFramed(json));
    }

    [Theory]
    [InlineData("""{"hostid":"10084"}""")]
    [InlineData("""{"hostid":10084}""")]
    public void The_API_record_reads_either_JSON_form_and_writes_the_string(string json)
    {
        ZabbixHost host = JsonSerializer.Deserialize<ZabbixHost>(json, ZabbixJson.Options)!;

        Assert.Equal(10084UL, host.HostId);
        Assert.Contains("\"hostid\":\"10084\"", JsonSerializer.Serialize(host, ZabbixJson.Options), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"hostid":-1}""")]
    [InlineData("""{"hostid":1.5}""")]
    [InlineData("""{"hostid":"x"}""")]
    [InlineData("""{"hostid":true}""")]
    public void A_token_that_is_not_an_id_is_a_JSON_error(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ZabbixHost>(json, ZabbixJson.Options));

    // One id grammar: decimal digits and nothing else, as the server writes an id, whatever the thread's culture. A sign or
    // white space, which a current-culture integer style takes (the culture's own sign included), is an id to no reader.
    [Theory]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("~1")]
    public void Every_reader_refuses_an_id_with_a_sign_or_white_space_under_any_culture(string text)
    {
        CultureInfo current = CultureInfo.CurrentCulture;
        var signed = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        signed.NumberFormat.PositiveSign = "~";
        CultureInfo.CurrentCulture = signed;
        try
        {
            string id = JsonSerializer.Serialize(text);
            using JsonDocument answer = JsonDocument.Parse($$"""{"hostids":[{{id}}],"interfaceid":{{id}}}""");
            using JsonDocument table = JsonDocument.Parse("""{"full_sync":1,"config_revision":1,"data":{"hosts":{"fields":["hostid","host","status"],"data":[[ID,"web-01",0]]}}}""".Replace("ID", id, StringComparison.Ordinal));

            Assert.Throws<InvalidDataException>(() => ZabbixIds.Read(answer.RootElement, "hostids"));                                  // a write's answer
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ZabbixHost>($$"""{"hostid":{{id}}}""", ZabbixJson.Options));   // an API record
            Assert.Throws<InvalidDataException>(() => ZabbixEmulation.Id(answer.RootElement, "interfaceid", "hostinterface.get"));     // an emulation's read
            Assert.True(RefusesAsFramed(id));                                                                                          // the framed protocol
            Assert.Empty(ZabbixProxyConfiguration.Empty.Merge(table.RootElement).Hosts);                                               // a proxy's configuration
        }
        finally
        {
            CultureInfo.CurrentCulture = current;
        }
    }

    private static bool RefusesAsFramed(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read();
        try
        {
            new ZabbixIdNumberConverter().Read(ref reader, typeof(ulong), JsonSerializerOptions.Default);
            return false;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    [Fact]
    public void The_framed_protocol_writes_an_id_as_a_number()
    {
        var row = new ZabbixProxyHistoryItem(1, 73184UL, new ZabbixClock(1_700_000_000, 0), "1");

        string json = JsonSerializer.Serialize(row, ZabbixProxyJson.Default.ZabbixProxyHistoryItem);

        Assert.Contains("\"itemid\":73184", json, StringComparison.Ordinal);
    }

    [Fact]
    public void An_active_check_assignment_reads_the_id_the_server_writes()
    {
        ZabbixActiveChecksResponse response = JsonSerializer.Deserialize("""{"response":"success","data":[{"key":"agent.ping","itemid":42237,"delay":"1m","lastlogsize":0,"mtime":0}]}""", ZabbixActiveAgentJson.Default.ZabbixActiveChecksResponse)!;

        Assert.Equal(42237UL, Assert.Single(response.Data!).ItemId);
    }

    [Fact]
    public void A_filter_takes_ids_as_the_API_compares_them()
    {
        ZabbixFieldValue one = 10084UL;
        ZabbixFieldValue many = new ulong[] { 1, 2 };

        Assert.Equal("10084", one.Element.GetString());
        Assert.Equal("""["1","2"]""", many.Element.GetRawText());
        Assert.Equal("""["5"]""", new ZabbixHostGetFilter { HostId = [5] }["hostid"].Element.GetRawText());
    }

    [Fact]
    public void A_polymorphic_id_reads_as_the_type_its_kind_names_and_as_no_other()
    {
        var trigger = new ZabbixEvent { ObjectType = ZabbixEventObject.Trigger, ObjectId = 13491 };
        var item = new ZabbixProblem { ObjectType = ZabbixEventObject.Item, ObjectId = 42237 };

        Assert.Equal(new ZabbixTriggerId(13491), trigger.TriggerId);
        Assert.Null(trigger.ItemId);
        Assert.Equal(new ZabbixItemId(42237), item.ItemId);
        Assert.Null(item.TriggerId);
        Assert.DoesNotContain("triggerid", JsonSerializer.Serialize(trigger, ZabbixApiJson.Default.ZabbixEvent), StringComparison.OrdinalIgnoreCase);   // read from objectid, never sent
    }
}
