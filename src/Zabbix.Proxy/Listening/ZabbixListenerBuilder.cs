// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Listening;

/// <summary>
/// Builds a <see cref="ZabbixListener"/> on Kestrel's socket transport, without a host: <see cref="ZabbixListener.CreateBuilder"/>
/// returns one. The verbs of <see cref="ZabbixListenerBuilderExtensions"/> say where it binds and what answers a request,
/// <see cref="ZabbixPeersBuilderExtensions"/>' who may connect, and <see cref="ZabbixConnectionBuilderExtensions"/>' how a
/// connection is protected and timed; <see cref="Build"/> checks its options and returns it.
/// </summary>
/// <remarks>
/// The builder holds a container of its own, <see cref="Services"/>, where it registers the listener with
/// <see cref="ZabbixListenerServiceCollectionExtensions.AddZabbixListener"/>, the registration an application with a host
/// makes. The listener it builds owns that container and disposes it. To bring a transport of your own, construct the
/// listener with it.
/// </remarks>
/// <example>
/// <code language="csharp">
/// Channel&lt;ZabbixValue&gt; values = Channel.CreateBounded&lt;ZabbixValue&gt;(
///     new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.Wait });
/// await using ZabbixListener listener = ZabbixListener.CreateBuilder()
///     .UseSocketTransport(10051)
///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
///     .OnRequest(new ZabbixTrapper(values.Writer).Handler)
///     .Build();
/// await listener.StartAsync();
/// </code>
/// </example>
public sealed class ZabbixListenerBuilder : IZabbixListenerBuilder
{
    private readonly ServiceCollection _services = [];
    private bool _built;

    /// <summary>A builder for a listener on port 10051 of every interface, until <c>UseSocketTransport</c> says otherwise.</summary>
    public ZabbixListenerBuilder() => _services.AddZabbixListener(Name);

    /// <summary>The listener's name in <see cref="Services"/>: <see cref="Options.DefaultName"/>, since it's the one listener there.</summary>
    public string Name => Options.DefaultName;

    /// <summary>
    /// The builder's own container. The verbs write the listener's options here, and the application can register what the
    /// listener uses from it: its logging, its clock and its meters.
    /// </summary>
    public IServiceCollection Services => _services;

    /// <summary>Makes the listener log through <paramref name="loggers"/>. Without it, the listener logs nowhere. A later call replaces it.</summary>
    /// <param name="loggers">The application's logger factory. The application keeps owning it.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="loggers"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Build"/> ran.</exception>
    public ZabbixListenerBuilder UseLogging(ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(loggers);
        ThrowIfBuilt();
        _services.Replace(ServiceDescriptor.Singleton(loggers));
        return this;
    }

    /// <summary>Makes the listener's deadlines run on <paramref name="time"/>, not the system's clock. A later call replaces it.</summary>
    /// <param name="time">The clock a connection's deadline runs on.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="time"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Build"/> ran.</exception>
    public ZabbixListenerBuilder UseTimeProvider(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        ThrowIfBuilt();
        _services.Replace(ServiceDescriptor.Singleton(time));
        return this;
    }

    /// <summary>Makes the listener count on the application's meters. Without it, the listener owns its meter. A later call replaces it.</summary>
    /// <param name="meters">The application's meter factory. The application keeps owning it.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="meters"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><see cref="Build"/> ran.</exception>
    public ZabbixListenerBuilder UseMeterFactory(IMeterFactory meters)
    {
        ArgumentNullException.ThrowIfNull(meters);
        ThrowIfBuilt();
        _services.Replace(ServiceDescriptor.Singleton(meters));
        return this;
    }

    /// <summary>
    /// Builds the listener: checks its options with the rules it checks when it starts, and returns it, not yet bound. The
    /// listener owns the builder's container and disposes it. <see cref="Build"/> runs once, and <see cref="Services"/> can't
    /// change after it.
    /// </summary>
    /// <returns>The listener, which you must dispose. <see cref="ZabbixListener.StartAsync"/> binds it and starts accepting.</returns>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Build"/> ran before, no <c>OnRequest</c> says what answers a request, or the options don't validate: the
    /// message says what to set, and the <see cref="OptionsValidationException"/> inside holds each failure.
    /// </exception>
    public ZabbixListener Build()
    {
        ThrowIfBuilt();
        _built = true;
        _services.MakeReadOnly();
        ServiceProvider container = _services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        bool owned = false;
        try
        {
            try
            {
                if (container.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get(Name).Conversation is null)
                    throw new InvalidOperationException("The listener can't be built as it's set: OnRequest says what answers a request.");
                container.GetService<IStartupValidator>()?.Validate();
            }
            catch (OptionsValidationException invalid)
            {
                throw new InvalidOperationException($"The listener can't be built as it's set: {invalid.Message}", invalid);
            }
            catch (AggregateException invalid) when (invalid.InnerExceptions.All(failure => failure is OptionsValidationException))
            {
                string message = string.Join("; ", invalid.InnerExceptions.Select(failure => failure.Message));
                throw new InvalidOperationException($"The listener can't be built as it's set: {message}", invalid);
            }
            ZabbixListener listener = container.GetRequiredKeyedService<ZabbixListener>(Name);
            listener.OwnContainer(container);
            owned = true;
            return listener;
        }
        finally
        {
            if (!owned) container.Dispose();
        }
    }

    private void ThrowIfBuilt()
    {
        if (_built) throw new InvalidOperationException("This builder has built its listener, which can't change. Create another builder for another listener.");
    }
}
