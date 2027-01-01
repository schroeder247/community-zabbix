// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Text;

namespace Community.Zabbix;

/// <summary>
/// Represents the <c>filter</c> or <c>search</c> of a <c>.get</c>: the generated types name each field the API takes, and the
/// indexer sets a field they don't name, by its wire name. Only what is set is sent. A filter field set to an empty list is
/// refused before it's sent, because Zabbix 7.0 reads it as no condition and 7.4 and later as matching nothing.
/// </summary>
/// <example>
/// <code language="csharp">
/// var hosts = await zabbix.Hosts.ListAsync(q =>
/// {
///     q.Filter.Status = [ZabbixHostStatus.Enabled];
///     q.Search.VisibleName = "web";
///     q.Search["a_field_of_a_newer_zabbix"] = "value";
/// });
/// </code>
/// </example>
public abstract record ZabbixGetConditions : IReadOnlyDictionary<string, ZabbixFieldValue>
{
    private Dictionary<string, ZabbixFieldValue>? _fields;

    /// <summary>Initializes conditions with nothing set.</summary>
    protected ZabbixGetConditions()
    {
    }

    /// <summary>Initializes conditions with fields set by their wire names.</summary>
    /// <param name="fields">The wire names and values; none when <see langword="null"/>.</param>
    protected ZabbixGetConditions(IEnumerable<KeyValuePair<string, ZabbixFieldValue>>? fields)
    {
        if (fields is null) return;
        foreach (KeyValuePair<string, ZabbixFieldValue> field in fields) this[field.Key] = field.Value;
    }

    /// <summary>Initializes a copy of <paramref name="original"/>, for <c>with</c>.</summary>
    /// <param name="original">The conditions to copy.</param>
    protected ZabbixGetConditions(ZabbixGetConditions original)
    {
        ArgumentNullException.ThrowIfNull(original);
        _fields = original._fields is null ? null : new(original._fields, StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets or sets the condition on a field, by its wire name. A field a member types is set on that member too, so the
    /// member reads it; the condition is sent as written until the member is set after it, and then the member is sent.
    /// </summary>
    /// <param name="key">The field's wire name.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="KeyNotFoundException">Reading a field that isn't set.</exception>
    /// <exception cref="ArgumentException">Setting a field the server's filter skips (<see cref="IsSkippedByServer"/>).</exception>
    public ZabbixFieldValue this[string key]
    {
        get => TryGetValue(key, out ZabbixFieldValue value) ? value : throw new KeyNotFoundException($"No condition is set on the field '{key}'.");
        set
        {
            ArgumentNullException.ThrowIfNull(key);
            if (IsSkippedByServer(key))
                throw new ArgumentException($"Zabbix does not filter by '{key}': the server skips a filter on this field without an error and would return every object. Its text can only be searched: give the field in the search instead.", nameof(key));
            // the member first: setting it drops an earlier condition of its field, and this one is kept as written
            TrySetMember(key, value);
            (_fields ??= new(StringComparer.Ordinal))[key] = value;
        }
    }

    /// <summary>
    /// Refuses a filter with a field whose condition is an empty list, before it's sent. Zabbix 7.0 skips such a field and
    /// returns everything (<c>zbx_empty</c>, <c>CApiService.php</c> 7.0:1035-1039); 7.4 and 8.0 match nothing
    /// (<c>db.inc.php</c> 8.0:492-494). A lookup by a list that happens to be empty must not widen to the whole table on one
    /// version, so every version gets the same answer: this exception.
    /// </summary>
    /// <param name="filter">The filter to check.</param>
    /// <param name="paramName">The parameter the filter belongs to.</param>
    /// <exception cref="ArgumentException">A field's condition is an empty list.</exception>
    internal static void ThrowIfEmptyList(ZabbixGetConditions filter, string paramName)
    {
        ArgumentNullException.ThrowIfNull(filter);
        foreach ((string field, ZabbixFieldValue value) in filter)
        {
            if (value.Element is { ValueKind: System.Text.Json.JsonValueKind.Array } list && list.GetArrayLength() == 0)
                throw new ArgumentException($"The filter's field '{field}' is an empty list, which Zabbix 7.0 reads as no condition (everything) and 7.4 and later as matching nothing; leave the field unset instead.", paramName);
        }
    }

    /// <summary>
    /// Gets whether the server skips a condition on <paramref name="wireName"/> without an error. A filter does for a field
    /// whose column it can't compare, a text column such as a trigger's <c>comments</c> (<c>CApiService::dbFilter</c>,
    /// <c>DB::SUPPORTED_FILTER_TYPES</c>): the get then answers as if the condition wasn't given, with every object. The
    /// generated filter types name those fields, and the indexer refuses them.
    /// </summary>
    /// <param name="wireName">The field's wire name.</param>
    /// <returns><see langword="true"/> when a condition on the field is never applied; otherwise <see langword="false"/>.</returns>
    protected virtual bool IsSkippedByServer(string wireName) => false;

    /// <summary>Sets the member that types <paramref name="wireName"/> from its wire value, when there is one and the value is its type's.</summary>
    /// <param name="wireName">The field's wire name.</param>
    /// <param name="wireValue">The condition, as the wire writes it.</param>
    /// <returns>Whether a member took it; one that didn't (no member, or a value its type can't hold) leaves the member as it was.</returns>
    protected virtual bool TrySetMember(string wireName, ZabbixFieldValue wireValue) => false;

    /// <summary>Drops the condition set on <paramref name="wireName"/> by its wire name, so the member set after it is what's sent.</summary>
    /// <param name="wireName">The field's wire name.</param>
    protected void Forget(string wireName) => _fields?.Remove(wireName);

    /// <inheritdoc/>
    public int Count => Entries().Count();

    /// <inheritdoc/>
    public IEnumerable<string> Keys => Entries().Select(static entry => entry.Key);

    /// <inheritdoc/>
    public IEnumerable<ZabbixFieldValue> Values => Entries().Select(static entry => entry.Value);

    /// <inheritdoc/>
    public bool ContainsKey(string key) => TryGetValue(key, out _);

    /// <inheritdoc/>
    public bool TryGetValue(string key, out ZabbixFieldValue value)
    {
        foreach (KeyValuePair<string, ZabbixFieldValue> entry in Entries())
        {
            if (entry.Key == key)
            {
                value = entry.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, ZabbixFieldValue>> GetEnumerator() => Entries().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Gets whether <paramref name="other"/> sets the same fields to the same values.</summary>
    /// <param name="other">The conditions to compare with these.</param>
    /// <returns><see langword="true"/> when both send the same fields with the same values.</returns>
    public virtual bool Equals(ZabbixGetConditions? other) => other is not null && ZabbixValueEquality.DictionaryEqual<ZabbixFieldValue>(this, other);

    /// <inheritdoc/>
    public override int GetHashCode() => Count;

    /// <summary>Writes what is set, for the record's text form; an SNMP community prints as <c>***</c>, as a secret does.</summary>
    /// <param name="builder">Where to write it.</param>
    /// <returns>Whether anything was written.</returns>
    protected virtual bool PrintMembers(StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        bool more = false;
        foreach (KeyValuePair<string, ZabbixFieldValue> entry in Entries())
        {
            if (IsCommunity(entry.Key)) ZabbixRecordText.Secret(builder, ref more, entry.Key, set: true);
            else ZabbixRecordText.Member(builder, ref more, entry.Key, entry.Value);
        }
        return more;
    }

    // An SNMP community is a password in all but name: a condition on one prints as a secret does, set by its member or by
    // its wire name (the generator's ZabbixTypesEmitter.IsCommunity names the same fields).
    private static bool IsCommunity(string wireName) => wireName is "community" or "snmp_community";

    /// <summary>Gets the conditions the type's own members hold.</summary>
    /// <returns>Their wire names and values.</returns>
    protected abstract IEnumerable<KeyValuePair<string, ZabbixFieldValue>> MemberConditions();

    // A field still set by its wire name beside a member of that wire name was set after it (setting the member drops it):
    // it is the later word, a value the member's type can't hold.
    private IEnumerable<KeyValuePair<string, ZabbixFieldValue>> Entries()
    {
        foreach (KeyValuePair<string, ZabbixFieldValue> entry in MemberConditions())
        {
            if (_fields is null || !_fields.ContainsKey(entry.Key)) yield return entry;
        }
        if (_fields is null) yield break;
        foreach (KeyValuePair<string, ZabbixFieldValue> entry in _fields) yield return entry;
    }
}
