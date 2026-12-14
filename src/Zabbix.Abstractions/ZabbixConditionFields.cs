// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

// The members of a typed query's Where view (ADR 0032, sections 3, 4 and 9): what each part of a get can state, and
// nothing else. An operator Zabbix has no meaning for is declared [Obsolete(error: true)], so the compiler explains it
// (CS0619) rather than saying only that the operator isn't defined. == builds a condition, and a field is never compared,
// so the types define no Equals (CS0660, CS0661).
#pragma warning disable CS0660, CS0661

/// <summary>
/// Represents a field a get can filter by: equal to a value, or <see cref="In(TValue[])"/> a list. Nothing else compiles,
/// because Zabbix's <c>filter</c> is IN and nothing else (<c>CApiService::dbFilter</c>).
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type, as the record types it.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); In is the named form of ==.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public class ZabbixFilterField<TRecord, TValue>
    where TValue : notnull
{
    internal ZabbixFilterField(string wireName) => WireName = wireName;

    /// <summary>Gets the field's wire name.</summary>
    public string WireName { get; }

    /// <summary>The field holds <paramref name="value"/>: <c>filter: { field: [value] }</c>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">The value is the empty text, which Zabbix 7.0 skips, so it would match every record.</exception>
    public static ZabbixFilter<TRecord> operator ==(ZabbixFilterField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.In(value);
    }

    /// <summary>Unsupported: Zabbix's filter has no "not equal".</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.FilterNotEqual, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterNotEqual);

    /// <summary>Unsupported: Zabbix's filter compares for equality only.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator <=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <inheritdoc cref="op_LessThan"/>
    [Obsolete(ZabbixQueryMessages.FilterOrder, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator >=(ZabbixFilterField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.FilterOrder);

    /// <summary>The field holds one of <paramref name="values"/>: <c>filter: { field: [values] }</c>. No value matches
    /// nothing, and the query then makes no call.</summary>
    /// <param name="values">The values.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">A value is the empty text, which Zabbix 7.0 skips, so it would match every record.</exception>
    public ZabbixFilter<TRecord> In(params TValue[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new(ZabbixConditionState.In(WireName, values));
    }

    /// <inheritdoc cref="In(TValue[])"/>
    public ZabbixFilter<TRecord> In(IEnumerable<TValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return In([.. values]);
    }

    /// <summary>Returns the field's wire name.</summary>
    /// <returns>The wire name.</returns>
    public override string ToString() => WireName;
}

/// <summary>
/// Represents a field a get can both filter by (<c>==</c>, <c>In</c>) and search (<see cref="Contains"/> and its kin).
/// A search ignores case, as Zabbix compares upper case.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type, as the record types it; the search matches its text.</typeparam>
public class ZabbixTextField<TRecord, TValue> : ZabbixFilterField<TRecord, TValue>
    where TValue : notnull
{
    internal ZabbixTextField(string wireName)
        : base(wireName)
    {
    }

    /// <summary>The field contains <paramref name="text"/>, ignoring case: <c>search</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The search.</returns>
    public ZabbixSearch<TRecord> Contains(string text) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.Contains, text));

    /// <summary>The field starts with <paramref name="text"/>, ignoring case: <c>startSearch</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The search.</returns>
    public ZabbixSearch<TRecord> StartsWith(string text) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.StartsWith, text));

    /// <summary>The whole field matches <paramref name="pattern"/>, where <c>*</c> is any text, ignoring case:
    /// <c>searchWildcardsEnabled</c>.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The search.</returns>
    public ZabbixSearch<TRecord> Like(string pattern) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.Like, pattern));
}

/// <summary>Represents a text field a get can both filter by (<c>==</c>, <c>In</c>) and search (<c>Contains</c> and its kin).</summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
public sealed class ZabbixTextField<TRecord> : ZabbixTextField<TRecord, string>
{
    internal ZabbixTextField(string wireName)
        : base(wireName)
    {
    }
}

/// <summary>
/// Represents a field a get can search but not filter by: <see cref="Contains"/> and its kin, and no <c>==</c>. A search
/// ignores case, as Zabbix compares upper case.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators exist only to explain, at compile time, what Zabbix can't do.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== is refused at compile time; a field is never compared.")]
public sealed class ZabbixSearchField<TRecord>
{
    internal ZabbixSearchField(string wireName) => WireName = wireName;

    /// <summary>Gets the field's wire name.</summary>
    public string WireName { get; }

    /// <inheritdoc cref="ZabbixTextField{TRecord, TValue}.Contains"/>
    public ZabbixSearch<TRecord> Contains(string text) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.Contains, text));

    /// <inheritdoc cref="ZabbixTextField{TRecord, TValue}.StartsWith"/>
    public ZabbixSearch<TRecord> StartsWith(string text) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.StartsWith, text));

    /// <inheritdoc cref="ZabbixTextField{TRecord, TValue}.Like"/>
    public ZabbixSearch<TRecord> Like(string pattern) => new(ZabbixConditionState.Match(WireName, ZabbixSearchKind.Like, pattern));

    /// <summary>Unsupported: the get can search this field but not filter by it.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.SearchOnly, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator ==(ZabbixSearchField<TRecord> field, string value) => throw new NotSupportedException(ZabbixQueryMessages.SearchOnly);

    /// <summary>Unsupported: the get can search this field but not filter by it.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.SearchOnlyNot, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixFilter<TRecord> operator !=(ZabbixSearchField<TRecord> field, string value) => throw new NotSupportedException(ZabbixQueryMessages.SearchOnlyNot);

    /// <summary>Returns the field's wire name.</summary>
    /// <returns>The wire name.</returns>
    public override string ToString() => WireName;
}

/// <summary>
/// Represents a range a get takes as two parameters (<c>time_from</c> and <c>time_till</c>, <c>eventid_from</c> and
/// <c>eventid_till</c>). Every comparison compiles, and each is sent exactly, whatever the service's own bounds are:
/// <c>alert.get</c>'s are strict, <c>event.get</c>'s inclusive, the APM gets' half-open. A bound between two whole
/// units the server compares (seconds, ids) rounds the way that keeps the comparison true.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); Between is the named form of a pair.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixRangeField<TRecord, TValue>
    where TValue : notnull
{
    private readonly ZabbixRangeBound? _from;
    private readonly ZabbixRangeBound? _till;

    internal ZabbixRangeField(string? fromWire, bool fromInclusive, string? tillWire, bool tillInclusive)
    {
        (string, string)? pair = fromWire is not null && tillWire is not null ? (fromWire, tillWire) : null;
        _from = fromWire is null ? null : new(fromWire, fromInclusive, pair);
        _till = tillWire is null ? null : new(tillWire, tillInclusive, pair);
    }

    /// <summary>The field is at least <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator >=(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Lower(ZabbixQueryValues.Whole(value).Ceiling));
    }

    /// <summary>The field is above <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator >(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Lower(ZabbixQueryValues.Whole(value).Floor + 1));
    }

    /// <summary>The field is at most <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator <=(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Upper(ZabbixQueryValues.Whole(value).Floor));
    }

    /// <summary>The field is below <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator <(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(field.Upper(ZabbixQueryValues.Whole(value).Ceiling - 1));
    }

    /// <summary>The field is exactly <paramref name="value"/>: both bounds.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator ==(ZabbixRangeField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Between(value, value);
    }

    /// <summary>Unsupported: a range can't exclude one value.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.RangeNotEqual, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixRangeField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.RangeNotEqual);

    /// <summary>The field is in <c>[from, till]</c>, both ends included.</summary>
    /// <param name="from">The lowest value.</param>
    /// <param name="till">The highest value.</param>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> Between(TValue from, TValue till)
        => new(ZabbixConditionState.And(Lower(ZabbixQueryValues.Whole(from).Ceiling), Upper(ZabbixQueryValues.Whole(till).Floor)));

    // the lowest whole value the field may hold, sent as the service's own bound: v for >=, v - 1 for >
    private ZabbixConditionState Lower(long lowest) => _from is { } from
        ? ZabbixConditionState.Bound(from, lowest, lower: true)
        : throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);

    private ZabbixConditionState Upper(long highest) => _till is { } till
        ? ZabbixConditionState.Bound(till, highest, lower: false)
        : throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);
}

/// <summary>
/// Represents a parameter that takes only a lower bound (<c>trigger.get</c>'s <c>min_severity</c>): <c>&gt;=</c> and
/// <c>&gt;</c>, and nothing else.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The field's type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032).")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
public sealed class ZabbixLowerBoundField<TRecord, TValue>
    where TValue : notnull
{
    private readonly ZabbixRangeBound _from;

    internal ZabbixLowerBoundField(string wire, bool inclusive) => _from = new(wire, inclusive, null);

    /// <summary>The field is at least <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator >=(ZabbixLowerBoundField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(ZabbixConditionState.Bound(field._from, ZabbixQueryValues.Whole(value).Ceiling, lower: true));
    }

    /// <summary>The field is above <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator >(ZabbixLowerBoundField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new(ZabbixConditionState.Bound(field._from, ZabbixQueryValues.Whole(value).Floor + 1, lower: true));
    }

    /// <summary>Unsupported: Zabbix takes only a lower bound for this parameter.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.LowerBoundOnly, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator <=(ZabbixLowerBoundField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);

    /// <inheritdoc cref="op_LessThanOrEqual"/>
    [Obsolete(ZabbixQueryMessages.LowerBoundOnly, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator <(ZabbixLowerBoundField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.LowerBoundOnly);
}

/// <summary>
/// Represents a list parameter: the record belongs to one of the values (<c>groupids</c>, <c>severities</c>,
/// <c>traceids</c>). Two conditions on one list intersect; no value left matches nothing, and the query makes no call.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The list's element type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); In is the named form of ==.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixListField<TRecord, TValue>
    where TValue : notnull
{
    private readonly string _wire;

    internal ZabbixListField(string wire) => _wire = wire;

    /// <summary>The record belongs to <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator ==(ZabbixListField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.In(value);
    }

    /// <summary>Unsupported: Zabbix's list parameters have no "not in".</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.ListNotIn, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixListField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.ListNotIn);

    /// <summary>The record belongs to one of <paramref name="values"/>.</summary>
    /// <param name="values">The values.</param>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> In(params TValue[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new(ZabbixConditionState.List(_wire, values));
    }

    /// <inheritdoc cref="In(TValue[])"/>
    public ZabbixCondition<TRecord> In(IEnumerable<TValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return In([.. values]);
    }
}

/// <summary>Represents a single-valued parameter (<c>source</c>, <c>object</c>, <c>history</c>): equality only.</summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
/// <typeparam name="TValue">The parameter's type.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032).")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a field is never compared.")]
public sealed class ZabbixValueField<TRecord, TValue>
    where TValue : notnull
{
    private readonly string _wire;

    internal ZabbixValueField(string wire) => _wire = wire;

    /// <summary>The parameter is <paramref name="value"/>.</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentException">The query sets the parameter to two different values.</exception>
    public static ZabbixCondition<TRecord> operator ==(ZabbixValueField<TRecord, TValue> field, TValue value)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(value);
        return new(ZabbixConditionState.Value(field._wire, value));
    }

    /// <summary>Unsupported: Zabbix takes one value for this parameter, and no "not equal".</summary>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.ValueNotEqual, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !=(ZabbixValueField<TRecord, TValue> field, TValue value) => throw new NotSupportedException(ZabbixQueryMessages.ValueNotEqual);
}

/// <summary>
/// Represents a flag Zabbix reads only as "on" (<c>with_items</c>, <c>monitored_hosts</c>): most test the parameter for
/// null, so <c>false</c> acts as <c>true</c>; the rest ignore <c>false</c>. So the flag is a condition by itself, and
/// <c>!</c> doesn't compile.
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The conversion is the flag's only use; ToCondition is its named form.")]
public sealed class ZabbixFlag<TRecord>
{
    private readonly string _wire;

    internal ZabbixFlag(string wire) => _wire = wire;

    /// <summary>The flag as a condition: the parameter sent as <c>true</c>.</summary>
    /// <param name="flag">The flag.</param>
    /// <returns>The condition.</returns>
    public static implicit operator ZabbixCondition<TRecord>(ZabbixFlag<TRecord> flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return flag.ToCondition();
    }

    /// <summary>Unsupported: Zabbix has no "without" for this flag.</summary>
    /// <param name="flag">The flag.</param>
    /// <returns>Never returns.</returns>
    [Obsolete(ZabbixQueryMessages.FlagNot, error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ZabbixCondition<TRecord> operator !(ZabbixFlag<TRecord> flag) => throw new NotSupportedException(ZabbixQueryMessages.FlagNot);

    /// <summary>The flag as a condition: the parameter sent as <c>true</c>.</summary>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> ToCondition() => new(ZabbixConditionState.Value(_wire, true));
}

/// <summary>A switch Zabbix reads both ways (<c>templated</c>, <c>acknowledged</c>, <c>suppressed</c>): on, or <c>!</c> off.</summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); Is is their named form.")]
[SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations", Justification = "Only the operators marked [Obsolete(error: true)] throw, and no code that compiles can call them.")]
[SuppressMessage("Design", "CA1046:Do not overload equality operator on reference types", Justification = "== builds a condition, as it does in LINQ; a switch is never compared.")]
public sealed class ZabbixSwitch<TRecord>
{
    private readonly string _wire;

    internal ZabbixSwitch(string wire) => _wire = wire;

    /// <summary>The switch on: the parameter sent as <c>true</c>.</summary>
    /// <param name="value">The switch.</param>
    /// <returns>The condition.</returns>
    public static implicit operator ZabbixCondition<TRecord>(ZabbixSwitch<TRecord> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(true);
    }

    /// <summary>The switch off: the parameter sent as <c>false</c>.</summary>
    /// <param name="value">The switch.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator !(ZabbixSwitch<TRecord> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(false);
    }

    /// <summary>The switch is <paramref name="on"/>.</summary>
    /// <param name="value">The switch.</param>
    /// <param name="on">Whether it is on.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator ==(ZabbixSwitch<TRecord> value, bool on)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(on);
    }

    /// <summary>The switch isn't <paramref name="on"/>.</summary>
    /// <param name="value">The switch.</param>
    /// <param name="on">Whether it is on.</param>
    /// <returns>The condition.</returns>
    public static ZabbixCondition<TRecord> operator !=(ZabbixSwitch<TRecord> value, bool on)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Is(!on);
    }

    /// <summary>The switch is <paramref name="on"/>: the parameter sent as it.</summary>
    /// <param name="on">Whether it is on.</param>
    /// <returns>The condition.</returns>
    public ZabbixCondition<TRecord> Is(bool on) => new(ZabbixConditionState.Value(_wire, on));
}

/// <summary>
/// Represents a get's tag filter (<c>tags</c> with <c>evaltype</c>; <c>problem_tags</c>, <c>service_tags</c>):
/// <c>h.Tags["env"] == "prod"</c>. It ORs as well as ANDs, in the two modes of Zabbix's tag filter (<c>CApiTagHelper</c>).
/// </summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
public sealed class ZabbixTagsField<TRecord>
{
    private readonly string _wire;
    private readonly string _evaluationWire;

    internal ZabbixTagsField(string wire, string evaluationWire) => (_wire, _evaluationWire) = (wire, evaluationWire);

    /// <summary>Gets the conditions on one tag, by its name.</summary>
    /// <param name="tag">The tag's name.</param>
    /// <returns>What the tag can be compared with.</returns>
    public ZabbixTagMatch<TRecord> this[string tag]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(tag);
            return new(_wire, _evaluationWire, tag);
        }
    }
}

/// <summary>Represents one tag of a get's tag filter, by name: what its value is, contains, or whether it exists.</summary>
/// <typeparam name="TRecord">The record the get returns.</typeparam>
[SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "The operators are C#'s query grammar (ADR 0032); Equal and NotEqual are their named forms.")]
[SuppressMessage("Performance", "CA1815:Override equals and operator equals on value types", Justification = "== builds a condition; a tag is never compared.")]
public readonly struct ZabbixTagMatch<TRecord>
{
    private readonly string _wire;
    private readonly string _evaluationWire;
    private readonly string _tag;

    internal ZabbixTagMatch(string wire, string evaluationWire, string tag) => (_wire, _evaluationWire, _tag) = (wire, evaluationWire, tag);

    /// <summary>The tag's value is <paramref name="value"/>.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixTagCondition<TRecord> operator ==(ZabbixTagMatch<TRecord> tag, string value) => tag.Equal(value);

    /// <summary>The tag's value isn't <paramref name="value"/>, or the record hasn't the tag.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public static ZabbixTagCondition<TRecord> operator !=(ZabbixTagMatch<TRecord> tag, string value) => tag.NotEqual(value);

    /// <summary>The tag's value is <paramref name="value"/>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public ZabbixTagCondition<TRecord> Equal(string value) => Make(ZabbixTagOperation.Equal, value);

    /// <summary>The tag's value isn't <paramref name="value"/>, or the record hasn't the tag.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The condition.</returns>
    public ZabbixTagCondition<TRecord> NotEqual(string value) => Make(ZabbixTagOperation.NotEqual, value);

    /// <summary>The tag's value contains <paramref name="value"/>, ignoring case.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty, which Zabbix reads as <see cref="Exists"/>.</exception>
    public ZabbixTagCondition<TRecord> Contains(string value) => Make(ZabbixTagOperation.Like, value);

    /// <summary>The tag's value doesn't contain <paramref name="value"/>, or the record hasn't the tag.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty, which Zabbix reads as <see cref="DoesNotExist"/>.</exception>
    public ZabbixTagCondition<TRecord> DoesNotContain(string value) => Make(ZabbixTagOperation.NotLike, value);

    /// <summary>The record has the tag, with any value.</summary>
    /// <returns>The condition.</returns>
    public ZabbixTagCondition<TRecord> Exists() => Make(ZabbixTagOperation.Exists, string.Empty);

    /// <summary>The record hasn't the tag.</summary>
    /// <returns>The condition.</returns>
    public ZabbixTagCondition<TRecord> DoesNotExist() => Make(ZabbixTagOperation.NotExists, string.Empty);

    /// <summary>Returns the tag's name.</summary>
    /// <returns>The name.</returns>
    public override string ToString() => _tag ?? string.Empty;

    private ZabbixTagCondition<TRecord> Make(ZabbixTagOperation operation, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (_tag is null) throw new InvalidOperationException("A default tag names no tag: take one from the Where view's indexer, h.Tags[\"name\"].");
        return new(ZabbixConditionState.Tag(_wire, _evaluationWire, _tag, operation, value));
    }
}
#pragma warning restore CS0660, CS0661
