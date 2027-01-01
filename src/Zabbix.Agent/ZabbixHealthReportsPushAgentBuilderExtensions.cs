// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Provides <c>AddHealthReports()</c> on a push agent's builder: the agent sends each health report of the application as
/// trapper values, the keys <see cref="ZabbixHealthReportsAgentBuilderExtensions"/> lists, for its <c>HostName</c>.
/// </summary>
/// <remarks>
/// The verb registers one <see cref="IHealthCheckPublisher"/> in the container, whichever agents call it, so
/// <see cref="HealthCheckPublisherOptions"/> sets the schedule: the first report 5 s after the start, then one every 30 s.
/// The agent sends every key of each report, and the discovery rows when they change and at least once an hour. A check's
/// description and exception text can carry a connection string, so no value carries them.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixHealthReportsPushAgentBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixPushAgentBuilder
    {
        /// <summary>Sends every health check of the application, with the overall status, each time the host publishes a health report.</summary>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddHealthChecks().AddCheck&lt;DatabaseCheck&gt;("db");
        /// builder.Services.AddZabbixPushAgent("web-01").AddServerActive("zabbix.example").AddHealthReports();
        /// </code>
        /// </example>
        public TBuilder AddHealthReports() => builder.AddHealthReports(null);

        /// <summary>
        /// Sends the health checks <paramref name="predicate"/> chooses, with the overall status, each time the host publishes
        /// a health report. The predicate chooses for the items only: the checks that run are the ones the application's
        /// <see cref="HealthCheckPublisherOptions.Predicate"/> chooses, and <c>dotnet.health.status</c> stays the report's.
        /// </summary>
        /// <param name="predicate">Chooses the checks the items show; every check when <see langword="null"/>.</param>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.AddHealthReports(check =&gt; check.Tags.Contains("ready"));
        /// </code>
        /// </example>
        public TBuilder AddHealthReports(Func<HealthCheckRegistration, bool>? predicate)
        {
            ArgumentNullException.ThrowIfNull(builder);
            string name = builder.Name;
            ZabbixHealthReportPublisher.Register(builder.Services);
            builder.Services.Configure<ZabbixPushAgentOptions>(name, options =>
            {
                options.ReportsForHost = true;
                options.Sources.Add(provider => provider.GetRequiredService<ZabbixHealthReportPublisher>().ValuesAsync(
                    provider.GetRequiredService<IOptionsMonitor<ZabbixPushAgentOptions>>().Get(name).HostName!,
                    ZabbixHealthReportPublisher.Chosen(provider, predicate),
                    provider.GetRequiredService<TimeProvider>(),
                    CancellationToken.None));
            });
            return builder;
        }
    }
}
