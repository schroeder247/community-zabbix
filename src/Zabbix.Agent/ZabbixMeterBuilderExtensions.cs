// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs that choose and shape the meters an agent sends or answers, the same on the push and the active agent's
/// builders, standalone or registered in a host.
/// </summary>
/// <remarks>
/// An agent is a metrics listener named after it, and Microsoft's metrics rules decide which instruments reach it.
/// <c>AddMeter</c> adds the rule that enables a meter for the agent; an application can write the same rule itself
/// (<c>builder.Metrics.EnableMetrics("Orders", listenerName: "web-01")</c>) or in its <c>Metrics</c> configuration section
/// (<c>Metrics:web-01:EnabledMetrics</c>). A rule that names no listener reaches the agent too. An instrument's name is the
/// item key, and a measurement's tags are the key's parameters.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixMeterBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixMeterBuilder
    {
        /// <summary>
        /// Adds the metrics rule that enables a meter's instruments for this agent, as <c>EnableMetrics(meterName, listenerName:
        /// Name)</c> does: a push agent sends their values every <see cref="ZabbixMeterOptions.Interval"/>, and an active agent
        /// answers their keys. The name matches as Microsoft's rules match: ignoring case, as a prefix, with one <c>*</c>.
        /// </summary>
        /// <param name="meterName">The meter's name, or a prefix of names: <c>Orders</c>, <c>Microsoft.AspNetCore.*</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="meterName"/> is empty, or holds more than one <c>*</c>.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="meterName"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.AddMeter("Orders");
        /// </code>
        /// </example>
        public TBuilder AddMeter(string meterName)
        {
            ArgumentNullException.ThrowIfNull(builder);
            Refuse(meterName, nameof(meterName));
            return builder.AddMeters(meterName);
        }

        /// <summary>
        /// Adds the metrics rules that enable several meters' instruments for this agent, one rule per name, as OpenTelemetry's
        /// <c>AddMeter(params string[] names)</c> takes several.
        /// </summary>
        /// <param name="meterNames">The meters' names, or prefixes of names, each matched as Microsoft's rules match.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="meterNames"/> is empty, or a name is empty or holds more than one <c>*</c>.</exception>
        /// <exception cref="ArgumentNullException">A name is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.AddMeter("Orders", "Microsoft.AspNetCore.Hosting");
        /// </code>
        /// </example>
        public TBuilder AddMeter(params ReadOnlySpan<string> meterNames)
        {
            ArgumentNullException.ThrowIfNull(builder);
            if (meterNames.IsEmpty) throw new ArgumentException("Name at least one meter.", nameof(meterNames));
            foreach (string meterName in meterNames) Refuse(meterName, nameof(meterNames));
            return builder.AddMeters([.. meterNames]);
        }

        /// <summary>Sets the agent's meter options, in order with the other verbs.</summary>
        /// <param name="configure">Sets the options: the interval, the series limit, what a histogram gives, and named instruments' tags and buckets.</param>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.ConfigureMeters(meters =&gt; meters.HistogramStatistics |= ZabbixHistogramStatistics.Buckets);
        /// </code>
        /// </example>
        public TBuilder ConfigureMeters(Action<ZabbixMeterOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.ConfigureMeterOptions(configure);
            return builder;
        }

        // One EnableMetrics rule per name, for this agent's listener; a push agent then needs a host to report for.
        private TBuilder AddMeters(params string[] meterNames)
        {
            string listener = builder.Name;
            builder.Services.AddMetrics(metrics =>
            {
                foreach (string meterName in meterNames) metrics.EnableMetrics(meterName, instrumentName: null, listenerName: listener);
            });
            builder.ConfigureMeterOptions(static meters => meters.Added = true);
            return builder;
        }
    }

    // Microsoft's matching throws only when it evaluates a rule with a second wildcard, at the host's start or inside the call
    // that publishes an instrument, far from the mistake; it's refused here instead.
    private static void Refuse(string meterName, string parameter)
    {
        ArgumentNullException.ThrowIfNull(meterName, parameter);
        if (string.IsNullOrWhiteSpace(meterName)) throw new ArgumentException("A meter's name is empty.", parameter);
        int wildcard = meterName.IndexOf('*', StringComparison.Ordinal);
        if (wildcard >= 0 && meterName.IndexOf('*', wildcard + 1) >= 0)
            throw new ArgumentException($"The meter name '{meterName}' holds more than one '*'; a metrics rule takes one wildcard.", parameter);
    }
}
