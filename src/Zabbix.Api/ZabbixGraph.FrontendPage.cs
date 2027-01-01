// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public sealed partial record ZabbixGraph : IZabbixFrontendPage
{
    /// <inheritdoc/>
    ZabbixPageTarget IZabbixFrontendPage.ToPageTarget()
        => new(ZabbixPageKind.Graph, GraphId?.Value, Name)
        {
            HostId = ZabbixPageTarget.OnlyHost(Hosts)?.HostId ?? (Templates is { Count: > 0 } templates ? (ZabbixHostId?)templates[0].TemplateId?.Value : null),
            Context = Templates is { Count: > 0 } ? ZabbixPageContext.Template : ZabbixPageTarget.ContextOf(Hosts),
        };
}
