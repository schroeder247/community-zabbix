// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Community.Zabbix;

/// <summary>How a group of conditions joins: by one AND or by one OR (<c>searchByAny</c>), never both.</summary>
internal enum ZabbixGlue
{
    None,
    All,
    Any,
}

/// <summary>What a search sends: plain (<c>*text*</c>), <c>startSearch</c> (<c>text*</c>), or a wildcard pattern.</summary>
internal enum ZabbixSearchKind
{
    Contains,
    StartsWith,
    Like,
}

/// <summary>Zabbix's tag operators (<c>TAG_OPERATOR_*</c>), as the wire numbers them.</summary>
internal enum ZabbixTagOperation
{
    Like = 0,
    Equal = 1,
    NotLike = 2,
    NotEqual = 3,
    Exists = 4,
    NotExists = 5,
}

/// <summary>One bound parameter of a range: its wire name, whether the server compares it inclusively, and its pair.</summary>
internal readonly record struct ZabbixRangeBound(string Wire, bool Inclusive, (string From, string Till)? Pair);

/// <summary>One tag condition, as the wire's <c>tags</c> list writes it.</summary>
internal readonly record struct ZabbixTagTerm(string Tag, int Operator, string Value);

/// <summary>One search pattern: its field, its kind and its text.</summary>
internal readonly record struct ZabbixSearchTerm(string Field, ZabbixSearchKind Kind, string Text);

/// <summary>
/// What a condition sends, before it's lowered to one get: the filter and search, the get's own parameters and its tag
/// filters, with how each group joins. Immutable: every operation returns a new state.
/// </summary>
internal sealed class ZabbixConditionState
{
    private ZabbixConditionState()
    {
    }

    /// <summary>Gets the filter: each field's values, one IN per field.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<object>> Filter { get; private init; } = ReadOnlyDictionary<string, IReadOnlySet<object>>.Empty;

    /// <summary>Gets how the filter's fields join.</summary>
    public ZabbixGlue FilterGlue { get; private init; }

    /// <summary>Gets the search patterns.</summary>
    public IReadOnlyList<ZabbixSearchTerm> Search { get; private init; } = [];

    /// <summary>Gets how the search patterns join.</summary>
    public ZabbixGlue SearchGlue { get; private init; }

    /// <summary>Gets whether every search pattern is negated (<c>excludeSearch</c>).</summary>
    public bool Excluded { get; private init; }

    /// <summary>Gets whether no record can match: an IN over no values, or an AND of two that share none.</summary>
    public bool Unsatisfiable { get; private init; }

    /// <summary>Gets the single-valued parameters, flags and switches.</summary>
    public IReadOnlyDictionary<string, object> Values { get; private init; } = new Dictionary<string, object>();

    /// <summary>Gets the list parameters: each one's values.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<object>> Lists { get; private init; } = ReadOnlyDictionary<string, IReadOnlySet<object>>.Empty;

    /// <summary>Gets the range bounds: each bound parameter's tightest whole value, as the field compares it.</summary>
    public IReadOnlyDictionary<string, (ZabbixRangeBound Bound, long Whole, bool Lower)> Bounds { get; private init; } = new Dictionary<string, (ZabbixRangeBound, long, bool)>();

    /// <summary>Gets the tag filters, by their wire parameter.</summary>
    public IReadOnlyDictionary<string, ZabbixTagGroup> Tags { get; private init; } = new Dictionary<string, ZabbixTagGroup>();

    // ----- building ------------------------------------------------------------------------------------------

    public static ZabbixConditionState In<TValue>(string field, IReadOnlyList<TValue> values)
        where TValue : notnull
    {
        // Zabbix 7.0 skips an empty value (zbx_empty in dbFilter), so "" would match every record there; 7.4 and 8.0
        // compare it. One answer on every version: refuse it.
        if (values.Any(static value => value is string { Length: 0 }))
            throw new ArgumentException($"Zabbix 7.0 ignores an empty text in a filter, so '{field} == \"\"' would match every record there.", nameof(values));
        var set = new HashSet<object>();
        foreach (TValue value in values) set.Add(value);
        return new()
        {
            Filter = new Dictionary<string, IReadOnlySet<object>>(StringComparer.Ordinal) { [field] = set },
            Unsatisfiable = set.Count == 0,
        };
    }

    public static ZabbixConditionState Match(string field, ZabbixSearchKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new() { Search = [new(field, kind, text)] };
    }

    public static ZabbixConditionState Value(string wire, object value)
        => new() { Values = new Dictionary<string, object>(StringComparer.Ordinal) { [wire] = value } };

    public static ZabbixConditionState List<TValue>(string wire, IReadOnlyList<TValue> values)
        where TValue : notnull
    {
        var set = new HashSet<object>();
        foreach (TValue value in values) set.Add(value);
        return new()
        {
            Lists = new Dictionary<string, IReadOnlySet<object>>(StringComparer.Ordinal) { [wire] = set },
            Unsatisfiable = set.Count == 0,
        };
    }

    /// <summary>A bound: the lowest (or highest) whole value the field may hold.</summary>
    public static ZabbixConditionState Bound(ZabbixRangeBound bound, long whole, bool lower)
        => new() { Bounds = new Dictionary<string, (ZabbixRangeBound, long, bool)>(StringComparer.Ordinal) { [bound.Wire] = (bound, whole, lower) } };

    public static ZabbixConditionState Tag(string wire, string evaluationWire, string tag, ZabbixTagOperation operation, string value)
    {
        // CApiTagHelper turns a contains of "" into exists: say what is sent
        if (operation is ZabbixTagOperation.Like or ZabbixTagOperation.NotLike && value.Length == 0)
            throw new ArgumentException("Zabbix reads an empty Contains as Exists() and an empty DoesNotContain as DoesNotExist(): call those instead.", nameof(value));
        var group = new ZabbixTagGroup(wire, evaluationWire, [new(tag, (int)operation, value)], ZabbixGlue.None);
        return new() { Tags = new Dictionary<string, ZabbixTagGroup>(StringComparer.Ordinal) { [wire] = group } };
    }

    // ----- combining -----------------------------------------------------------------------------------------

    public static ZabbixConditionState OrFilters(ZabbixConditionState left, ZabbixConditionState right)
    {
        if (left.Unsatisfiable) return right;
        if (right.Unsatisfiable) return left;
        Dictionary<string, HashSet<object>> merged = Copy(left.Filter);
        foreach ((string field, IReadOnlySet<object> values) in right.Filter)
        {
            if (merged.TryGetValue(field, out HashSet<object>? existing)) existing.UnionWith(values);
            else merged[field] = [.. values];
        }
        // one field ORed with itself is one IN; two fields need searchByAny, and so does an OR of two groups that AND
        if ((left.Filter.Count > 1 && left.FilterGlue == ZabbixGlue.All) || (right.Filter.Count > 1 && right.FilterGlue == ZabbixGlue.All))
            throw OneGlue("filter");
        return new() { Filter = Frozen(merged), FilterGlue = merged.Count > 1 ? ZabbixGlue.Any : ZabbixGlue.None };
    }

    public static ZabbixConditionState OrSearches(ZabbixConditionState left, ZabbixConditionState right)
    {
        if (left.Excluded != right.Excluded)
            throw new ArgumentException("Zabbix negates every search of a get or none (excludeSearch): '!a || b' can't be sent.");
        Require(left.SearchGlue, ZabbixGlue.Any, "search");
        Require(right.SearchGlue, ZabbixGlue.Any, "search");
        return new() { Search = [.. left.Search, .. right.Search], SearchGlue = ZabbixGlue.Any, Excluded = left.Excluded };
    }

    // NOT applies to each pattern, so De Morgan flips the glue: !(a || b) is !a && !b
    public static ZabbixConditionState Not(ZabbixConditionState search) => new()
    {
        Search = search.Search,
        Excluded = !search.Excluded,
        SearchGlue = search.SearchGlue switch { ZabbixGlue.Any => ZabbixGlue.All, ZabbixGlue.All => ZabbixGlue.Any, _ => ZabbixGlue.None },
    };

    public static ZabbixConditionState JoinTags(ZabbixConditionState left, ZabbixConditionState right, bool any)
    {
        // two tag filters of one get (tags and inheritedTags; an APM get's resource_attributes and span_attributes) are
        // ANDed as Zabbix ANDs them, and can't be ORed
        if (left.Tags.Count != 1 || right.Tags.Count != 1 || left.Tags.Keys.Single() != right.Tags.Keys.Single())
        {
            if (!any) return And(left, right);
            throw new ArgumentException($"'{string.Join("', '", left.Tags.Keys.Union(right.Tags.Keys))}' are separate tag filters, which Zabbix ANDs: they can't be joined with '||'.");
        }
        ZabbixTagGroup joined = ZabbixTagGroup.Join(left.Tags.Values.Single(), right.Tags.Values.Single(), any ? ZabbixGlue.Any : ZabbixGlue.All);
        return new() { Tags = new Dictionary<string, ZabbixTagGroup>(StringComparer.Ordinal) { [joined.Wire] = joined } };
    }

    public static ZabbixConditionState And(ZabbixConditionState left, ZabbixConditionState right)
    {
        bool unsatisfiable = left.Unsatisfiable || right.Unsatisfiable;

        // filter: an AND of the two groups, one field's values intersecting
        IReadOnlyDictionary<string, IReadOnlySet<object>> filter;
        ZabbixGlue filterGlue;
        if (left.Filter.Count == 0 || right.Filter.Count == 0)
        {
            (filter, filterGlue) = left.Filter.Count == 0 ? (right.Filter, right.FilterGlue) : (left.Filter, left.FilterGlue);
        }
        else
        {
            Require(left.FilterGlue, ZabbixGlue.All, "filter");
            Require(right.FilterGlue, ZabbixGlue.All, "filter");
            Dictionary<string, HashSet<object>> merged = Copy(left.Filter);
            foreach ((string field, IReadOnlySet<object> added) in right.Filter)
            {
                if (merged.TryGetValue(field, out HashSet<object>? existing)) existing.IntersectWith(added);
                else merged[field] = [.. added];
                unsatisfiable |= merged[field].Count == 0;
            }
            (filter, filterGlue) = (Frozen(merged), merged.Count > 1 ? ZabbixGlue.All : ZabbixGlue.None);
        }

        // search: an AND of the two groups; patterns on one field are an array Zabbix joins with the same glue
        IReadOnlyList<ZabbixSearchTerm> search;
        ZabbixGlue searchGlue;
        bool excluded;
        if (left.Search.Count == 0 || right.Search.Count == 0)
        {
            ZabbixConditionState only = left.Search.Count == 0 ? right : left;
            (search, searchGlue, excluded) = (only.Search, only.SearchGlue, only.Excluded);
        }
        else
        {
            if (left.Excluded != right.Excluded)
                throw new ArgumentException("Zabbix negates every search of a get or none (excludeSearch): 'a && !b' can't be sent.");
            Require(left.SearchGlue, ZabbixGlue.All, "search");
            Require(right.SearchGlue, ZabbixGlue.All, "search");
            (search, searchGlue, excluded) = ([.. left.Search, .. right.Search], ZabbixGlue.All, left.Excluded);
        }

        // the get's own parameters: one value each, lists intersecting, the tighter bound
        var values = new Dictionary<string, object>(left.Values, StringComparer.Ordinal);
        foreach ((string wire, object value) in right.Values)
        {
            if (values.TryGetValue(wire, out object? had) && !Equals(had, value))
                throw new ArgumentException($"'{wire}' takes one value, and this query sets it to {Text(had)} and to {Text(value)}.");
            values[wire] = value;
        }
        Dictionary<string, HashSet<object>> lists = Copy(left.Lists);
        foreach ((string wire, IReadOnlySet<object> set) in right.Lists)
        {
            if (lists.TryGetValue(wire, out HashSet<object>? had)) had.IntersectWith(set);
            else lists[wire] = [.. set];
            unsatisfiable |= lists[wire].Count == 0;
        }
        var bounds = new Dictionary<string, (ZabbixRangeBound Bound, long Whole, bool Lower)>(left.Bounds, StringComparer.Ordinal);
        foreach ((string wire, (ZabbixRangeBound Bound, long Whole, bool Lower) bound) in right.Bounds)
        {
            // two lower bounds: the higher wins; two upper: the lower
            if (!bounds.TryGetValue(wire, out var had) || (bound.Lower ? bound.Whole > had.Whole : bound.Whole < had.Whole)) bounds[wire] = bound;
        }

        var tags = new Dictionary<string, ZabbixTagGroup>(left.Tags, StringComparer.Ordinal);
        foreach ((string wire, ZabbixTagGroup group) in right.Tags)
            tags[wire] = tags.TryGetValue(wire, out ZabbixTagGroup? had) ? ZabbixTagGroup.Join(had, group, ZabbixGlue.All) : group;

        return new()
        {
            Filter = filter,
            FilterGlue = filterGlue,
            Search = search,
            SearchGlue = searchGlue,
            Excluded = excluded,
            Unsatisfiable = unsatisfiable,
            Values = values,
            Lists = Frozen(lists),
            Bounds = bounds,
            Tags = tags,
        };
    }

    /// <summary>Whether no record can match: an empty list or IN, or a range whose lower bound is above its upper one.</summary>
    public bool Empty => Unsatisfiable || Bounds.Values.Any(b => b.Bound.Pair is { } pair && b.Lower
        && Bounds.TryGetValue(pair.Till, out var till) && b.Whole > till.Whole);

    /// <summary>The condition, as the parts it sends, for a debugger and a message.</summary>
    /// <returns>The parts, one per line.</returns>
    public override string ToString()
    {
        var text = new StringBuilder();
        foreach ((string field, IReadOnlySet<object> values) in Filter) text.Append("filter ").Append(field).Append(" in [").AppendJoin(", ", values.Select(Text)).Append("]\n");
        foreach (ZabbixSearchTerm term in Search) text.Append(Excluded ? "not " : string.Empty).Append("search ").Append(term.Field).Append(' ').Append(term.Kind).Append(" '").Append(term.Text).Append("'\n");
        foreach ((string wire, object value) in Values) text.Append(wire).Append(" = ").Append(Text(value)).Append('\n');
        foreach ((string wire, IReadOnlySet<object> values) in Lists) text.Append(wire).Append(" in [").AppendJoin(", ", values.Select(Text)).Append("]\n");
        foreach ((string wire, (ZabbixRangeBound _, long whole, bool lower)) in Bounds) text.Append(wire).Append(lower ? " >= " : " <= ").Append(whole).Append('\n');
        foreach (ZabbixTagGroup group in Tags.Values) text.Append(group.Wire).Append(' ').Append(group.Glue == ZabbixGlue.Any ? "any of " : "all of ").Append(group.Items.Count).Append(" tag conditions\n");
        return text.ToString().TrimEnd('\n');
    }

    internal static string Text(object value) => value switch
    {
        string text => "'" + text + "'",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private static ArgumentException OneGlue(string group)
        => new($"Zabbix joins a get's {group} with one AND or one OR (searchByAny), not both: '(a || b) && c' over the {group} can't be sent.");

    private static void Require(ZabbixGlue actual, ZabbixGlue wanted, string group)
    {
        if (actual != ZabbixGlue.None && actual != wanted) throw OneGlue(group);
    }

    private static Dictionary<string, HashSet<object>> Copy(IReadOnlyDictionary<string, IReadOnlySet<object>> source)
    {
        var copy = new Dictionary<string, HashSet<object>>(StringComparer.Ordinal);
        foreach ((string key, IReadOnlySet<object> values) in source) copy[key] = [.. values];
        return copy;
    }

    private static Dictionary<string, IReadOnlySet<object>> Frozen(Dictionary<string, HashSet<object>> source)
    {
        var frozen = new Dictionary<string, IReadOnlySet<object>>(StringComparer.Ordinal);
        foreach ((string key, HashSet<object> values) in source) frozen[key] = values;
        return frozen;
    }
}

/// <summary>
/// One tag filter (<c>tags</c> with its <c>evaltype</c>), in the shapes <c>CApiTagHelper::getTagCondition</c> builds.
/// evaltype 0 (And/Or): names AND; within a name, conditions OR, except a name's negatives, which AND among themselves.
/// evaltype 2 (Or): everything ORs, but one name's negatives still AND. Exists overrides every other condition on its name.
/// <see cref="ZabbixGlue.Any"/> here is evaltype Or; <see cref="ZabbixGlue.All"/>, And/Or with an AND in it.
/// </summary>
internal sealed record ZabbixTagGroup(string Wire, string EvaluationWire, IReadOnlyList<ZabbixTagTerm> Items, ZabbixGlue Glue)
{
    private static bool Negative(int operation) => operation is (int)ZabbixTagOperation.NotLike or (int)ZabbixTagOperation.NotEqual or (int)ZabbixTagOperation.NotExists;

    /// <summary>The evaltype the group sends: 2 (Or) when it ORs different names, else 0 (And/Or).</summary>
    public int Evaluation => Glue == ZabbixGlue.Any ? 2 : 0;

    public static ZabbixTagGroup Join(ZabbixTagGroup left, ZabbixTagGroup right, ZabbixGlue glue)
    {
        if (left.Wire != right.Wire) throw new ArgumentException($"'{left.Wire}' and '{right.Wire}' are two tag filters, which Zabbix ANDs: use '&&'.");
        List<ZabbixTagTerm> items = [.. left.Items, .. right.Items];
        if (items.Where(static i => i.Operator == (int)ZabbixTagOperation.Exists).Any(e => items.Any(i => i.Tag == e.Tag && i.Operator != (int)ZabbixTagOperation.Exists)))
            throw new ArgumentException("Zabbix lets Exists() override every other condition on the same tag: drop one of them.");
        if (glue == ZabbixGlue.Any)
        {
            if (items.Any(static i => Negative(i.Operator)) || left.Glue == ZabbixGlue.All || right.Glue == ZabbixGlue.All)
                throw new ArgumentException("Zabbix's tag filter ORs only what a tag has or matches: '||' with '!=', DoesNotContain, DoesNotExist or an '&&' inside can't be sent.");
            bool oneTag = items.Select(static i => i.Tag).Distinct(StringComparer.Ordinal).Count() == 1;
            return new(left.Wire, left.EvaluationWire, items, oneTag ? ZabbixGlue.None : ZabbixGlue.Any);
        }
        if (left.Glue == ZabbixGlue.Any || right.Glue == ZabbixGlue.Any)
            throw new ArgumentException("Zabbix's tag filter is And/Or or Or for the whole get: '(a || b) && c' over different tags can't be sent.");
        foreach (string tag in left.Items.Select(static i => i.Tag).Intersect(right.Items.Select(static i => i.Tag), StringComparer.Ordinal))
        {
            bool positive = items.Any(i => i.Tag == tag && !Negative(i.Operator));
            bool mixedAbsence = items.Any(i => i.Tag == tag && i.Operator == (int)ZabbixTagOperation.NotExists) && items.Any(i => i.Tag == tag && i.Operator != (int)ZabbixTagOperation.NotExists);
            if (positive || mixedAbsence)
                throw new ArgumentException($"Zabbix ORs what one tag has or matches: '{tag}' can't be ANDed with itself, except '!=' and DoesNotContain with each other.");
        }
        return new(left.Wire, left.EvaluationWire, items, ZabbixGlue.All);
    }
}

/// <summary>A condition lowered to one get: the grammar's fields, and the get's own parameters for its record to take.</summary>
internal sealed record ZabbixLoweredQuery(
    IReadOnlyDictionary<string, ZabbixFieldValue> Filter,
    IReadOnlyDictionary<string, ZabbixFieldValue> Search,
    bool? SearchByAny,
    bool? StartSearch,
    bool? ExcludeSearch,
    bool? SearchWildcardsEnabled,
    ZabbixQueryParameters Parameters)
{
    /// <summary>Gets the filter's values as the query states them, when its fields AND; none when they OR.</summary>
    private IReadOnlyDictionary<string, IReadOnlySet<object>> Anded { get; init; } = ReadOnlyDictionary<string, IReadOnlySet<object>>.Empty;

    /// <summary>
    /// The ids a filter field holds, for the get's own list of them (<c>hostids</c>); null when the query doesn't filter by
    /// the field, or ORs it with another, which only the filter can state.
    /// </summary>
    /// <typeparam name="T">The object's id type.</typeparam>
    /// <param name="wire">The filter field (<c>hostid</c>).</param>
    public IReadOnlyList<T>? Ids<T>(string wire) => Anded.TryGetValue(wire, out IReadOnlySet<object>? values) ? [.. values.Cast<T>()] : null;

    /// <summary>A query with no condition.</summary>
    public static ZabbixLoweredQuery None { get; } = new(ReadOnlyDictionary<string, ZabbixFieldValue>.Empty, ReadOnlyDictionary<string, ZabbixFieldValue>.Empty, null, null, null, null, ZabbixQueryParameters.None);

    /// <summary>
    /// Lowers a condition to one get's grammar: the checks that need the whole condition, then the flags.
    /// </summary>
    /// <returns>The get's parts; <see langword="null"/> when no record can match, and no call should be made.</returns>
    /// <exception cref="ArgumentException">The condition can't be sent as one get.</exception>
    public static ZabbixLoweredQuery? Lower(ZabbixConditionState c)
    {
        // searchByAny is one flag for both groups: each group of two or more must want the same glue
        bool filterAny = c.Filter.Count > 1 && c.FilterGlue == ZabbixGlue.Any;
        bool filterAll = c.Filter.Count > 1 && c.FilterGlue != ZabbixGlue.Any;
        bool searchAny = c.Search.Count > 1 && c.SearchGlue == ZabbixGlue.Any;
        bool searchAll = c.Search.Count > 1 && c.SearchGlue != ZabbixGlue.Any;
        if ((filterAny && searchAll) || (filterAll && searchAny))
            throw new ArgumentException("Zabbix ORs both the filter and the search, or neither (searchByAny is one flag): an OR over one beside an AND over the other can't be sent.");
        var evaluations = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (ZabbixTagGroup group in c.Tags.Values)
        {
            if (evaluations.TryGetValue(group.EvaluationWire, out int had) && had != group.Evaluation)
                throw new ArgumentException($"'{group.EvaluationWire}' joins every tag filter of the get, and these need both And/Or and Or.");
            evaluations[group.EvaluationWire] = group.Evaluation;
        }
        if (c.Empty) return null;

        // one search mode per get: plain contains, startSearch, or wildcards, which can state the other two
        ZabbixSearchKind[] kinds = [.. c.Search.Select(static s => s.Kind).Distinct()];
        bool wildcards = kinds.Length > 1 || kinds is [ZabbixSearchKind.Like];
        var search = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal);
        foreach (IGrouping<string, ZabbixSearchTerm> field in c.Search.GroupBy(static s => s.Field, StringComparer.Ordinal))
        {
            string[] patterns = [.. field.Select(s => Pattern(s, wildcards))];
            search[field.Key] = patterns is [string one] ? one : patterns;
        }
        var filter = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal);
        foreach ((string field, IReadOnlySet<object> values) in c.Filter)
            filter[field] = ZabbixFieldValue.FromElements([.. values.Select(ZabbixQueryValues.Element)]);
        var bounds = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach ((string wire, (ZabbixRangeBound bound, long whole, bool lower)) in c.Bounds)
            bounds[wire] = bound.Inclusive ? whole : lower ? whole - 1 : whole + 1;

        return new(
            filter,
            search,
            filterAny || searchAny ? true : null,
            !wildcards && kinds is [ZabbixSearchKind.StartsWith] ? true : null,
            c.Excluded && c.Search.Count > 0 ? true : null,
            wildcards ? true : null,
            new(c.Values, c.Lists, bounds, c.Tags, evaluations))
        {
            Anded = filterAny ? ReadOnlyDictionary<string, IReadOnlySet<object>>.Empty : c.Filter,
        };
    }

    private static string Pattern(ZabbixSearchTerm term, bool wildcards)
    {
        if (!wildcards || term.Kind == ZabbixSearchKind.Like) return term.Text;
        if (term.Text.Contains('*', StringComparison.Ordinal))
            throw new ArgumentException($"'{term.Text}' holds '*', which this get must send as a wildcard (it mixes Contains, StartsWith and Like), and Zabbix has no escape for it.");
        return term.Kind == ZabbixSearchKind.Contains ? "*" + term.Text + "*" : term.Text + "*";
    }
}

/// <summary>
/// The get's own parameters a query sets, for the generated code that puts each in its typed member of the get's record.
/// </summary>
internal sealed class ZabbixQueryParameters
{
    private readonly IReadOnlyDictionary<string, object> _values;
    private readonly IReadOnlyDictionary<string, IReadOnlySet<object>> _lists;
    private readonly IReadOnlyDictionary<string, long> _bounds;
    private readonly IReadOnlyDictionary<string, ZabbixTagGroup> _tags;
    private readonly IReadOnlyDictionary<string, int> _evaluations;

    internal ZabbixQueryParameters(IReadOnlyDictionary<string, object> values, IReadOnlyDictionary<string, IReadOnlySet<object>> lists,
        IReadOnlyDictionary<string, long> bounds, IReadOnlyDictionary<string, ZabbixTagGroup> tags, IReadOnlyDictionary<string, int> evaluations)
        => (_values, _lists, _bounds, _tags, _evaluations) = (values, lists, bounds, tags, evaluations);

    /// <summary>No parameter set.</summary>
    public static ZabbixQueryParameters None { get; } = new(
        ReadOnlyDictionary<string, object>.Empty, ReadOnlyDictionary<string, IReadOnlySet<object>>.Empty, ReadOnlyDictionary<string, long>.Empty,
        ReadOnlyDictionary<string, ZabbixTagGroup>.Empty, ReadOnlyDictionary<string, int>.Empty);

    /// <summary>Gets the wire names of every parameter set, for a test.</summary>
    public IEnumerable<string> Wires => _values.Keys.Concat(_lists.Keys).Concat(_bounds.Keys).Concat(_tags.Keys).Concat(_evaluations.Keys);

    /// <summary>A single value, flag or switch; null when unset.</summary>
    public object? Value(string wire) => _values.TryGetValue(wire, out object? value) ? value : null;

    /// <summary>A list parameter's values; null when unset.</summary>
    public IReadOnlyList<T>? List<T>(string wire) => _lists.TryGetValue(wire, out IReadOnlySet<object>? values) ? [.. values.Cast<T>()] : null;

    /// <summary>A bound parameter, as the server compares it; null when unset.</summary>
    public long? Bound(string wire) => _bounds.TryGetValue(wire, out long bound) ? bound : null;

    /// <summary>A tag filter's conditions; null when unset.</summary>
    public IReadOnlyList<ZabbixTagTerm>? Tags(string wire) => _tags.TryGetValue(wire, out ZabbixTagGroup? group) ? group.Items : null;

    /// <summary>The evaltype of a get's tag filters; null when none is set.</summary>
    public int? Evaluation(string wire) => _evaluations.TryGetValue(wire, out int evaluation) ? evaluation : null;

    /// <summary>Whole seconds as the time they are.</summary>
    public static DateTimeOffset Time(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds);
}

/// <summary>A value a query holds, as the wire and the server's comparisons see it.</summary>
internal static class ZabbixQueryValues
{
    /// <summary>A filter value as its wire form: an id or a number as text, an enum as its number, a time as seconds.</summary>
    public static JsonElement Element(object value) => (value switch
    {
        string text => (ZabbixFieldValue)text,
        ulong id => (ZabbixFieldValue)id,
        IZabbixId id => (ZabbixFieldValue)id.Value,
        bool flag => (ZabbixFieldValue)(flag ? 1L : 0L),
        Enum member => (ZabbixFieldValue)Convert.ToInt64(member, CultureInfo.InvariantCulture),
        int or long or short or byte or uint or ushort or sbyte => (ZabbixFieldValue)Convert.ToInt64(value, CultureInfo.InvariantCulture),
        double number => (ZabbixFieldValue)number.ToString("R", CultureInfo.InvariantCulture),
        DateTimeOffset time => (ZabbixFieldValue)time.ToUnixTimeSeconds(),
        TimeOnly time => (ZabbixFieldValue)(time.Ticks / TimeSpan.TicksPerSecond),
        Version version => (ZabbixFieldValue)((long)version.Major * 10000 + Math.Max(version.Minor, 0) * 100 + Math.Max(version.Build, 0)),
        _ => (ZabbixFieldValue)(value.ToString() ?? string.Empty),
    }).Element;

    /// <summary>A bound's value as the whole units the server compares (seconds, ids), rounded down and up.</summary>
    public static (long Floor, long Ceiling) Whole<TValue>(TValue value)
        where TValue : notnull
    {
        switch (value)
        {
            case DateTimeOffset time:
                {
                    long ticks = time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
                    long floor = Math.DivRem(ticks, TimeSpan.TicksPerSecond, out long rest);
                    if (rest < 0)
                    {
                        floor--;
                        rest += TimeSpan.TicksPerSecond;
                    }
                    return (floor, rest == 0 ? floor : floor + 1);
                }
            case TimeSpan span:
                {
                    long floor = Math.DivRem(span.Ticks, TimeSpan.TicksPerSecond, out long rest);
                    if (rest < 0)
                    {
                        floor--;
                        rest += TimeSpan.TicksPerSecond;
                    }
                    return (floor, rest == 0 ? floor : floor + 1);
                }
            case IZabbixId typed:
                return Whole(typed.Value);
            case ulong id:
                return id > long.MaxValue ? throw new ArgumentOutOfRangeException(nameof(value), id, "Above the largest id Zabbix stores.") : ((long)id, (long)id);
            case Enum member:
                {
                    long number = Convert.ToInt64(member, CultureInfo.InvariantCulture);
                    return (number, number);
                }
            case int or long or short or byte or uint or ushort or sbyte:
                {
                    long number = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                    return (number, number);
                }
            default:
                throw new NotSupportedException($"A range over {typeof(TValue).Name} isn't one the query knows.");
        }
    }
}
