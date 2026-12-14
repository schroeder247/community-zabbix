// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs both proxies' builders have, the same on the builder <c>CreateBuilder</c> returns and on the one
/// <c>AddZabbixActiveProxy</c> or <c>AddZabbixPassiveProxy</c> returns. Each verb writes the proxy's named options, which
/// apply in the order of the calls, and returns the builder it was called on. Each proxy's own verbs are
/// <see cref="ZabbixActiveProxyBuilderExtensions"/>' and <see cref="ZabbixPassiveProxyBuilderExtensions"/>'; the store's,
/// <see cref="ZabbixStoreBuilderExtensions"/>'. Where the trapper listens and who may connect to it are
/// <see cref="ZabbixPeersBuilderExtensions"/>': <c>ListenAnyIP(10051)</c> turns the trapper on.
/// </summary>
/// <remarks>
/// The options keep the text that configuration spells, so <see cref="Bind"/> can fill them. A provider and a handler are
/// what only code can give.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixProxyBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixProxyBuilder
    {
        /// <summary>
        /// Adds a provider of the proxy's own values: before each upload, the proxy asks it for a page and sends what it answers
        /// with what the proxy holds. A history row goes with its <see cref="ZabbixProxyHistoryItem.Sequence"/> while that rises
        /// above every id the proxy has sent in its session, and with the next id otherwise, so the server never drops it as
        /// one it already has. A provider that throws is logged and skipped for that turn.
        /// </summary>
        /// <param name="provider">Answers a page for the configuration held, or <see langword="null"/> for nothing this turn.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="provider"/> is <see langword="null"/>.</exception>
        public TBuilder AddProvider(Func<ZabbixProxyConfiguration, CancellationToken, ValueTask<ZabbixProxyDataPage?>> provider)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(provider);
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.Providers.Add(provider));
            return builder;
        }

        /// <summary>
        /// Adds a provider of the proxy's own values that takes a service from the proxy's container, resolved for each upload
        /// in a scope of its own that ends when the provider returns; otherwise as <c>AddProvider(provider)</c>.
        /// </summary>
        /// <typeparam name="TService">The service the provider takes.</typeparam>
        /// <param name="provider">Answers a page for the configuration held, or <see langword="null"/> for nothing this turn:
        /// <c>(OrdersDb db, ZabbixProxyConfiguration configuration, CancellationToken ct) =&gt; db.PageAsync(configuration, ct)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="provider"/> is <see langword="null"/>.</exception>
        public TBuilder AddProvider<TService>(Func<TService, ZabbixProxyConfiguration, CancellationToken, ValueTask<ZabbixProxyDataPage?>> provider)
            where TService : notnull
        {
            ArgumentNullException.ThrowIfNull(provider);
            return builder.WithServices<TBuilder, TService>("AddProvider", (options, services) => options.Providers.Add((configuration, cancellationToken)
                => ZabbixServiceDelegates.ReadAsync<TService, ZabbixProxyDataPage?>(services, (service, token) => provider(service, configuration, token), cancellationToken)));
        }

        /// <summary>
        /// Runs each task the server hands back, a remote command among them, with <paramref name="handler"/>, and uploads the
        /// result it returns, or nothing when it returns <see langword="null"/>: a check-now task has no result in Zabbix's
        /// protocol. The tasks run one at a time, in the order they arrived, apart from the exchange that brought them, as
        /// Zabbix's task manager runs them: a long command holds neither the uploads nor the server's connection, and the
        /// handler's token is the proxy's stopping. Without it, the proxy logs a task and leaves it unrun. A handler that
        /// throws is logged, and a remote command is reported as failed. A later <c>OnTask</c> replaces it.
        /// </summary>
        /// <param name="handler">Runs one task and returns its result, or <see langword="null"/> for a task that has none:
        /// <c>(task, ct) =&gt; tasks.RunAsync(task, ct)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnTask(Func<ZabbixProxyTask, CancellationToken, ValueTask<ZabbixProxyTaskResult?>> handler)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(handler);
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.TaskHandler = handler);
            return builder;
        }

        /// <summary>
        /// Runs each task the server hands back with <paramref name="handler"/>, which takes a service from the proxy's
        /// container, resolved for each task in a scope of its own that ends when the handler returns; otherwise as
        /// <c>OnTask(handler)</c>. A later <c>OnTask</c> replaces it.
        /// </summary>
        /// <typeparam name="TService">The service the handler takes.</typeparam>
        /// <param name="handler">Runs one task and returns its result, or <see langword="null"/> for a task that has none:
        /// <c>(ITaskRunner runner, ZabbixProxyTask task, CancellationToken ct) =&gt; runner.RunAsync(task, ct)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnTask<TService>(Func<TService, ZabbixProxyTask, CancellationToken, ValueTask<ZabbixProxyTaskResult?>> handler)
            where TService : notnull
        {
            ArgumentNullException.ThrowIfNull(handler);
            return builder.WithServices<TBuilder, TService>("OnTask", (options, services) => options.TaskHandler = (task, cancellationToken)
                => ZabbixServiceDelegates.ReadAsync<TService, ZabbixProxyTaskResult?>(services, (service, token) => handler(service, task, token), cancellationToken));
        }

        /// <summary>
        /// Answers the <c>zabbix.stats</c> requests for the internal statistics the proxy receives with the statistics
        /// <paramref name="handler"/> returns, written as the wire client reads them (<see cref="ZabbixWireJson"/>): their members
        /// and their additional fields are the reply's <c>data</c>. Without it, or when it answers <see langword="null"/> or throws,
        /// the reply is <c>success</c> with an empty <c>data</c>, and a failure is logged. A request for the queue is
        /// <c>OnQueue</c>'s. A later <c>OnStatistics</c> replaces it.
        /// </summary>
        /// <param name="handler">Takes the request and answers the proxy's statistics.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnStatistics(Func<ZabbixProxyStatisticsRequest, CancellationToken, ValueTask<ZabbixServerStatistics?>> handler)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(handler);
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.StatisticsHandler = handler);
            return builder;
        }

        /// <summary>
        /// Answers the <c>zabbix.stats</c> requests with the statistics <paramref name="handler"/> returns, which takes a service
        /// from the proxy's container, resolved for each request in a scope of its own that ends when the handler returns;
        /// otherwise as <c>OnStatistics(handler)</c>. A later <c>OnStatistics</c> replaces it.
        /// </summary>
        /// <typeparam name="TService">The service the handler takes.</typeparam>
        /// <param name="handler">Takes the service and the request, and answers the proxy's statistics.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnStatistics<TService>(Func<TService, ZabbixProxyStatisticsRequest, CancellationToken, ValueTask<ZabbixServerStatistics?>> handler)
            where TService : notnull
        {
            ArgumentNullException.ThrowIfNull(handler);
            return builder.WithServices<TBuilder, TService>("OnStatistics", (options, services) => options.StatisticsHandler = (request, cancellationToken)
                => ZabbixServiceDelegates.ReadAsync<TService, ZabbixServerStatistics?>(services, (service, token) => handler(service, request, token), cancellationToken));
        }

        /// <summary>
        /// Answers the <c>zabbix.stats</c> requests for the queue (<see cref="ZabbixProxyStatisticsType.Queue"/>) the proxy
        /// receives with the count <paramref name="handler"/> returns, the reply's <c>queue</c>, as the wire client's
        /// <c>GetQueueSizeAsync</c> reads it. Without it, or when it answers <see langword="null"/> or throws, the reply is
        /// <c>success</c> with an empty <c>data</c>, and a failure is logged. A later <c>OnQueue</c> replaces it.
        /// </summary>
        /// <param name="handler">Takes the request, whose <see cref="ZabbixProxyStatisticsRequest.From"/> and
        /// <see cref="ZabbixProxyStatisticsRequest.To"/> are the window, and answers how many items are overdue in it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnQueue(Func<ZabbixProxyStatisticsRequest, CancellationToken, ValueTask<long?>> handler)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(handler);
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.QueueHandler = handler);
            return builder;
        }

        /// <summary>
        /// Answers the <c>zabbix.stats</c> requests for the queue with the count <paramref name="handler"/> returns, which takes
        /// a service from the proxy's container, resolved for each request in a scope of its own that ends when the handler
        /// returns; otherwise as <c>OnQueue(handler)</c>. A later <c>OnQueue</c> replaces it.
        /// </summary>
        /// <typeparam name="TService">The service the handler takes.</typeparam>
        /// <param name="handler">Takes the service and the request, and answers how many items are overdue in its window.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnQueue<TService>(Func<TService, ZabbixProxyStatisticsRequest, CancellationToken, ValueTask<long?>> handler)
            where TService : notnull
        {
            ArgumentNullException.ThrowIfNull(handler);
            return builder.WithServices<TBuilder, TService>("OnQueue", (options, services) => options.QueueHandler = (request, cancellationToken)
                => ZabbixServiceDelegates.ReadAsync<TService, long?>(services, (service, token) => handler(service, request, token), cancellationToken));
        }

        /// <summary>
        /// Sets the protocol version the proxy announces, which a server must share: it configures only a proxy of its own
        /// major.minor. A passive proxy must have it, because no server message says the server's version; an active proxy
        /// announces 7.4.0 without it, and adopts the version a refusing server names.
        /// </summary>
        /// <param name="version">The server's version: <c>new Version(7, 4)</c>. Its major, minor and build are Zabbix's major, minor and patch.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="version"/> is <see langword="null"/>.</exception>
        public TBuilder WithVersion(Version version)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(version);
            string text = ZabbixComponentVersion.FromVersion(version).ToString();
            builder.Services.Configure<ZabbixProxyOptions>(builder.Name, options => options.Version = text);
            return builder;
        }

        /// <summary>
        /// Sets the protocol version the proxy announces, in Zabbix's spelling: <c>"7.4"</c>, <c>"8.0.0"</c> or
        /// <c>"8.0.0rc1"</c>, read as the <see cref="Version"/> Zabbix reads it as (8.0.0).
        /// </summary>
        /// <param name="version">The server's version: <c>major.minor[.patch]</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="version"/> isn't <c>major.minor[.patch]</c>.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="version"/> is <see langword="null"/>.</exception>
        public TBuilder WithVersion(string version)
        {
            ArgumentNullException.ThrowIfNull(version);
            if (!ZabbixComponentVersion.TryParse(version, CultureInfo.InvariantCulture, out ZabbixComponentVersion parsed))
                throw new ArgumentException($"\"{version}\" isn't a Zabbix version: major.minor[.patch], such as 7.4 or 8.0.0.", nameof(version));
            return builder.WithVersion(parsed.ToVersion());
        }

        /// <summary>Sets any of the proxy's options, in order with the other verbs.</summary>
        /// <param name="configure">Sets the options.</param>
        /// <returns>The builder.</returns>
        /// <example>
        /// <code language="csharp">
        /// builder.Configure(options => options.OfflineBuffer = TimeSpan.FromHours(24));
        /// </code>
        /// </example>
        public TBuilder Configure(Action<ZabbixProxyOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(builder.Name, configure);
            return builder;
        }

        /// <summary>
        /// Binds the proxy's options to a configuration section, in order with the other verbs: <c>Server</c>, <c>Version</c>,
        /// <c>OfflineBuffer</c>, the <c>Trapper</c> and <c>Connection</c> subsections and the rest, as
        /// <see cref="ZabbixProxyOptions"/> names them. One <c>Proxies:{name}</c> row serves both proxies. The section is read
        /// when the proxy is built.
        /// </summary>
        /// <param name="section">The proxy's section.</param>
        /// <returns>The builder.</returns>
        public TBuilder Bind(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(section);
            builder.Services.AddOptions<ZabbixProxyOptions>(builder.Name).Bind(section);
            return builder;
        }
    }

    /// <summary>
    /// Sets a handler that takes a service: the proxy's options, made when the proxy is built, reach the container, refuse a
    /// service it doesn't have, naming <paramref name="verb"/>, and give the handler the container to make a scope in.
    /// </summary>
    internal static TBuilder WithServices<TBuilder, TService>(this TBuilder builder, string verb, Action<ZabbixProxyOptions, IServiceProvider> configure)
        where TBuilder : IZabbixProxyBuilder
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptions<ZabbixProxyOptions>(builder.Name).Configure<IServiceProvider>((options, services) =>
        {
            ZabbixServiceDelegates.RequireFor<TService>(services, verb);
            configure(options, services);
        });
        return builder;
    }
}
