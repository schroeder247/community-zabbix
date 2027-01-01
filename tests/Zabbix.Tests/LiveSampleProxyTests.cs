// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using CustomProxy;

namespace Community.Zabbix.Tests;

/// <summary>
/// The CustomProxy sample (samples/CustomProxy) on every live server: its setup creates the proxy, the host and the rule
/// through the API under the scenario's names; the proxy answers the rule from its inventory, the server makes the site's
/// items from the rows, and the proxy's checks of them reach history. The site is the lab's own frontend, which this test
/// reaches as the proxy does. The PowerShell twin is tests/Zabbix.PowerShell.Pester/Samples.Tests.ps1.
/// </summary>
public sealed class LiveSampleProxyTests
{
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task The_custom_proxy_discovers_its_site_and_uploads_the_site_s_checks(string version)
    {
        (LiveTarget target, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "sample-proxy");
        CancellationToken cancel = TestContext.Current.CancellationToken;
        var names = new SetupNames(scope.Name("proxy"), scope.Name("group"), scope.Name("sites"));

        // Seconds rather than the sample's 10 minutes and 1 minute: a value the server drops while its cache doesn't yet
        // hold the rule or an item comes again soon.
        SetupResult created = await Setup.RunAsync(scope.Server, names, ZabbixInterval.Parse("5s"), ZabbixInterval.Parse("1s"), cancel);
        scope.Delete("proxy", [created.ProxyId]);
        scope.Delete("hostgroup", [created.GroupId]);
        scope.Delete("host", [created.HostId]);

        var frontend = new Uri(target.Endpoint, "/");
        using HttpClient http = SiteChecks.CreateClient();
        string expected;
        using (HttpResponseMessage response = await http.GetAsync(frontend, HttpCompletionOption.ResponseHeadersRead, cancel))
            expected = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
        ZabbixItemDictionary table = SiteChecks.CreateTable(new Inventory([new Site("frontend", frontend)]), http, TimeProvider.System);

        await using ZabbixActiveProxy proxy = ZabbixActiveProxy.CreateBuilder(names.Proxy)
            .WithServer(new DnsEndPoint(trapper.Host, trapper.Port))
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .Configure(o =>
            {
                o.ConfigurationInterval = TimeSpan.FromSeconds(1);
                o.DataInterval = TimeSpan.FromSeconds(1);
            })
            .Build();
        await proxy.StartAsync(cancel);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var scheduler = new CheckScheduler(() => proxy.Configuration, table, proxy.Store!, TimeProvider.System, TimeZoneInfo.Utc);
        Task checking = scheduler.RunAsync(stop.Token);
        try
        {
            ZabbixHistoryRecord status = await LiveApi.EventuallyAsync(async () =>
            {
                IReadOnlyList<ZabbixItem> items = await scope.Server.Items.ListAsync(new ZabbixItemGetParameters
                {
                    HostIds = [created.HostId],
                    Filter = new ZabbixItemGetFilter { Key = [ZabbixItemKey.Parse("site.http.status[frontend]")] },
                }, cancel);
                if (items is not [{ ItemId: { } itemId }]) return null;
                IReadOnlyList<ZabbixHistoryRecord> rows = await scope.Server.History.ListAsync(new ZabbixHistoryGetParameters
                {
                    ValueType = ZabbixItemValueType.Unsigned,
                    ItemIds = [itemId],
                    Output = ZabbixOutput.Extend,
                }, cancel);
                return rows.Count > 0 ? rows[0] : null;
            }, "a value of the discovered item site.http.status[frontend] in history.get", TimeSpan.FromSeconds(120));

            Assert.Equal(expected, status.Value);
            Assert.False(checking.IsFaulted, checking.Exception?.ToString());
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await checking;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }

            await proxy.StopAsync(cancel);
        }
    }
}
