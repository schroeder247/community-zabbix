// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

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
