// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using Polly;
using Polly.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs that tune and add to a component's resilience pipelines, the same on every builder of a component
/// that connects to a server: the wire client's, the push and active agents' and the active proxy's, whether
/// <c>CreateBuilder</c> or an <c>AddZabbix…</c> registration returned it. Each verb writes the component's named options, in
/// order with the builder's other verbs, and returns the builder it was called on.
/// </summary>
/// <remarks>
/// <para>
/// Every such component starts with its standard pipelines, one for each <see cref="ZabbixConnectionRole"/> it uses, as
/// <c>AddZabbixClient</c> starts with the standard resilience handler, so no verb adds one: a second would only stack.
/// <c>ConfigureResilience</c> tunes them, as <c>AddStandardResilienceHandler().Configure(…)</c> tunes an HTTP client's, and
/// <c>AddResilience</c> adds a strategy inside their retry, as <c>AddResilienceHandler</c> adds a handler.
/// </para>
/// <para>
/// The pipelines are registered with <c>AddResiliencePipeline</c> under a <see cref="ZabbixPipelineKey"/>, so they bring
/// Polly's metrics and logs, the container's <see cref="TimeProvider"/>, and reloads. An application that exports metrics
/// adds the meter <c>Polly</c>.
/// </para>
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixResilienceBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixResilienceBuilder
    {
        /// <summary>
        /// Configures the component's resilience pipelines: each role's retry and total timeout, as
        /// <see cref="ZabbixResilienceOptions"/> holds them, in order with the builder's other verbs. A
        /// <c>Retry.ShouldHandle</c> set here narrows the component's gate and never widens it, so a write the server may have
        /// received is never sent twice. The options are the component's <c>Resilience</c>, which <c>Bind</c> also reads, and
        /// they reload while the component runs.
        /// </summary>
        /// <param name="configure">Configures the component's resilience options.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
        ///     .AddServerActive(cluster =&gt; cluster.AddNode("zbx-1").AddNode("zbx-2"))
        ///     .ConfigureResilience(resilience =&gt; resilience.Upload.Retry.MaxDelay = TimeSpan.FromMinutes(1))
        ///     .Build();
        /// </code>
        /// </example>
        public TBuilder ConfigureResilience(Action<ZabbixResilienceOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.ConfigureResilienceOptions(configure);
            return builder;
        }

        /// <summary>
        /// Adds a strategy to each of the component's pipelines, inside its retry, so it runs once for each attempt: a circuit
        /// breaker, a timeout for one attempt, or a chaos fault in a test. It adds to the standard pipeline and never replaces
        /// its gate. The context's <c>PipelineKey</c> says which pipeline is being built, for a strategy that belongs to one
        /// role only. A failure a strategy raises counts as one the server may have received, so a write is not sent again
        /// after it. Don't add a retry here: it would retry inside the pipeline's own.
        /// </summary>
        /// <param name="configure">Adds the strategy: <c>(pipeline, context) =&gt; pipeline.AddCircuitBreaker(…)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// services.AddZabbixActiveAgent("web-01")
        ///     .AddServerActive(cluster =&gt; cluster.AddNode("zbx-1").AddNode("zbx-2"))
        ///     .AddResilience((pipeline, _) =&gt; pipeline.AddCircuitBreaker(
        ///         new CircuitBreakerStrategyOptions()));
        /// </code>
        /// </example>
        public TBuilder AddResilience(Action<ResiliencePipelineBuilder, AddResiliencePipelineContext<ZabbixPipelineKey>> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.ConfigureResilienceOptions(resilience => resilience.Strategies.Add(configure));
            return builder;
        }
    }
}
