// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Requests;
using Community.Zabbix.Testing;

namespace ClientTests;

/// <summary>
/// The real API client over the testing package's <see cref="FakeZabbixApi"/>, which answers its
/// HTTP calls by method: what the client sends and how it reads the reply are tested too.
/// <c>UseFakeApi</c> puts the fake where the client's own connection would be.
/// </summary>
public sealed class HttpReplyTests
{
    [Fact]
    public async Task The_names_are_the_visible_names_sorted()
    {
        var api = new FakeZabbixApi().Reply(ZabbixApiMethod.HostGet, new[]
        {
            new ZabbixHost
            {
                HostId = 10084,
                HostName = "web-02",
                VisibleName = "Web 2"
            },
            new ZabbixHost
            {
                HostId = 10085,
                HostName = "web-01",
                VisibleName = "Web 1"
            },
        });
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        IReadOnlyList<string> names = await new HostReport(zabbix)
            .NamesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Web 1", "Web 2"], names);
        ZabbixApiCall call = Assert.Single(
            api.Calls,
            call => call.Method == ZabbixApiMethod.HostGet);
        Assert.Equal(
            [ZabbixHostFields.HostName, ZabbixHostFields.VisibleName],
            call.ParametersAs<ZabbixHostGetParameters>().Output!.Fields!);
    }

    [Fact]
    public async Task An_error_the_API_answers_is_a_ZabbixApiException_of_its_kind()
    {
        var api = new FakeZabbixApi()
            .ReplyError(ZabbixApiMethod.HostGet, ZabbixApiErrorKind.PermissionOrNotFound);
        await using ZabbixClient zabbix = ZabbixClient.CreateBuilder().UseFakeApi(api).Build();

        ZabbixApiException error = await Assert.ThrowsAsync<ZabbixApiException>(
            () => new HostReport(zabbix).NamesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(ZabbixApiErrorKind.PermissionOrNotFound, error.Kind);
    }
}
