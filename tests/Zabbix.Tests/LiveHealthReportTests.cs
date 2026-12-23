// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Community.Zabbix.Tests;

/// <summary>
/// An application's health report against every live server: a push agent in a generic host, with one healthy and one
/// failing check, sends <c>dotnet.health.status</c> and each check's status to trapper items on its host, as the host's
/// health check publisher hands it each report.
/// </summary>
public sealed class LiveHealthReportTests
{
    [Theory, MemberData(nameof(LiveMatrix.Versions), MemberType = typeof(LiveMatrix))]
    public async Task A_push_agent_sends_the_overall_status_and_each_check_s_status_to_trapper_items(string version)
    {
        (_, ZabbixServerNode trapper) = LiveMatrix.RequireTrapper(version);
        await using LiveScope scope = LiveScope.Open(version, "health-push");
        LiveFixtures.LiveHost host = await LiveFixtures.HostAsync(scope, "health-push",
        [
            ("dotnet.health.status", ZabbixItemValueType.Unsigned), ("dotnet.health.status[db]", ZabbixItemValueType.Unsigned),
            ("dotnet.health.status[web]", ZabbixItemValueType.Unsigned), ("dotnet.health.duration[db]", ZabbixItemValueType.Float),
        ]);
        LiveFixtures.LiveItem probe = await LiveFixtures.ProxyProbeAsync(scope, host);
        using (var sender = new ZabbixSender([trapper]))
            await LiveFixtures.SendWhenKnownAsync(sender, [new ZabbixValue(host.Host, probe.Key, "1", DateTimeOffset.UtcNow)]);

        IHost app = await LiveHosting.StartAsync(services =>
        {
            services.Configure<HealthCheckPublisherOptions>(options =>
            {
                options.Delay = TimeSpan.Zero;
                options.Period = TimeSpan.FromSeconds(1);
            });
            services.AddHealthChecks()
                .AddCheck("web", () => HealthCheckResult.Healthy())
                .AddCheck("db", () => HealthCheckResult.Unhealthy("The database refused the connection."));
            services.AddZabbixPushAgent("zbx").AddServerActive(new DnsEndPoint(trapper.Host, trapper.Port)).AddHealthReports()
                .Configure(o =>
                {
                    o.HostName = host.Host;
                    o.Send.FlushInterval = TimeSpan.FromSeconds(1);
                });
        });
        try
        {
            IReadOnlyList<ZabbixHistoryRecord> overall = await LiveFixtures.HistoryAsync(scope.Server, host["dotnet.health.status"], 1);
            IReadOnlyList<ZabbixHistoryRecord> db = await LiveFixtures.HistoryAsync(scope.Server, host["dotnet.health.status[db]"], 1);
            IReadOnlyList<ZabbixHistoryRecord> web = await LiveFixtures.HistoryAsync(scope.Server, host["dotnet.health.status[web]"], 1);
            IReadOnlyList<ZabbixHistoryRecord> duration = await LiveFixtures.HistoryAsync(scope.Server, host["dotnet.health.duration[db]"], 1);

            Assert.Equal("0", overall[0].Value);
            Assert.Equal("0", db[0].Value);
            Assert.Equal("2", web[0].Value);
            Assert.NotNull(duration[0].Value);
        }
        finally
        {
            await app.ShutdownAsync();
        }
    }
}
