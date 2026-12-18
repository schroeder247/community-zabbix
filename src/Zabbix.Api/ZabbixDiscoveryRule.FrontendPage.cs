// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public sealed partial record ZabbixDiscoveryRule : IZabbixFrontendPage
{
    /// <inheritdoc/>
    ZabbixPageTarget IZabbixFrontendPage.ToPageTarget()
        => new(ZabbixPageKind.DiscoveryRule, ItemId?.Value, Name)
        {
            HostId = HostId?.Value ?? ZabbixPageTarget.OnlyHost(Hosts)?.HostId?.Value,
            Context = ZabbixPageTarget.ContextOf(Hosts),
        };
}
