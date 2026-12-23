// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// <see cref="ZabbixDiscovery"/> is low-level discovery data as Zabbix reads it: an array of rows, each a set of LLD macros
/// and their values. It writes the macros of a row in the order they were given, refuses a name Zabbix wouldn't read as a
/// macro, writes <see langword="null"/> as an empty string (Zabbix leaves a <c>null</c> macro unexpanded), reads the array
/// and the old <c>{"data":[…]}</c> form, and compares by rows, macros and values in order.
/// </summary>
public sealed class ZabbixDiscoveryTests
{
    private sealed record Queue(string Name, string? Kind);

    private static readonly Queue[] Queues = [new("orders", "fifo"), new("refunds", null)];

    private static ZabbixDiscovery QueueRows() => ZabbixDiscovery.Create(Queues, queue => [("{#QUEUE}", queue.Name), ("{#KIND}", queue.Kind)]);

    [Fact]
    public void Each_element_makes_a_row_with_its_macros_in_the_order_they_were_given()
    {
        ZabbixDiscovery rows = QueueRows();

        Assert.Equal("""[{"{#QUEUE}":"orders","{#KIND}":"fifo"},{"{#QUEUE}":"refunds","{#KIND}":""}]""", rows.ToString());
        Assert.Equal(2, rows.Count);
        Assert.Equal(["{#QUEUE}", "{#KIND}"], rows[0].Keys);
        Assert.Equal("refunds", rows[1]["{#QUEUE}"]);
        Assert.Equal([("orders", "fifo"), ("refunds", "")], rows.Select(row => (row["{#QUEUE}"], row["{#KIND}"])));
    }

    [Fact]
    public void Nothing_discovered_is_an_empty_array_and_the_one_empty_instance()
    {
        Assert.Equal("[]", ZabbixDiscovery.Empty.ToString());
        Assert.Same(ZabbixDiscovery.Empty, ZabbixDiscovery.Create(Array.Empty<Queue>(), queue => [("{#QUEUE}", queue.Name)]));
        Assert.Same(ZabbixDiscovery.Empty, ZabbixDiscovery.Parse("[]"));
        Assert.Empty(ZabbixDiscovery.Empty);
    }

    [Fact]
    public void A_row_may_carry_no_macros()
        => Assert.Equal("[{}]", ZabbixDiscovery.Create([1], _ => []).ToString());

    [Theory]
    [InlineData("{QUEUE}")]
    [InlineData("{#}")]
    [InlineData("{#QUEUE-NAME}")]
    [InlineData("{#QUEUE }")]
    [InlineData("{$QUEUE}")]
    [InlineData("{{#QUEUE}.regsub(\"a\",\\1)}")]
    [InlineData("{#ÄRGER}")]
    [InlineData("")]
    public void A_name_Zabbix_wouldn_t_read_as_a_macro_is_refused_and_named(string macro)
    {
        // the string converts to a ZabbixLldMacroName in the caller's selector, which refuses it as Parse does
        FormatException refused = Assert.Throws<FormatException>(() => ZabbixDiscovery.Create([1], _ => [(macro, "x")]));

        Assert.Contains($"'{macro}'", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A macro is named as <see cref="ZabbixLldMacroName"/> names one: bare, with its number sign, in braces, in any case.</summary>
    [Theory]
    [InlineData("QUEUE")]
    [InlineData("#QUEUE")]
    [InlineData("{#QUEUE}")]
    [InlineData("queue")]
    public void A_macro_is_named_bare_or_in_braces_as_ZabbixLldMacroName_reads_one(string macro)
    {
        Assert.Equal("""[{"{#QUEUE}":"x"}]""", ZabbixDiscovery.Create([1], _ => [(macro, "x")]).ToString());
        Assert.Equal("""[{"{#QUEUE}":"x"}]""", ZabbixDiscovery.Create([1], _ => [(ZabbixLldMacroName.Parse(macro), "x")]).ToString());
    }

    [Fact]
    public void A_macro_without_a_name_is_refused_and_a_bare_name_twice_is_one_macro_twice()
    {
        ArgumentException unnamed = Assert.Throws<ArgumentException>(() => ZabbixDiscovery.Create([1], _ => [(default(ZabbixLldMacroName), "x")]));
        ArgumentException twice = Assert.Throws<ArgumentException>(() => ZabbixDiscovery.Create([1], _ => [("QUEUE", "a"), ("{#QUEUE}", "b")]));

        Assert.Equal("macros", unnamed.ParamName);
        Assert.Equal("macros", twice.ParamName);
        Assert.Contains("twice", twice.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_macro_s_name_takes_upper_case_letters_digits_dots_and_underscores()
        => Assert.Equal("""[{"{#A.B_9}":"x"}]""", ZabbixDiscovery.Create([1], _ => [("{#A.B_9}", "x")]).ToString());

    [Fact]
    public void A_row_that_names_a_macro_twice_or_a_selector_that_returns_nothing_is_refused()
    {
        ArgumentException twice = Assert.Throws<ArgumentException>(() => ZabbixDiscovery.Create([1], _ => [("{#QUEUE}", "a"), ("{#QUEUE}", "b")]));
        ArgumentException none = Assert.Throws<ArgumentException>(() => ZabbixDiscovery.Create([1], _ => null!));

        Assert.Contains("{#QUEUE} twice", twice.Message, StringComparison.Ordinal);
        Assert.Equal("macros", none.ParamName);
        Assert.Throws<ArgumentNullException>(() => ZabbixDiscovery.Create<int>(null!, _ => []));
        Assert.Throws<ArgumentNullException>(() => ZabbixDiscovery.Create([1], null!));
    }

    [Fact]
    public void Quotes_backslashes_and_control_characters_are_escaped_and_other_text_is_written_as_it_is()
    {
        ZabbixDiscovery rows = ZabbixDiscovery.Create([1], _ => [("{#PATH}", "C:\\data \"x\"\n\t"), ("{#NAME}", "Größe <b>&'é")]);

        Assert.Equal("""[{"{#PATH}":"C:\\data \"x\"\n\t","{#NAME}":"Größe <b>&'é"}]""", rows.ToString());
        Assert.Equal(rows, ZabbixDiscovery.Parse(rows.ToString()));
    }

    [Fact]
    public void Parsing_reads_the_array_and_the_old_data_form_and_a_value_s_text_as_written()
    {
        ZabbixDiscovery array = ZabbixDiscovery.Parse("""[{"{#N}":1.50,"{#ON}":true,"{#OFF}":false,"{#NONE}":null,"{#S}":"x"}]""");
        ZabbixDiscovery wrapped = ZabbixDiscovery.Parse("""{"other":{"a":[1]},"data":[{"{#N}":"1"}]}""");

        Assert.Equal(new Dictionary<string, string> { ["{#N}"] = "1.50", ["{#ON}"] = "true", ["{#OFF}"] = "false", ["{#NONE}"] = "", ["{#S}"] = "x" }, array[0]);
        Assert.Equal("1", Assert.Single(wrapped)["{#N}"]);
    }

    [Fact]
    public void Parsing_takes_a_member_name_that_isn_t_a_macro_since_a_rule_s_paths_can_read_any_json()
        => Assert.Equal("orders", ZabbixDiscovery.Parse("""[{"name":"orders"}]""")[0]["name"]);

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"rows":[]}""")]
    [InlineData("""[1]""")]
    [InlineData("""[{"{#A}":{"b":1}}]""")]
    [InlineData("""[{"{#A}":[1]}]""")]
    [InlineData("""[{"{#A}":"1","{#A}":"2"}]""")]
    [InlineData("""[] []""")]
    [InlineData("""[{"{#A}":"1"}""")]
    public void Text_that_isn_t_discovery_data_is_refused_with_why(string text)
    {
        FormatException refused = Assert.Throws<FormatException>(() => ZabbixDiscovery.Parse(text));

        Assert.StartsWith("The text is not discovery data: ", refused.Message, StringComparison.Ordinal);
        Assert.False(ZabbixDiscovery.TryParse(text, out _));
        Assert.False(ZabbixDiscovery.TryParse(text.AsSpan(), out _));
    }

    [Fact]
    public void The_span_forms_and_the_parsing_interfaces_read_the_same_rows()
    {
        string json = QueueRows().ToString();

        Assert.Equal(QueueRows(), ZabbixDiscovery.Parse(json.AsSpan()));
        Assert.True(ZabbixDiscovery.TryParse(json.AsSpan(), out ZabbixDiscovery? spanned));
        Assert.Equal(QueueRows(), spanned);
        Assert.Equal(QueueRows(), ParseAs<ZabbixDiscovery>(json));
        Assert.False(ZabbixDiscovery.TryParse((string?)null, out _));
        Assert.Throws<ArgumentNullException>(() => ZabbixDiscovery.Parse((string)null!));
    }

    private static T ParseAs<T>(string text)
        where T : ISpanParsable<T>
        => T.Parse(text.AsSpan(), provider: null);

    [Fact]
    public void Two_instances_are_equal_when_their_rows_macros_and_values_agree_in_order()
    {
        ZabbixDiscovery reordered = ZabbixDiscovery.Create(Queues, queue => [("{#KIND}", queue.Kind), ("{#QUEUE}", queue.Name)]);
        ZabbixDiscovery cased = ZabbixDiscovery.Create(Queues, queue => [("{#QUEUE}", queue.Name.ToUpperInvariant()), ("{#KIND}", queue.Kind)]);
        ZabbixDiscovery fewer = ZabbixDiscovery.Create(Queues.Take(1), queue => [("{#QUEUE}", queue.Name), ("{#KIND}", queue.Kind)]);

        Assert.True(QueueRows().Equals(QueueRows()));
        Assert.Equal(QueueRows().GetHashCode(), QueueRows().GetHashCode());
        Assert.True(QueueRows().Equals((object)ZabbixDiscovery.Parse(QueueRows().ToString())));
        Assert.False(QueueRows().Equals(reordered));
        Assert.False(QueueRows().Equals(cased));
        Assert.False(QueueRows().Equals(fewer));
        Assert.False(QueueRows().Equals(null));
        Assert.False(QueueRows().Equals((object)QueueRows().ToString()));
    }

    [Fact]
    public void A_row_is_read_only_and_out_of_range_rows_are_refused()
    {
        ZabbixDiscovery rows = QueueRows();

        Assert.IsNotType<Dictionary<string, string>>(rows[0]);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)rows[0]).Add("{#X}", "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => rows[2]);
        Assert.Throws<ArgumentOutOfRangeException>(() => rows[-1]);
    }

    [Fact]
    public void A_typed_item_answers_the_rows_as_json_and_reads_them_back()
    {
        var key = new ZabbixItemKey<ZabbixDiscovery>("orders.queue.discovery");

        string text = key.FormatValue(QueueRows());

        Assert.Equal(QueueRows().ToString(), text);
        Assert.Equal(QueueRows(), key.ParseValue(text));
        Assert.Throws<FormatException>(() => key.ParseValue("[1]"));
        using JsonDocument written = JsonDocument.Parse(text);
        Assert.Equal(JsonValueKind.Array, written.RootElement.ValueKind);
    }

    [Fact]
    public async Task An_agent_s_typed_item_answers_discovery_data()
    {
        var key = new ZabbixItemKey<ZabbixDiscovery>("orders.queue.discovery");
        var items = new ZabbixItemDictionary();
        items.Add(key, () => QueueRows());

        ZabbixAgentAnswer answer = await items.AnswerAsync(ZabbixItemKey.Parse("orders.queue.discovery"), TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(QueueRows().ToString(), answer.Value);
    }
}
