// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Community.Zabbix;

/// <summary>
/// Provides <c>AddHealthReports()</c> on the active and passive agents' builders: the agent answers the application's health
/// checks as items, as <c>MapHealthChecks</c> answers them over HTTP. The push agent's verb is
/// <see cref="ZabbixHealthReportsPushAgentBuilderExtensions"/>'.
/// </summary>
/// <remarks>
/// <para>
/// The verb registers one <see cref="IHealthCheckPublisher"/> in the container, whichever agents call it, and the host's
/// health check publisher hands it the application's report on the schedule <see cref="HealthCheckPublisherOptions"/> sets
/// (5 s after the start, then every 30 s). The agent answers from the last report and runs no check on a poll.
/// </para>
/// <list type="table">
/// <listheader><term>Key</term><description>Value</description></listheader>
/// <item><term><c>dotnet.health.status</c></term><description>The report's overall status: 0 unhealthy, 1 degraded, 2 healthy, as <see cref="HealthStatus"/> numbers them.</description></item>
/// <item><term><c>dotnet.health.status[name]</c></term><description>A check's status, in the same numbers.</description></item>
/// <item><term><c>dotnet.health.duration[name]</c></term><description>How long the check took, in seconds.</description></item>
/// <item><term><c>dotnet.health.report</c></term><description>The report as JSON: each check's status, duration and tags.</description></item>
/// <item><term><c>dotnet.health.discovery</c></term><description>A discovery row per check: <c>{#NAME}</c>, <c>{#TAGS}</c>.</description></item>
/// </list>
/// <para>
/// Before the first report every key is not supported, with the reason that there is no health report yet. A check's
/// description and exception text can carry a connection string, so no key carries them.
/// </para>
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixHealthReportsAgentBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixItemsBuilder
    {
        /// <summary>Answers every health check of the application as items, from the last health report.</summary>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddHealthChecks().AddCheck&lt;DatabaseCheck&gt;("db");
        /// builder.Services.AddZabbixActiveAgent("web-01")
        ///     .AddServerActive("zabbix.example")
        ///     .AddHealthReports();
        /// </code>
        /// </example>
        public TBuilder AddHealthReports() => builder.AddHealthReports(null);

        /// <summary>
        /// Answers the health checks <paramref name="predicate"/> chooses as items, from the last health report. The predicate
        /// chooses for the items only: the checks that run are the ones the application's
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
            ZabbixHealthReportPublisher.Register(builder.Services);
            builder.Services.AddKeyedSingleton(new ZabbixItemsKey(builder.Name), (provider, _) =>
                provider.GetRequiredService<ZabbixHealthReportPublisher>().Items(ZabbixHealthReportPublisher.Chosen(provider, predicate)));
            return builder;
        }
    }
}
