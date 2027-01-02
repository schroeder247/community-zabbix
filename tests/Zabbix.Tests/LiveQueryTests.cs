// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests;

/// <summary>
/// A query a real server answers with nothing when it is sent the plain way, a field of the record as a <c>filter</c>: a
/// template by its own id (ADR 0032, section 9). Events by their source are <see cref="LiveSourceAgreementTests"/>'.
/// </summary>
public sealed class LiveQueryTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_template_is_found_by_its_own_id_alone_and_beside_another_condition(string version)
    {
        await using LiveScope scope = LiveScope.Open(version, "query-template");
        ZabbixTemplate any = await scope.Server.Templates.OrderBy(t => t.HostName).Take(1).SingleAsync(Cancel);

        ZabbixTemplate alone = await scope.Server.Templates.Where(t => t.TemplateId == any.TemplateId!.Value).SingleAsync(Cancel);
        ZabbixTemplate beside = await scope.Server.Templates.Where(t => t.TemplateId.In(any.TemplateId!.Value) && t.HostName == any.HostName!).SingleAsync(Cancel);
        ZabbixTemplate? other = await scope.Server.Templates.Where(t => t.TemplateId == any.TemplateId!.Value && t.HostName == "no such template").FirstOrDefaultAsync(Cancel);

        Assert.Equal((any.HostName, any.HostName), (alone.HostName, beside.HostName));
        Assert.Null(other);
    }
}
