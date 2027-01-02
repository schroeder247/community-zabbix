// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Community.Zabbix.DotNet;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs that let an agent answer for the .NET applications on its host, as Zabbix's Java gateway answers for
/// JVMs: it finds each .NET process by its diagnostics port, reads the runtime's counters and the meters the process
/// publishes over that local port, and answers the <c>dotnet.app.discovery</c>, <c>dotnet.app.metrics</c>,
/// <c>dotnet.app.info</c>, <c>dotnet.app.running</c>, <c>dotnet.app.get</c>, <c>dotnet.metric</c> and
/// <c>dotnet.metric.discovery</c> keys for each, the agent's own process included, which it reads in-process.
/// </summary>
/// <remarks>
/// <para>The agent only reads: no key takes a dump or a trace, starts a profiler, or changes an application. A diagnostics
/// port admits its process's own account and the super-user, so the agent runs as the applications' account, or as root or
/// LocalSystem. An application's session starts with the first key that names it, and ends when its process exits or no key
/// has named it for an hour.</para>
/// <para>The package parses the runtime's event stream with TraceEvent, which trimming and native AOT don't support.</para>
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixDotNetApplicationBuilderExtensions
{
    private const string Reason = "Community.Zabbix.Agent.DotNet parses the runtime's event stream with TraceEvent, which trimming and native AOT do not support.";

    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixItemsBuilder
    {
        /// <summary>
        /// Answers for the .NET applications on the agent's host, and for the agent's own process: the <c>dotnet.app.*</c> and
        /// <c>dotnet.metric*</c> keys. Every application, unless names are given (by the other overloads or
        /// <see cref="ZabbixDotNetApplicationOptions.Applications"/>). Calling it again changes nothing.
        /// </summary>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixActiveAgent("web-01")
        ///     .AddServerActive("zbx-server-01")
        ///     .AddDotNetApplications();
        /// </code>
        /// </example>
        [RequiresUnreferencedCode(Reason)]
        [RequiresDynamicCode(Reason)]
        public TBuilder AddDotNetApplications()
        {
            ArgumentNullException.ThrowIfNull(builder);
            Register(builder);
            return builder;
        }

        /// <summary>
        /// Answers for the .NET applications with these names: each a name, ignoring case, or a pattern with one <c>*</c>
        /// that stands for any text. Each call adds names to those of earlier calls.
        /// </summary>
        /// <param name="names">The names or patterns: <c>orders-api</c>, <c>billing-*</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="names"/> is empty, or a name is empty or holds more than one <c>*</c>.</exception>
        /// <exception cref="ArgumentNullException">A name is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.AddDotNetApplications("orders-*", "billing");
        /// </code>
        /// </example>
        [RequiresUnreferencedCode(Reason)]
        [RequiresDynamicCode(Reason)]
        public TBuilder AddDotNetApplications(params ReadOnlySpan<string> names)
        {
            ArgumentNullException.ThrowIfNull(builder);
            if (names.IsEmpty) throw new ArgumentException("Name at least one application.", nameof(names));
            foreach (string name in names)
            {
                ArgumentNullException.ThrowIfNull(name, nameof(names));
                if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("An application's name is empty.", nameof(names));
                if (name.AsSpan().Count('*') > 1) throw new ArgumentException($"The application name '{name}' holds more than one '*'; a pattern takes one.", nameof(names));
            }
            string[] added = [.. names];
            Register(builder);
            builder.Services.Configure<ZabbixDotNetApplicationOptions>(builder.Name, options =>
            {
                foreach (string name in added) options.Applications.Add(name);
            });
            return builder;
        }

        /// <summary>
        /// Answers for the .NET applications a configuration section describes, with its settings: <c>Applications</c>,
        /// <c>MaxApplications</c>, <c>MaxHistograms</c>, <c>MaxTimeSeries</c>, <c>IncludeDefaultMeters</c>, <c>MeterNames</c>,
        /// <c>Meters</c> (<c>Interval</c>, <c>MaxSeriesPerInstrument</c>, <c>HistogramStatistics</c>, <c>Instruments</c>) and
        /// <c>IncludeCommandLine</c>.
        /// </summary>
        /// <param name="configuration">The section, conventionally the agent's own <c>DotNetApplications</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code>
        /// "DotNetApplications": { "Applications": [ "orders-*" ], "MeterNames": [ "Orders" ], "Meters": { "Interval": "00:00:30" } }
        /// </code>
        /// </example>
        [RequiresUnreferencedCode(Reason)]
        [RequiresDynamicCode(Reason)]
        public TBuilder AddDotNetApplications(IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configuration);
            Register(builder);
            builder.Services.AddOptions<ZabbixDotNetApplicationOptions>(builder.Name).Bind(configuration);
            return builder;
        }

        /// <summary>
        /// Sets how the agent answers for .NET applications, in order with the other verbs; it applies to what
        /// <c>AddDotNetApplications</c> adds, and adds nothing itself.
        /// </summary>
        /// <param name="configure">Sets the options: which applications and meters, the interval, the limits, the tags' order.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.AddDotNetApplications()
        ///     .ConfigureDotNetApplications(dotnet =&gt; dotnet.MeterNames.Add("Orders"));
        /// </code>
        /// </example>
        public TBuilder ConfigureDotNetApplications(Action<ZabbixDotNetApplicationOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(builder.Name, configure);
            return builder;
        }
    }

    // Once per agent name: the named options, validated when the host starts, and the provider, which the agent's container
    // builds from them and disposes with the agent. An active and a passive agent of one name share it, as they share items.
    private static void Register(IZabbixItemsBuilder builder)
    {
        string agent = builder.Name;
        IServiceCollection services = builder.Services;
        if (services.Any(descriptor => descriptor.IsKeyedService && descriptor.ServiceType == typeof(ZabbixDotNetApplicationsMarker) && Equals(descriptor.ServiceKey, agent)))
            return;
        services.AddKeyedSingleton(agent, ZabbixDotNetApplicationsMarker.Instance);
        services.AddOptions<ZabbixDotNetApplicationOptions>(agent).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ZabbixDotNetApplicationOptions>, ZabbixDotNetApplicationOptionsValidator>());
        builder.AddItems(provider => ZabbixDotNetApplicationItems.Create(agent, provider));
    }
}
