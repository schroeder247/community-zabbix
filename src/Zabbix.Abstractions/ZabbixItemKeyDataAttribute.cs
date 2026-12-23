// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Compliance.Classification;

namespace Community.Zabbix;

/// <summary>Marks a member or parameter as <see cref="ZabbixDataClassifications.ItemKey"/>: an item key whose parameters may carry a secret.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class ZabbixItemKeyDataAttribute : DataClassificationAttribute
{
    /// <summary>Classifies as an item key.</summary>
    public ZabbixItemKeyDataAttribute() : base(ZabbixDataClassifications.ItemKey)
    {
    }
}
