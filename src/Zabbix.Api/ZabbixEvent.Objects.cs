// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

// Event's objectid names an object of the kind its object field says: one typed accessor for each kind, so the id
// reads as the right type without a cast (ADR 0034). ObjectId stays the raw number every kind shares.
public sealed partial record ZabbixEvent
{
    /// <summary>The trigger the event is about, as its typed id: <see cref="ObjectId"/> when <see cref="ObjectType"/> is
    /// <see cref="ZabbixEventObject.Trigger"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixTriggerId? TriggerId => ObjectType == ZabbixEventObject.Trigger && ObjectId is { } id ? new ZabbixTriggerId(id) : null;

    /// <summary>The item the event is about, as its typed id: <see cref="ObjectId"/> when <see cref="ObjectType"/> is
    /// <see cref="ZabbixEventObject.Item"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixItemId? ItemId => ObjectType == ZabbixEventObject.Item && ObjectId is { } id ? new ZabbixItemId(id) : null;

    /// <summary>The low-level discovery rule the event is about, as its typed id: <see cref="ObjectId"/> when <see cref="ObjectType"/> is
    /// <see cref="ZabbixEventObject.LowLevelDiscoveryRule"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixDiscoveryRuleId? DiscoveryRuleId => ObjectType == ZabbixEventObject.LowLevelDiscoveryRule && ObjectId is { } id ? new ZabbixDiscoveryRuleId(id) : null;

    /// <summary>The service the event is about, as its typed id: <see cref="ObjectId"/> when <see cref="ObjectType"/> is
    /// <see cref="ZabbixEventObject.Service"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixServiceId? ServiceId => ObjectType == ZabbixEventObject.Service && ObjectId is { } id ? new ZabbixServiceId(id) : null;

    /// <summary>The discovered host the event is about, as its typed id: <see cref="ObjectId"/> when <see cref="ObjectType"/> is
    /// <see cref="ZabbixEventObject.DiscoveredHost"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixDiscoveredHostId? DiscoveredHostId => ObjectType == ZabbixEventObject.DiscoveredHost && ObjectId is { } id ? new ZabbixDiscoveredHostId(id) : null;

    /// <summary>The discovered service the event is about, as its typed id: <see cref="ObjectId"/> when <see cref="ObjectType"/> is
    /// <see cref="ZabbixEventObject.DiscoveredService"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixDiscoveredServiceId? DiscoveredServiceId => ObjectType == ZabbixEventObject.DiscoveredService && ObjectId is { } id ? new ZabbixDiscoveredServiceId(id) : null;
}
