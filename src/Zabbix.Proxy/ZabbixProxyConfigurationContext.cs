// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>
/// Represents a configuration the server pushes to a passive proxy, beside the one the proxy holds: what an
/// <c>OnConfiguration</c> handler decides on. The proxy makes one for each push, and a test of a handler makes its own.
/// </summary>
public sealed class ZabbixProxyConfigurationContext
{
    /// <summary>Gets the configuration the server pushed, whole: a delta is already merged into the one held.</summary>
    public required ZabbixProxyConfiguration Incoming { get; init; }

    /// <summary>Gets the configuration the proxy holds, which stays when the handler refuses; empty before the first push.</summary>
    public required ZabbixProxyConfiguration Current { get; init; }
}
