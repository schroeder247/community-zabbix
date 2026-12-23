// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
//
// Hand-written part of the sketch: the get's own parameters beyond filter and search (ADR 0032, section 9). Each is its
// own SQL condition that Zabbix ANDs with everything else, so all of them build a plain ZabbixCondition: '&&' works,
// '||' doesn't compile (the base type's | is obsolete-as-error), which is exactly what the server can do.
using System.ComponentModel;
using System.Globalization;

namespace Community.Zabbix.Prototype;

/// <summary>Whether a server bound includes its own value: <c>&gt;=</c> or <c>&gt;</c>, <c>&lt;=</c> or <c>&lt;</c>.</summary>
public enum ZabbixBound { Inclusive, Exclusive }

/// <summary>
/// A range a get takes as two parameters (<c>time_from</c> and <c>time_till</c>, <c>eventid_from</c> and
/// <c>eventid_till</c>). Every comparison compiles, and each is sent exactly, whatever the service's own bounds are:
/// <c>alert.get</c>'s are strict, <c>event.get</c>'s inclusive, the APM gets' half-open.
/// </summary>
#pragma warning disable CS0660, CS0661
public sealed class ZabbixRangeField<TRecord, TValue> where TValue : notnull
{
    private readonly string? _from, _till;
    private readonly ZabbixBound _fromBound, _tillBound;
    private readonly Func<TValue, (long Floor, long Ceiling)> _whole;

    /// <param name="from">The lower parameter, or null when the get has none.</param>
    /// <param name="till">The upper parameter, or null when the get has none.</param>
    /// <param name="whole">The value as the whole units the server compares (seconds, ids), rounded down and up.</param>
    internal ZabbixRangeField(string? from, ZabbixBound fromBound, string? till, ZabbixBound tillBound, Func<TValue, (long Floor, long Ceiling)> whole)
        => (_from, _fromBound, _till, _tillBound, _whole) = (from, fromBound, till, tillBound, whole);

    // x >= v over whole units is x >= ceil(v); x > v is x >= floor(v) + 1; then to the server's own bound
    public static ZabbixCondition<TRecord> operator >=(ZabbixRangeField<TRecord, TValue> f, TValue v) => f.Lower(f._whole(v).Ceiling);
    public static ZabbixCondition<TRecord> operator >(ZabbixRangeField<TRecord, TValue> f, TValue v) => f.Lower(f._whole(v).Floor + 1);
    public static ZabbixCondition<TRecord> operator <=(ZabbixRangeField<TRecord, TValue> f, TValue v) => f.Upper(f._whole(v).Floor);
    public static ZabbixCondition<TRecord> operator <(ZabbixRangeField<TRecord, TValue> f, TValue v) => f.Upper(f._whole(v).Ceiling - 1);

    /// <summary>The field is exactly <paramref name="v"/>: both bounds.</summary>
    public static ZabbixCondition<TRecord> operator ==(ZabbixRangeField<TRecord, TValue> f, TValue v) => Conditions.And(f >= v, f <= v);

    /// <summary>The field is in <c>[from, till]</c>.</summary>
    public ZabbixCondition<TRecord> Between(TValue from, TValue till) => Conditions.And(this >= from, this <= till);

    [Obsolete("A range parameter can't exclude one value: use < and > in two queries.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixRangeField<TRecord, TValue> f, TValue v) => throw new NotSupportedException();

    private (string, string)? Pair => _from is not null && _till is not null ? (_from, _till) : null;

    // inclusive lowest whole value -> the parameter: v for >=, v - 1 for >
    private ZabbixCondition<TRecord> Lower(long lowest) => _from is null
        ? throw new NotSupportedException("This get has no lower bound for the field.")
        : new() { Params = ParamBag.Range(_from, lowest, null, _fromBound == ZabbixBound.Inclusive ? lowest : lowest - 1, null, Pair) };

    private ZabbixCondition<TRecord> Upper(long highest) => _till is null
        ? throw new NotSupportedException("This get has no upper bound for the field.")
        : new() { Params = ParamBag.Range(_till, null, highest, null, _tillBound == ZabbixBound.Inclusive ? highest : highest + 1, Pair) };
}

/// <summary>
/// A list parameter: the record belongs to one of the values (<c>groupids</c>, <c>severities</c>, <c>traceids</c>).
/// Two on the same parameter intersect.
/// </summary>
public sealed class ZabbixListField<TRecord, TValue> where TValue : notnull
{
    private readonly string _wire;
    internal ZabbixListField(string wire) => _wire = wire;

    public static ZabbixCondition<TRecord> operator ==(ZabbixListField<TRecord, TValue> f, TValue v) => f.In(v);
    public ZabbixCondition<TRecord> In(params TValue[] values) => new() { Params = ParamBag.List(_wire, values.Select(v => (object)Wire(v))) };
    public ZabbixCondition<TRecord> In(IEnumerable<TValue> values) => In([.. values]);

    [Obsolete("Zabbix's list parameters have no 'not in'.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixListField<TRecord, TValue> f, TValue v) => throw new NotSupportedException();

    private static string Wire(TValue v) => v is Enum e ? Convert.ToInt64(e, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)!;
}

/// <summary>A single-valued parameter (<c>source</c>, <c>object</c>, <c>history</c>): equality only.</summary>
public sealed class ZabbixValueField<TRecord, TValue> where TValue : notnull
{
    private readonly string _wire;
    internal ZabbixValueField(string wire) => _wire = wire;

    public static ZabbixCondition<TRecord> operator ==(ZabbixValueField<TRecord, TValue> f, TValue v)
        => new() { Params = ParamBag.Value(f._wire, v is Enum e ? Convert.ToInt64(e, CultureInfo.InvariantCulture) : v) };

    [Obsolete("Zabbix takes one value for this parameter, and no 'not equal'.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixValueField<TRecord, TValue> f, TValue v) => throw new NotSupportedException();
}
#pragma warning restore CS0660, CS0661

/// <summary>
/// A flag Zabbix only reads as "on" (<c>with_items</c>, <c>monitored_hosts</c>): 31 of them treat <c>false</c> as
/// <c>true</c>, because the PHP tests <c>!== null</c>. So the flag is a condition by itself, and <c>!</c> doesn't compile.
/// </summary>
public sealed class ZabbixFlag<TRecord>
{
    private readonly string _wire;
    internal ZabbixFlag(string wire) => _wire = wire;

    public static implicit operator ZabbixCondition<TRecord>(ZabbixFlag<TRecord> flag) => new() { Params = ParamBag.Value(flag._wire, true) };

    [Obsolete("Zabbix has no 'without' for this flag: sending false is read as true.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !(ZabbixFlag<TRecord> flag) => throw new NotSupportedException();
}

#pragma warning disable CS0660, CS0661
/// <summary>A switch Zabbix reads both ways (<c>templated</c>, <c>acknowledged</c>, <c>suppressed</c>): on, or <c>!</c> off.</summary>
public sealed class ZabbixSwitch<TRecord>
{
    private readonly string _wire;
    internal ZabbixSwitch(string wire) => _wire = wire;

    public static implicit operator ZabbixCondition<TRecord>(ZabbixSwitch<TRecord> s) => s == true;
    public static ZabbixCondition<TRecord> operator !(ZabbixSwitch<TRecord> s) => s == false;
    public static ZabbixCondition<TRecord> operator ==(ZabbixSwitch<TRecord> s, bool on) => new() { Params = ParamBag.Value(s._wire, on) };
    public static ZabbixCondition<TRecord> operator !=(ZabbixSwitch<TRecord> s, bool on) => s == !on;
}
#pragma warning restore CS0660, CS0661

/// <summary>
/// A get's tag filter (<c>tags</c> with <c>evaltype</c>; <c>problem_tags</c>, <c>service_tags</c>):
/// <c>h.Tags["env"] == "prod"</c>. It ORs as well as ANDs, with Zabbix's two modes (<c>CApiTagHelper</c>).
/// </summary>
public sealed class ZabbixTagsField<TRecord>
{
    private readonly string _wire, _evaltype;
    internal ZabbixTagsField(string wire, string evaltype) => (_wire, _evaltype) = (wire, evaltype);

    public ZabbixTag<TRecord> this[string tag] => new(_wire, _evaltype, tag);
}

#pragma warning disable CS0660, CS0661
public readonly struct ZabbixTag<TRecord>
{
    private readonly string _wire, _evaltype, _tag;
    internal ZabbixTag(string wire, string evaltype, string tag) => (_wire, _evaltype, _tag) = (wire, evaltype, tag);

    // TAG_OPERATOR_*: 0 contains, 1 equals, 2 not contains, 3 not equal, 4 exists, 5 not exists
    public static ZabbixTagCondition<TRecord> operator ==(ZabbixTag<TRecord> t, string value) => t.Make(1, value);
    public static ZabbixTagCondition<TRecord> operator !=(ZabbixTag<TRecord> t, string value) => t.Make(3, value);
    public ZabbixTagCondition<TRecord> Contains(string value) => Make(0, value);
    public ZabbixTagCondition<TRecord> DoesNotContain(string value) => Make(2, value);
    public ZabbixTagCondition<TRecord> Exists() => Make(4, "");
    public ZabbixTagCondition<TRecord> DoesNotExist() => Make(5, "");

    private ZabbixTagCondition<TRecord> Make(int op, string value)
    {
        // CApiTagHelper turns contains "" into exists: say what is sent
        if (op is 0 or 2 && value.Length == 0) throw new ArgumentException("An empty Contains is Exists() to Zabbix: call that instead.", nameof(value));
        return new() { Tags = { [_wire] = new TagGroup(_wire, _evaltype, [(_tag, op, value)], Glue.None) } };
    }
}
#pragma warning restore CS0660, CS0661

/// <summary>Tag conditions: they AND and OR among themselves, and AND with the rest.</summary>
public sealed class ZabbixTagCondition<TRecord> : ZabbixCondition<TRecord>
{
    internal ZabbixTagCondition() { }

    public static ZabbixTagCondition<TRecord> operator |(ZabbixTagCondition<TRecord> l, ZabbixTagCondition<TRecord> r) => Join(l, r, Glue.Any);
    public static ZabbixTagCondition<TRecord> operator &(ZabbixTagCondition<TRecord> l, ZabbixTagCondition<TRecord> r) => Join(l, r, Glue.All);

    private static ZabbixTagCondition<TRecord> Join(ZabbixTagCondition<TRecord> l, ZabbixTagCondition<TRecord> r, Glue glue)
    {
        // a tag condition holds one tag filter until it is ANDed with something else
        TagGroup joined = TagGroup.Join(l.Tags.Values.Single(), r.Tags.Values.Single(), glue);
        return new() { Tags = { [joined.Wire] = joined } };
    }
    public static bool operator true(ZabbixTagCondition<TRecord> c) => false;
    public static bool operator false(ZabbixTagCondition<TRecord> c) => false;
}

internal sealed record TagGroup(string Wire, string EvalType, List<(string Tag, int Op, string Value)> Items, Glue Glue)
{
    private static bool Negative(int op) => op is 2 or 3 or 5;

    // CApiTagHelper::getTagCondition, by tag name. evaltype 0 (And/Or): tags AND; within a tag, negatives only AND,
    // anything else ORs. evaltype 2 (Or): everything ORs, but one tag's negatives still AND among themselves.
    // Sound subset this accepts: '||' over positives (one tag: And/Or; several: Or); '&&' across tags, and over one
    // tag's negatives. Glue.Any here means evaltype Or; Glue.All, And/Or with at least one AND.
    public static TagGroup Join(TagGroup l, TagGroup r, Glue glue)
    {
        if (l.Wire != r.Wire) throw new ArgumentException($"'{l.Wire}' and '{r.Wire}' are two tag filters, which Zabbix ANDs: use '&&'.");
        List<(string Tag, int Op, string Value)> items = [.. l.Items, .. r.Items];
        if (items.Where(i => i.Op == 4).Any(e => items.Any(i => i.Tag == e.Tag && i.Op != 4)))
            throw new ArgumentException("Zabbix lets Exists() override every other condition on the same tag: drop one of them.");
        if (glue == Glue.Any)
        {
            if (items.Any(i => Negative(i.Op)) || l.Glue == Glue.All || r.Glue == Glue.All)
                throw new ArgumentException("Zabbix's tag filter ORs only conditions that a tag has or matches: '||' with '!=', DoesNotContain, DoesNotExist or an '&&' can't be sent.");
            bool oneTag = items.Select(i => i.Tag).Distinct(StringComparer.Ordinal).Count() == 1;
            return new(l.Wire, l.EvalType, items, oneTag ? Glue.None : Glue.Any);
        }
        if (l.Glue == Glue.Any || r.Glue == Glue.Any)
            throw new ArgumentException("Zabbix's tag filter is And/Or or Or for the whole get: '(a || b) && c' over different tags can't be sent.");
        foreach (string tag in l.Items.Select(i => i.Tag).Intersect(r.Items.Select(i => i.Tag), StringComparer.Ordinal))
            if (items.Any(i => i.Tag == tag && !Negative(i.Op)) || (items.Any(i => i.Tag == tag && i.Op == 5) && items.Any(i => i.Tag == tag && i.Op != 5)))
                throw new ArgumentException($"Zabbix ORs what one tag has or matches: '{tag}' can't be ANDed with itself, except '!=' and DoesNotContain with each other.");
        return new(l.Wire, l.EvalType, items, Glue.All);
    }
}

/// <summary>The parameters a condition sets, besides filter and search.</summary>
internal sealed class ParamBag
{
    public Dictionary<string, object> Values { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, HashSet<object>> Lists { get; } = new(StringComparer.Ordinal);
    // each range parameter: the tightest whole bound asked (for the empty check) and the value to send
    public Dictionary<string, (long? Lo, long? Hi, long? Send)> Ranges { get; } = new(StringComparer.Ordinal);
    public HashSet<(string From, string Till)> Pairs { get; } = [];
    public bool Unsatisfiable { get; private set; }

    public static ParamBag Value(string wire, object value) { var b = new ParamBag(); b.Values[wire] = value; return b; }
    public static ParamBag List(string wire, IEnumerable<object> values) { var b = new ParamBag(); b.Lists[wire] = [.. values]; b.Unsatisfiable = b.Lists[wire].Count == 0; return b; }
    public static ParamBag Range(string wire, long? lo, long? hi, long? sendLo, long? sendHi, (string, string)? pair)
    {
        var b = new ParamBag();
        b.Ranges[wire] = (lo, hi, sendLo ?? sendHi);
        if (pair is { } p) b.Pairs.Add(p);
        return b;
    }

    public static ParamBag And(ParamBag l, ParamBag r)
    {
        var b = new ParamBag { Unsatisfiable = l.Unsatisfiable || r.Unsatisfiable };
        foreach (ParamBag side in new[] { l, r })
        {
            b.Pairs.UnionWith(side.Pairs);
            foreach ((string k, object v) in side.Values)
            {
                if (b.Values.TryGetValue(k, out object? had) && !Equals(had, v))
                    throw new ArgumentException($"'{k}' takes one value, and this query sets it to {had} and {v}.");
                b.Values[k] = v;
            }
            foreach ((string k, HashSet<object> v) in side.Lists)
            {
                if (b.Lists.TryGetValue(k, out HashSet<object>? had)) had.IntersectWith(v); else b.Lists[k] = [.. v];
                b.Unsatisfiable |= b.Lists[k].Count == 0;
            }
            foreach ((string k, (long? lo, long? hi, long? send)) in side.Ranges)
            {
                // two lower bounds: the higher wins; two upper: the lower
                if (b.Ranges.TryGetValue(k, out var had))
                {
                    bool lower = lo is not null;
                    bool keepNew = lower ? lo > had.Lo : hi < had.Hi;
                    if (keepNew) b.Ranges[k] = (lo, hi, send);
                }
                else b.Ranges[k] = (lo, hi, send);
            }
        }
        return b;
    }

    /// <summary>Nothing can match: an empty list, or a lower bound above the upper one of the same pair.</summary>
    public bool Empty
        => Unsatisfiable || Pairs.Any(p => Ranges.TryGetValue(p.From, out var f) && Ranges.TryGetValue(p.Till, out var t) && f.Lo > t.Hi);

    public IEnumerable<KeyValuePair<string, object>> Lower()
    {
        foreach (var p in Values) yield return p;
        foreach (var p in Lists) yield return new(p.Key, p.Value.ToArray());
        foreach (var p in Ranges) yield return new(p.Key, p.Value.Send!.Value);
    }
}

/// <summary>Seconds and ids as the whole values the server compares.</summary>
internal static class Whole
{
    public static (long, long) Seconds(DateTimeOffset t)
    {
        long ticks = t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        long floor = Math.DivRem(ticks, TimeSpan.TicksPerSecond, out long rest);
        if (rest < 0) { floor--; rest += TimeSpan.TicksPerSecond; }
        return (floor, rest == 0 ? floor : floor + 1);
    }

    public static (long, long) Id(ulong id) => ((long)id, (long)id);
}
