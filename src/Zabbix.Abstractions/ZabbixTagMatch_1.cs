// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;

namespace Community.Zabbix;

// == builds a condition, and a field is never compared, so the type defines no Equals (CS0660, CS0661).
#pragma warning disable CS0660, CS0661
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
    /// <param name="tag">The tag to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
    public static ZabbixTagCondition<TRecord> operator ==(ZabbixTagMatch<TRecord> tag, string value) => tag.Equal(value);

    /// <summary>The tag's value isn't <paramref name="value"/>, or the record hasn't the tag.</summary>
    /// <param name="tag">The tag to compare.</param>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
    public static ZabbixTagCondition<TRecord> operator !=(ZabbixTagMatch<TRecord> tag, string value) => tag.NotEqual(value);

    /// <summary>The tag's value is <paramref name="value"/>.</summary>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
    public ZabbixTagCondition<TRecord> Equal(string value) => Make(ZabbixTagOperation.Equal, value);

    /// <summary>The tag's value isn't <paramref name="value"/>, or the record hasn't the tag.</summary>
    /// <param name="value">The value to compare with.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
    public ZabbixTagCondition<TRecord> NotEqual(string value) => Make(ZabbixTagOperation.NotEqual, value);

    /// <summary>The tag's value contains <paramref name="value"/>, ignoring case.</summary>
    /// <param name="value">The text to look for.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty, which Zabbix reads as <see cref="Exists"/>.</exception>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
    public ZabbixTagCondition<TRecord> Contains(string value) => Make(ZabbixTagOperation.Like, value);

    /// <summary>The tag's value doesn't contain <paramref name="value"/>, or the record hasn't the tag.</summary>
    /// <param name="value">The text to look for.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty, which Zabbix reads as <see cref="DoesNotExist"/>.</exception>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
    public ZabbixTagCondition<TRecord> DoesNotContain(string value) => Make(ZabbixTagOperation.NotLike, value);

    /// <summary>The record has the tag, with any value.</summary>
    /// <returns>The condition.</returns>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
    public ZabbixTagCondition<TRecord> Exists() => Make(ZabbixTagOperation.Exists, string.Empty);

    /// <summary>The record hasn't the tag.</summary>
    /// <returns>The condition.</returns>
    /// <exception cref="InvalidOperationException">The tag is the default value, which names no tag.</exception>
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
