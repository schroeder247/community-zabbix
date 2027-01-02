// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Builds a <see cref="ZabbixClient"/> with more than an address and a credential to set, without a host:
/// <see cref="ZabbixClient.CreateBuilder"/> returns one. The verbs of <see cref="ZabbixClientBuilderExtensions"/> set the client up,
/// and <see cref="Build"/> validates its options and returns it. A client with only an address and a token needs no builder:
/// <c>new ZabbixClient("https://zabbix.example/", token)</c>.
/// </summary>
/// <remarks>
/// The builder holds a container of its own, <see cref="Services"/>, where it registers the client with
/// <see cref="ZabbixClientServiceCollectionExtensions.AddZabbixClient(IServiceCollection, string)"/>, the registration an application with
/// a host makes, so the client has the same HTTP pipeline and resilience either way. The client it returns owns that container
/// and disposes it.
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using ZabbixClient zabbix = ZabbixClient.CreateBuilder()
///     .WithEndpoint("https://zabbix.example/")
///     .WithToken(token)
///     .WithMaxConnectionsPerServer(20)
///     .ConfigureResilience(resilience =&gt; resilience.Retry.MaxRetryAttempts = 5)
///     .UseLogging(loggers)
///     .Build();
/// </code>
/// </example>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public sealed class ZabbixClientBuilder : IZabbixClientBuilder
{
    private string DebuggerDisplay => $"{nameof(ZabbixClientBuilder)} {(Name.Length == 0 ? "(unnamed)" : Name)}";

    private readonly ServiceCollection _services = [];
    private bool _built;

    /// <summary>A builder with nothing set. The client it builds needs an endpoint, which <c>WithEndpoint</c> or <c>Bind</c> sets.</summary>
    public ZabbixClientBuilder() => _services.AddZabbixClient(Name);

    /// <summary>The client's name in <see cref="Services"/>: <see cref="Options.DefaultName"/>, since it's the one client there.</summary>
    public string Name => Options.DefaultName;

    /// <summary>
    /// The builder's own container. The verbs write the client's registrations here, and the application can register what
    /// the client resolves from it, such as a service a credential reads.
    /// </summary>
    public IServiceCollection Services => _services;

    /// <summary>
    /// Makes the client log through <paramref name="loggers"/>. Without it, the client logs nowhere; its traces and metrics still
    /// flow. A later call replaces it.
    /// </summary>
    /// <param name="loggers">The application's logger factory. The application keeps owning it.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="loggers"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Build"/> ran.</exception>
    public ZabbixClientBuilder UseLogging(ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(loggers);
        _services.Replace(ServiceDescriptor.Singleton(loggers));
        return this;
    }

    /// <summary>
    /// Makes the client read <paramref name="time"/>, not the system's clock: its deadlines, session renewals and watchers run on
    /// it. A later call replaces it.
    /// </summary>
    /// <param name="time">The clock the client reads.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="time"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Build"/> ran.</exception>
    public ZabbixClientBuilder UseTimeProvider(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _services.Replace(ServiceDescriptor.Singleton(time));
        return this;
    }

    /// <summary>
    /// Makes the client count on the application's meters: its instruments are created on <paramref name="meters"/>. Without
    /// it, the client's container owns its meters. A later call replaces it.
    /// </summary>
    /// <param name="meters">The application's meter factory. The application keeps owning it.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="meters"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Build"/> ran.</exception>
    public ZabbixClientBuilder UseMeterFactory(IMeterFactory meters)
    {
        ArgumentNullException.ThrowIfNull(meters);
        _services.Replace(ServiceDescriptor.Singleton(meters));
        return this;
    }

    /// <summary>
    /// Builds the client: checks its options with the rules a host checks at start, and returns it. The client owns the builder's
    /// container and disposes it. <see cref="Build"/> runs once, and <see cref="Services"/> can't change after it.
    /// </summary>
    /// <returns>The client, which you must dispose.</returns>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Build"/> ran before, the options don't validate, or a service <see cref="Services"/> registered can't be
    /// built: the message says what to set, and the exception inside, an <see cref="OptionsValidationException"/> for the
    /// options, holds each failure.
    /// </exception>
    public ZabbixClient Build()
    {
        if (_built) throw new InvalidOperationException("This builder has built its client. Create another builder for another client.");
        _built = true;
        return ZabbixOptionsCheck.Build("The client", Compose, container =>
        {
            ZabbixClient client = container.GetRequiredKeyedService<ZabbixClient>(Name);
            client.OwnContainer(container);
            return client;
        });
    }

    /// <summary>
    /// The container a constructor builds its client from: the same registration and the same verbs as a builder's, checked as
    /// <see cref="Build"/> checks them. The options' failure is the constructor's argument's: the endpoint, which the
    /// credential's rules are checked against.
    /// </summary>
    /// <param name="endpoint">The frontend's address or the JSON-RPC endpoint.</param>
    /// <param name="credential">The client's credential.</param>
    /// <returns>The container, which the client owns.</returns>
    /// <exception cref="ArgumentException">The options don't validate; the inner <see cref="OptionsValidationException"/> holds each failure.</exception>
    internal static ServiceProvider Compose(Uri endpoint, ZabbixCredential credential)
    {
        ZabbixClientBuilder builder = new ZabbixClientBuilder().WithEndpoint(endpoint).WithCredential(credential);
        return ZabbixOptionsCheck.Build(builder.Compose, static container => container,
            static failure => failure is OptionsValidationException invalid ? ZabbixOptionsCheck.InvalidArgument(nameof(endpoint), invalid) : failure);
    }

    /// <summary>The container a constructor that takes options builds its client from, checked as <see cref="Build"/> checks it.</summary>
    /// <param name="endpoint">The address, in place of the options'; <see langword="null"/> for the options' own.</param>
    /// <param name="credential">The credential given in code; <see langword="null"/> for the options' own.</param>
    /// <param name="options">The client's options, copied.</param>
    /// <param name="loggers">Where to log; nowhere when <see langword="null"/>.</param>
    /// <param name="time">The clock; the system's when <see langword="null"/>.</param>
    /// <param name="meters">The application's meters; the container's own when <see langword="null"/>.</param>
    /// <returns>The container, which the client owns.</returns>
    /// <exception cref="ArgumentException">The options don't validate; the inner <see cref="OptionsValidationException"/> holds each failure.</exception>
    internal static ServiceProvider Compose(Uri? endpoint, ZabbixCredential? credential, ZabbixClientOptions options, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
    {
        ArgumentNullException.ThrowIfNull(options);
        var builder = new ZabbixClientBuilder();
        builder._services.Configure<ZabbixClientOptions>(builder.Name, options.CopyTo);
        if (endpoint is not null) builder.WithEndpoint(endpoint);
        if (credential is not null) builder.WithCredential(credential);
        if (loggers is not null) builder.UseLogging(loggers);
        if (time is not null) builder.UseTimeProvider(time);
        if (meters is not null) builder.UseMeterFactory(meters);
        return ZabbixOptionsCheck.Build(builder.Compose, static container => container,
            static failure => failure is OptionsValidationException invalid ? ZabbixOptionsCheck.InvalidArgument(nameof(options), invalid) : failure);
    }

    // The builder's container, which checks every registration it can construct; the one Build() core checks the options it
    // validates on start, and releases the container when they fail.
    private ServiceProvider Compose()
    {
        _services.MakeReadOnly();
        return _services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
