// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.DotNet;

/// <summary>
/// What says <c>AddDotNetApplications</c> registered an agent's provider: a keyed service under the agent's name, as an
/// agent's own registration is its keyed service, so a second call registers nothing more.
/// </summary>
internal sealed class ZabbixDotNetApplicationsMarker
{
    private ZabbixDotNetApplicationsMarker()
    {
    }

    /// <summary>The one marker.</summary>
    public static ZabbixDotNetApplicationsMarker Instance { get; } = new();
}
