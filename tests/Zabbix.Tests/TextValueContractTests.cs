// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using System.Text;
using CsCheck;

namespace Community.Zabbix.Tests;

/// <summary>
/// The one contract every value with a text form meets (ADR 0018 §1), as properties over generated values (CsCheck):
/// <c>Parse(ToString())</c> is the value, <c>TryFormat</c> writes what <c>ToString()</c> returns, the UTF-8 forms agree
/// with the UTF-16 ones, a destination one short is refused, and a format other than the empty one throws through the
/// interfaces. One generic method checks them all, so each type is reached only through the interfaces.
/// </summary>
public sealed class TextValueContractTests
{
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_";
    private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private static readonly Gen<string> Macro = Gen.Select(Gen.OneOfConst("{$", "{#"), Gen.String[Gen.Char[Upper], 1, 10]).Select((open, name) => open + name + "}");

    private static readonly Gen<long> Seconds = Gen.Long[0, int.MaxValue];

    private static readonly Gen<string> UserMacro = Gen.String[Gen.Char[Upper], 1, 10].Select(name => "{$" + name + "}");

    // Small enough that a week's worth stays under the 2,147,483,647 seconds the grammar takes.
    private static readonly Gen<string> Suffixed = Gen.Select(Gen.Int[0, 3_000], Gen.OneOfConst("", "s", "m", "h", "d", "w"))
        .Select((number, suffix) => number.ToString(CultureInfo.InvariantCulture) + suffix);

    [Fact]
    public void A_port_meets_the_text_contract()
        => Holds(Gen.OneOf(Gen.Int[0, IPEndPoint.MaxPort].Select(ZabbixPort.FromInt32), Macro.Select(ZabbixPort.Parse)));

    [Fact]
    public void A_duration_meets_the_text_contract()
        => Holds(Gen.OneOf(
            Seconds.Select(seconds => ZabbixDuration.FromTimeSpan(TimeSpan.FromSeconds(seconds))),
            Gen.OneOf(Suffixed, Gen.Select(Gen.Int[0, 60], Gen.OneOfConst("M", "y")).Select((number, suffix) => number.ToString(CultureInfo.InvariantCulture) + suffix), Macro, Gen.Const(string.Empty)).Select(ZabbixDuration.Parse)));

    [Fact]
    public void An_interval_meets_the_text_contract()
        => Holds(Gen.OneOf(
            Seconds.Select(seconds => ZabbixInterval.FromTimeSpan(TimeSpan.FromSeconds(seconds))),
            Gen.OneOf(Suffixed, Macro, Gen.OneOfConst("1m;10s/1-5,09:00-18:00", "0;wd1-5h9", "{$DELAY};{$FLEX}")).Select(ZabbixInterval.Parse)));

    [Fact]
    public void An_allowed_host_meets_the_text_contract()
        => Holds(Gen.OneOf(
            Gen.Byte.Array[4].Select(bytes => ZabbixPeer.FromIPAddress(new IPAddress(bytes))),
            Gen.Byte.Array[16].Select(bytes => ZabbixPeer.FromIPAddress(new IPAddress(bytes))),
            Gen.Select(Gen.Byte.Array[4], Gen.Int[0, 32]).Select((bytes, prefix) => ZabbixPeer.Parse(new IPAddress(bytes) + "/" + prefix.ToString(CultureInfo.InvariantCulture))),
            Gen.String[Gen.Char["abcxyz019-"], 1, 12].Select(label => ZabbixPeer.Parse("a" + label + ".example")),
            UserMacro.Select(ZabbixPeer.Parse)));

    [Fact]
    public void An_item_key_meets_the_text_contract()
        => Holds(Gen.Select(Gen.String[Gen.Char[Letters + "._-"], 1, 12], Gen.String[Gen.Char["ab1 \",[]\\./é€"], 0, 8].Array[0, 4])
            .Where((name, parameters) => ZabbixItemKey.TryCreate(name, parameters, out _))
            .Select((name, parameters) => ZabbixItemKey.Create(name, parameters)));

    [Fact]
    public void An_api_method_meets_the_text_contract()
        => Holds(Gen.Select(Gen.String[Gen.Char[Letters], 1, 12], Gen.String[Gen.Char[Letters], 1, 20])
            .Select((obj, method) => new ZabbixApiMethod(obj + "." + method)));

    [Fact]
    public void The_text_values_have_the_utf_8_forms_ip_address_has()
    {
        Assert.Equal(ZabbixPort.FromInt32(10050), ZabbixPort.Parse("10050"u8));
        Assert.True(ZabbixDuration.TryParse("90d"u8, out ZabbixDuration days));
        Assert.Equal(TimeSpan.FromDays(90), days.Length);
        Assert.False(ZabbixInterval.TryParse("1x"u8, out _));
        Assert.False(ZabbixPeer.TryParse(new byte[] { 0xC3, 0x28 }.AsSpan(), out _));                         // not UTF-8
        Assert.Throws<FormatException>(() => ZabbixItemKey.Parse(new byte[] { 0xFF }.AsSpan()));
        Assert.Equal(ZabbixApiMethod.HostGet, ZabbixApiMethod.Parse("HOST.GET"u8));
        Assert.True(ZabbixApiMethod.TryParse("host.get", out ZabbixApiMethod method));
        Assert.Equal(ZabbixApiMethod.HostGet, method);
        Assert.False(ZabbixApiMethod.TryParse("host", out _));
        Assert.False(ZabbixApiMethod.TryParse((string?)null, out _));
        Assert.Throws<FormatException>(() => ZabbixApiMethod.Parse("host".AsSpan()));
    }

    [Fact]
    public void A_text_value_reached_through_a_generic_constraint_round_trips_without_a_string()
    {
        Assert.Equal(ZabbixPort.FromInt32(161), Twice(ZabbixPort.FromInt32(161)));
        Assert.Equal(ZabbixDuration.Parse("{$HISTORY}"), Twice(ZabbixDuration.Parse("{$HISTORY}")));
        Assert.Equal(ZabbixInterval.Parse("30s"), Twice(ZabbixInterval.Parse("30s")));
        Assert.Equal(ZabbixPeer.Parse("10.0.0.0/8"), Twice(ZabbixPeer.Parse("10.0.0.0/8")));
        Assert.Equal(ZabbixItemKey.Parse("vfs.fs.size[/,pfree]"), Twice(ZabbixItemKey.Parse("vfs.fs.size[/,pfree]")));
        Assert.Equal(ZabbixApiMethod.ConfigurationImport, Twice(ZabbixApiMethod.ConfigurationImport));
        Assert.Equal(new ZabbixHostId(ulong.MaxValue), Twice(new ZabbixHostId(ulong.MaxValue)));

        static T Twice<T>(T value) where T : IUtf8SpanFormattable, IUtf8SpanParsable<T>
        {
            Span<byte> buffer = stackalloc byte[256];
            Assert.True(value.TryFormat(buffer, out int written, default, provider: null));
            return T.Parse(buffer[..written], provider: null);
        }
    }

    private static void Holds<T>(Gen<T> values)
        where T : struct, IEquatable<T>, IParsable<T>, ISpanParsable<T>, ISpanFormattable, IUtf8SpanParsable<T>, IUtf8SpanFormattable
        => values.Sample(value =>
        {
            string text = value.ToString()!;
            Assert.Equal(value, T.Parse(text, CultureInfo.InvariantCulture));
            Assert.True(T.TryParse(text.AsSpan(), CultureInfo.GetCultureInfo("de-DE"), out T fromSpan));
            Assert.Equal(value, fromSpan);
            Assert.Equal(text, value.ToString(null, CultureInfo.GetCultureInfo("tr-TR")));
            Assert.Equal(text, value.ToString(string.Empty, null));

            var chars = new char[text.Length];
            Assert.True(value.TryFormat(chars, out int charsWritten, default, null));
            Assert.Equal(text, new string(chars, 0, charsWritten));
            if (text.Length > 0)
            {
                Assert.False(value.TryFormat(chars.AsSpan(0, text.Length - 1), out charsWritten, default, null));
                Assert.Equal(0, charsWritten);
            }

            byte[] expected = Encoding.UTF8.GetBytes(text);
            var bytes = new byte[expected.Length];
            Assert.True(value.TryFormat(bytes, out int bytesWritten, default, null));
            Assert.Equal(expected, bytes.AsSpan(0, bytesWritten).ToArray());
            Assert.Equal(value, T.Parse(bytes, null));
            Assert.True(T.TryParse(bytes, null, out T fromUtf8));
            Assert.Equal(value, fromUtf8);
            if (expected.Length > 0)
            {
                Assert.False(value.TryFormat(bytes.AsSpan(0, expected.Length - 1), out bytesWritten, default, null));
                Assert.Equal(0, bytesWritten);
            }

            Assert.Throws<FormatException>(() => value.ToString("G", null));
            Assert.Throws<FormatException>(() => value.TryFormat(new char[text.Length + 8], out _, "x", null));
            Assert.Throws<FormatException>(() => value.TryFormat(new byte[expected.Length + 8], out _, "x", null));
            Assert.Equal(value.GetHashCode(), T.Parse(text, null).GetHashCode());
        }, iter: 2_000);
}
