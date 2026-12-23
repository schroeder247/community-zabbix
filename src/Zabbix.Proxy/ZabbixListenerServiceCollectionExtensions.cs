// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix.Listening;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Registers a <see cref="ZabbixListener"/> in an application's host: its named options, validated by the listener's own
/// rules when the host starts, and the listener, which the container builds from them, hosts, shares and disposes. A named
/// listener is a keyed service. <see cref="ZabbixListener.CreateBuilder"/> builds its listener through the same
/// registration, in a container of its own. It registers the logging, the meters and the clock the listener is built with,
/// each only when the container has none, as <c>AddHttpClient</c> does.
/// </summary>
/// <remarks>
/// The container owns the listener it hands out: a caller's <c>Dispose</c> leaves it running, and the container disposes
/// it when it's disposed, as disposing an <c>HttpClient</c> from <c>IHttpClientFactory</c> leaves its handler. A passive
/// agent, a proxy and a push agent's trapper each have a listener of their own: register a listener for an answer of yours,
/// such as a <see cref="ZabbixTrapper"/> over a channel your code reads.
/// </remarks>
public static class ZabbixListenerServiceCollectionExtensions
{
    /// <summary>
    /// Registers a listener named <paramref name="name"/>, which the host binds at start and closes at stop. Registering a
    /// name again continues setting up that listener, as <c>AddHttpClient</c> does. Its <c>OnRequest</c> says what answers a
    /// request; you must set it.
    /// </summary>
    /// <param name="services">The container to register the listener in.</param>
    /// <param name="name">The listener's name: the name of its options, and the key it's registered under.</param>
    /// <returns>The listener's builder, whose verbs set it up.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code language="csharp">
    /// Channel&lt;ZabbixValue&gt; values = Channel.CreateBounded&lt;ZabbixValue&gt;(10_000);
    /// builder.Services.AddZabbixListener("intake")
    ///     .ListenAnyIP(10051)
    ///     .AllowPeer(IPNetwork.Parse("10.0.0.0/8"))
    ///     .OnRequest(new ZabbixTrapper(values.Writer).Handler);
    /// </code>
    /// </example>
    public static IZabbixListenerBuilder AddZabbixListener(this IServiceCollection services, string name)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(name);

        var builder = new Registration(name, services);
        // The keyed listener is registered exactly once per name, below; its presence says this name is registered.
        if (services.Any(descriptor => descriptor.IsKeyedService && descriptor.ServiceType == typeof(ZabbixListener) && Equals(descriptor.ServiceKey, name)))
            return builder;

        // What the listener is built with is registered with it, as AddHttpClient registers what it uses: a listener a
        // container builds always counts on that container's meters, never on a meter of its own.
        services.AddLogging();
        services.AddMetrics();
        services.TryAddSingleton(TimeProvider.System);
        services.AddZabbixSocketTransport();
        services.AddOptions<ZabbixListenerOptions>(name).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ZabbixListenerOptions>, ZabbixListenerOptionsValidator>());
        // The container holds the listener through its owner, which releases it when the container is disposed; the
        // listener it hands out is shared, so a caller's dispose leaves it running. The host runs its phases.
        services.AddKeyedSingleton(name, static (provider, key) => new ZabbixListenerOwner(Create(provider, NameOf(key))));
        services.AddKeyedSingleton(name, static (provider, key) => provider.GetRequiredKeyedService<ZabbixListenerOwner>(key).Listener);
        services.AddSingleton<IHostedService>(provider => provider.GetRequiredKeyedService<ZabbixListener>(name));
        return builder;
    }

    // The listener's own constructor, from the named options and what OnRequest or OnConnection set in them.
    private static ZabbixListener Create(IServiceProvider provider, string name)
    {
        ZabbixListenerOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixListenerOptions>>().Get(name);
        ZabbixConversationCallback conversation = options.Conversation
            ?? throw new InvalidOperationException($"The listener '{name}' can't be built as it's set: OnRequest or OnConnection says what answers a request.");
        return new ZabbixListener(options, conversation, provider.GetRequiredKeyedService<IConnectionListenerFactory>(ZabbixListener.TransportKey),
            provider.GetRequiredService<ILoggerFactory>(), provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<IMeterFactory>())
        {
            Owner = $"the listener '{name}'",
        };
    }

    // A keyed registration is resolved by the listener's name, the key it was registered under.
    private static string NameOf(object? key) => key as string ?? throw new InvalidOperationException("A listener is resolved by its name.");

    // The builder over the application's container: the verbs write there, and the container builds the listener.
    private sealed record Registration(string Name, IServiceCollection Services) : IZabbixListenerBuilder;
}
