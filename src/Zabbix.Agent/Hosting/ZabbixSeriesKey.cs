// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.Hosting;

/// <summary>
/// One series of an instrument: its key parameters, the text of its tags' values in the instrument's order. Two
/// measurements whose tags make the same parameters are one series, since they make one key.
/// </summary>
internal sealed class ZabbixSeriesKey
{
    /// <summary>A series of these parameters.</summary>
    /// <param name="parameters">The key's parameters, in order.</param>
    public ZabbixSeriesKey(string[] parameters)
    {
        Parameters = parameters;
        var hash = new HashCode();
        foreach (string parameter in parameters) hash.Add(string.GetHashCode(parameter.AsSpan(), StringComparison.Ordinal));
        Hash = hash.ToHashCode();
    }

    /// <summary>The key's parameters, in order.</summary>
    public string[] Parameters { get; }

    /// <summary>The hash <see cref="ZabbixSeriesKeyComparer"/> gives the parameters, the same for a measurement's tags.</summary>
    public int Hash { get; }

    /// <summary>The series a measurement's tags make: their names and values' text, in key order.</summary>
    /// <param name="tags">The measurement's tags in the instrument's order.</param>
    /// <param name="names">The tag each parameter is the value of.</param>
    /// <param name="outside">Whether a tag came after the instrument's order, which doesn't name it.</param>
    /// <returns>The series' key.</returns>
    public static ZabbixSeriesKey From(ZabbixTagParameters tags, out string[] names, out bool outside)
    {
        var parameters = new List<string>();
        var named = new List<string>();
        outside = false;
        Span<char> scratch = stackalloc char[64];
        foreach (ZabbixTagParameters.Parameter parameter in tags)
        {
            ReadOnlySpan<char> text = ZabbixMeterNaming.Text(parameter.Value, scratch, out string? allocated);
            parameters.Add(allocated ?? text.ToString());
            named.Add(parameter.Name);
            outside |= parameter.Outside;
        }
        names = [.. named];
        return new ZabbixSeriesKey([.. parameters]);
    }
}

/// <summary>
/// Compares series by their parameters, ordinally, and compares a measurement's tags with a series without making its
/// parameters, so a measurement of a known series costs no allocation: the series map's alternate lookup formats each tag's
/// value into a buffer on the stack.
/// </summary>
internal sealed class ZabbixSeriesKeyComparer : IEqualityComparer<ZabbixSeriesKey>, IAlternateEqualityComparer<ZabbixTagParameters, ZabbixSeriesKey>
{
    /// <summary>The one comparer.</summary>
    public static ZabbixSeriesKeyComparer Instance { get; } = new();

    /// <inheritdoc/>
    public bool Equals(ZabbixSeriesKey? x, ZabbixSeriesKey? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x is null || y is null || x.Hash != y.Hash || x.Parameters.Length != y.Parameters.Length) return false;
        for (int i = 0; i < x.Parameters.Length; i++)
            if (!string.Equals(x.Parameters[i], y.Parameters[i], StringComparison.Ordinal)) return false;
        return true;
    }

    /// <inheritdoc/>
    public int GetHashCode(ZabbixSeriesKey obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return obj.Hash;
    }

    /// <inheritdoc/>
    public bool Equals(ZabbixTagParameters alternate, ZabbixSeriesKey other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Span<char> scratch = stackalloc char[64];
        int i = 0;
        foreach (ZabbixTagParameters.Parameter parameter in alternate)
        {
            if (i >= other.Parameters.Length) return false;
            ReadOnlySpan<char> text = ZabbixMeterNaming.Text(parameter.Value, scratch, out _);
            if (!text.SequenceEqual(other.Parameters[i])) return false;
            i++;
        }
        return i == other.Parameters.Length;
    }

    /// <inheritdoc/>
    public int GetHashCode(ZabbixTagParameters alternate)
    {
        var hash = new HashCode();
        Span<char> scratch = stackalloc char[64];
        foreach (ZabbixTagParameters.Parameter parameter in alternate)
            hash.Add(string.GetHashCode(ZabbixMeterNaming.Text(parameter.Value, scratch, out _), StringComparison.Ordinal));
        return hash.ToHashCode();
    }

    /// <inheritdoc/>
    public ZabbixSeriesKey Create(ZabbixTagParameters alternate) => ZabbixSeriesKey.From(alternate, out _, out _);
}

/// <summary>
/// A measurement's tags as an instrument's key parameters, read in order without allocating: with an order, each tag it names
/// (<see langword="null"/> when the measurement doesn't carry it), then the tags it doesn't name, sorted by name; without one,
/// every tag, sorted by name. A name the measurement repeats counts once, with its first value.
/// </summary>
internal readonly ref struct ZabbixTagParameters
{
    private readonly ReadOnlySpan<KeyValuePair<string, object?>> _tags;
    private readonly string[]? _order;

    /// <summary>The tags of one measurement, in the order of an instrument.</summary>
    /// <param name="tags">The measurement's tags.</param>
    /// <param name="order">The instrument's order; <see langword="null"/> to sort every tag by name.</param>
    public ZabbixTagParameters(ReadOnlySpan<KeyValuePair<string, object?>> tags, string[]? order)
    {
        _tags = tags;
        _order = order;
    }

    /// <summary>Returns an enumerator over the parameters, in key order.</summary>
    /// <returns>The enumerator.</returns>
    public Enumerator GetEnumerator() => new(_tags, _order);

    /// <summary>One parameter: the tag's name, its value, and whether it came after the order.</summary>
    /// <param name="Name">The tag's name.</param>
    /// <param name="Value">The tag's value; <see langword="null"/> when the measurement doesn't carry it.</param>
    /// <param name="Outside">Whether the instrument's order doesn't name the tag.</param>
    public readonly record struct Parameter(string Name, object? Value, bool Outside);

    /// <summary>Enumerates the parameters.</summary>
    public ref struct Enumerator
    {
        private readonly ReadOnlySpan<KeyValuePair<string, object?>> _tags;
        private readonly string[]? _order;
        private int _position;
        private string? _last;

        /// <summary>An enumerator before the first parameter.</summary>
        /// <param name="tags">The measurement's tags.</param>
        /// <param name="order">The instrument's order, if it has one.</param>
        public Enumerator(ReadOnlySpan<KeyValuePair<string, object?>> tags, string[]? order)
        {
            _tags = tags;
            _order = order;
        }

        /// <summary>The current parameter.</summary>
        public Parameter Current { get; private set; }

        /// <summary>Moves to the next parameter.</summary>
        /// <returns>Whether there is one.</returns>
        public bool MoveNext()
        {
            if (_order is not null && _position < _order.Length)
            {
                string name = _order[_position++];
                Current = new Parameter(name, ValueOf(name), Outside: false);
                return true;
            }
            // The tags the order doesn't name, or every tag without one, by name: the smallest name after the last.
            int next = -1;
            for (int i = 0; i < _tags.Length; i++)
            {
                string? name = _tags[i].Key;
                if (name is null) continue;                                          // a tag without a name is no parameter
                if (_last is not null && string.CompareOrdinal(name, _last) <= 0) continue;
                if (_order is not null && Array.IndexOf(_order, name) >= 0) continue;
                if (next < 0 || string.CompareOrdinal(name, _tags[next].Key) < 0) next = i;
            }
            if (next < 0) return false;
            _last = _tags[next].Key;
            Current = new Parameter(_last, _tags[next].Value, Outside: _order is not null);
            return true;
        }

        private readonly object? ValueOf(string name)
        {
            foreach (KeyValuePair<string, object?> tag in _tags)
                if (string.Equals(tag.Key, name, StringComparison.Ordinal)) return tag.Value;
            return null;
        }
    }
}
