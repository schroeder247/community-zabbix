// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Drawing;
using System.Text;
using System.Text.Json;

namespace Community.Zabbix.Tests;

/// <summary>
/// <see cref="ZabbixColor"/>, a color as the API takes it (<c>API_COLOR</c>, <c>/^[0-9a-f]{6}$/i</c>): six hex digits,
/// written in capitals, with a <see cref="Color"/> on either side, and a reply's text kept when it isn't a color.
/// </summary>
public sealed class ZabbixColorTests
{
    [Theory]
    [InlineData("FF8000", 0xFF, 0x80, 0x00)]
    [InlineData("ff8000", 0xFF, 0x80, 0x00)]
    [InlineData("#1A7C11", 0x1A, 0x7C, 0x11)]
    [InlineData("000000", 0, 0, 0)]
    public void Six_hex_digits_parse_to_their_parts_and_write_in_capitals(string text, byte r, byte g, byte b)
    {
        ZabbixColor color = ZabbixColor.Parse(text);

        Assert.Equal((r, g, b), (color.R, color.G, color.B));
        Assert.Equal(ZabbixColor.FromRgb(r, g, b), color);
        Assert.Equal(text.TrimStart('#').ToUpperInvariant(), color.ToString());
        Assert.Equal(color, ZabbixColor.Parse(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("FFF")]
    [InlineData("FF80001")]
    [InlineData("GG8000")]
    [InlineData("+F8000")]
    [InlineData("{$COLOR}")]
    public void Anything_else_is_refused(string text)
    {
        Assert.False(ZabbixColor.TryParse(text, out _));
        Assert.Throws<FormatException>(() => ZabbixColor.Parse(text));
    }

    [Fact]
    public void A_drawing_color_converts_without_its_alpha_and_back_opaque()
    {
        var zabbix = (ZabbixColor)Color.FromArgb(0x40, 0x12, 0x34, 0x56);

        Assert.Equal("123456", zabbix.ToString());
        Assert.Equal(Color.FromArgb(0x12, 0x34, 0x56).ToArgb(), ((Color)zabbix).ToArgb());
        Assert.Equal(zabbix, ZabbixColor.FromColor(Color.FromArgb(0x12, 0x34, 0x56)));
    }

    [Fact]
    public void The_wire_carries_the_text_and_a_reply_that_isnt_a_color_is_kept()
    {
        Assert.Equal("\"00CC00\"", JsonSerializer.Serialize(ZabbixColor.FromRgb(0, 0xCC, 0)));
        Assert.Equal(ZabbixColor.FromRgb(0xAA, 0xBB, 0xCC), JsonSerializer.Deserialize<ZabbixColor>("\"aabbcc\""));
        Assert.Equal("#ABC", JsonSerializer.Deserialize<ZabbixColor>("\"#ABC\"").ToString());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ZabbixColor>("123"));
    }

    [Fact]
    public void Span_formatting_writes_what_to_string_writes()
    {
        ZabbixColor color = ZabbixColor.FromRgb(1, 2, 3);
        Span<char> chars = stackalloc char[6];
        Span<byte> bytes = stackalloc byte[6];

        Assert.True(color.TryFormat(chars, out int written));
        Assert.Equal("010203", chars[..written].ToString());
        Assert.True(color.TryFormat(bytes, out written));
        Assert.Equal("010203", Encoding.UTF8.GetString(bytes[..written]));
        Assert.False(color.TryFormat(stackalloc char[5], out written));
        Assert.Equal(0, written);
        Assert.False(color.TryFormat(stackalloc byte[5], out written));
        Assert.Equal(0, written);

        ZabbixColor kept = JsonSerializer.Deserialize<ZabbixColor>("\"#ABC\"");
        Assert.True(kept.TryFormat(chars, out written));
        Assert.Equal("#ABC", chars[..written].ToString());
        Assert.True(kept.TryFormat(bytes, out written));
        Assert.Equal("#ABC", Encoding.UTF8.GetString(bytes[..written]));
    }
}
