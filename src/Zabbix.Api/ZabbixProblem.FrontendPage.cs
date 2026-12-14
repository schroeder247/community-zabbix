// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public sealed partial record ZabbixProblem : IZabbixFrontendPage
{
    /// <inheritdoc/>
    ZabbixPageTarget IZabbixFrontendPage.ToPageTarget()
        => new(ZabbixPageKind.Problem, EventId?.Value, Name)
        {
            EventSource = Source,
            TriggerId = ZabbixPageTarget.TriggerOf(Source, ObjectType, ObjectId),
        };
}
