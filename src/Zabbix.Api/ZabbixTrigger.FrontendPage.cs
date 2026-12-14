// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public sealed partial record ZabbixTrigger : IZabbixFrontendPage
{
    /// <inheritdoc/>
    ZabbixPageTarget IZabbixFrontendPage.ToPageTarget()
        => new(ZabbixPageKind.Trigger, TriggerId?.Value, Name)
        {
            HostId = ZabbixPageTarget.OnlyHost(Hosts)?.HostId?.Value,
            Context = ZabbixPageTarget.ContextOf(Hosts),
        };
}
