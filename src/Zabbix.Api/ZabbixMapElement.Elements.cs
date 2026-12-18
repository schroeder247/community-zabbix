// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix;

// A map element's elementid names an object of the kind its elementtype says: one typed accessor for each kind (ADR 0034).
// ElementId stays the raw number every kind shares.
public sealed partial record ZabbixMapElement
{
    /// <summary>The host the element is about, as its typed id: <see cref="ElementId"/> when <see cref="ElementType"/> is
    /// <see cref="ZabbixMapElementType.Host"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixHostId? ElementHostId => ElementType == ZabbixMapElementType.Host && ElementId is { } id ? new ZabbixHostId(id) : null;

    /// <summary>The map the element is about, as its typed id: <see cref="ElementId"/> when <see cref="ElementType"/> is
    /// <see cref="ZabbixMapElementType.Map"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixMapId? ElementMapId => ElementType == ZabbixMapElementType.Map && ElementId is { } id ? new ZabbixMapId(id) : null;

    /// <summary>The trigger the element is about, as its typed id: <see cref="ElementId"/> when <see cref="ElementType"/> is
    /// <see cref="ZabbixMapElementType.Trigger"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixTriggerId? ElementTriggerId => ElementType == ZabbixMapElementType.Trigger && ElementId is { } id ? new ZabbixTriggerId(id) : null;

    /// <summary>The host group the element is about, as its typed id: <see cref="ElementId"/> when <see cref="ElementType"/> is
    /// <see cref="ZabbixMapElementType.HostGroup"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixHostGroupId? ElementHostGroupId => ElementType == ZabbixMapElementType.HostGroup && ElementId is { } id ? new ZabbixHostGroupId(id) : null;

    /// <summary>The image the element is about, as its typed id: <see cref="ElementId"/> when <see cref="ElementType"/> is
    /// <see cref="ZabbixMapElementType.Image"/>; <see langword="null"/> otherwise.</summary>
    [JsonIgnore]
    public ZabbixImageId? ElementImageId => ElementType == ZabbixMapElementType.Image && ElementId is { } id ? new ZabbixImageId(id) : null;
}
