// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json.Serialization;

namespace Community.Zabbix.Requests;

// The discovery rule prototype's authtype means one thing for an SSH agent and another for an HTTP agent: one typed accessor for each, so
// the method sets as its enum without a cast (ADR 0034). AuthenticationType stays the raw number both share.
public sealed partial record ZabbixDiscoveryRulePrototypeCreateRequest
{
    /// <summary>How an SSH agent discovery rule prototype signs in, password or public key: <see cref="AuthenticationType"/> when
    /// <see cref="Type"/> is <see cref="ZabbixItemType.Ssh"/>; <see langword="null"/> otherwise. Setting it sets <see cref="AuthenticationType"/>.</summary>
    [JsonIgnore]
    public ZabbixItemAuthenticationType? SshAuthentication
    {
        get => Type == ZabbixItemType.Ssh && AuthenticationType is { } method ? (ZabbixItemAuthenticationType)method : null;
        set => AuthenticationType = (int?)value;
    }

    /// <summary>How an HTTP agent discovery rule prototype authenticates, from none to bearer: <see cref="AuthenticationType"/> when
    /// <see cref="Type"/> is <see cref="ZabbixItemType.HttpAgent"/>; <see langword="null"/> otherwise. Setting it sets <see cref="AuthenticationType"/>.</summary>
    [JsonIgnore]
    public ZabbixHttpAuthentication? HttpAuthentication
    {
        get => Type == ZabbixItemType.HttpAgent && AuthenticationType is { } method ? (ZabbixHttpAuthentication)method : null;
        set => AuthenticationType = (int?)value;
    }
}
