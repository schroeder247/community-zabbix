// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

/// <summary>
/// <see cref="ZabbixClientOptions.Timeouts"/>: a dictionary that starts with the SDK's defaults and knows which of them
/// nobody has written since. Whether an entry is still the default is then a fact and not a guess from its value: a
/// caller who sets a method to the very value its default has made it the caller's.
/// </summary>
internal sealed class ZabbixSeededTimeouts : IDictionary<string, TimeSpan>
{
    private readonly Dictionary<string, TimeSpan> _entries;

    // The keys whose entry is the one the table started with.
    private readonly HashSet<string> _defaults;

    public ZabbixSeededTimeouts(IReadOnlyDictionary<string, TimeSpan> defaults)
    {
        _entries = new(defaults, StringComparer.OrdinalIgnoreCase);
        _defaults = new(defaults.Keys, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Makes this table the same as <paramref name="source"/>: its entries, and which of them are still the defaults.</summary>
    /// <param name="source">The table to copy.</param>
    public void CopyFrom(ZabbixSeededTimeouts source)
    {
        Clear();
        foreach ((string key, TimeSpan value) in source._entries) _entries.Add(key, value);
        _defaults.UnionWith(source._defaults);
    }

    /// <summary>Removes each entry still as the table started with it.</summary>
    public void RemoveDefaults()
    {
        foreach (string key in _defaults) _entries.Remove(key);
        _defaults.Clear();
    }

    public TimeSpan this[string key]
    {
        get => _entries[key];
        set
        {
            _entries[key] = value;
            _defaults.Remove(key);
        }
    }

    public ICollection<string> Keys => _entries.Keys;

    public ICollection<TimeSpan> Values => _entries.Values;

    public int Count => _entries.Count;

    public bool IsReadOnly => false;

    public void Add(string key, TimeSpan value)
    {
        _entries.Add(key, value);
        _defaults.Remove(key);
    }

    public void Add(KeyValuePair<string, TimeSpan> item) => Add(item.Key, item.Value);

    public void Clear()
    {
        _entries.Clear();
        _defaults.Clear();
    }

    public bool Contains(KeyValuePair<string, TimeSpan> item) => ((ICollection<KeyValuePair<string, TimeSpan>>)_entries).Contains(item);

    public bool ContainsKey(string key) => _entries.ContainsKey(key);

    public void CopyTo(KeyValuePair<string, TimeSpan>[] array, int arrayIndex) => ((ICollection<KeyValuePair<string, TimeSpan>>)_entries).CopyTo(array, arrayIndex);

    public IEnumerator<KeyValuePair<string, TimeSpan>> GetEnumerator() => _entries.GetEnumerator();

    public bool Remove(string key)
    {
        _defaults.Remove(key);
        return _entries.Remove(key);
    }

    public bool Remove(KeyValuePair<string, TimeSpan> item)
    {
        if (!((ICollection<KeyValuePair<string, TimeSpan>>)_entries).Remove(item)) return false;
        _defaults.Remove(item.Key);
        return true;
    }

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out TimeSpan value) => _entries.TryGetValue(key, out value);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
