// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs of a listener's builder, the same on the builder <see cref="ZabbixListener.CreateBuilder"/> returns
/// and on the one <see cref="ZabbixListenerServiceCollectionExtensions.AddZabbixListener"/> returns: where it binds, what
/// answers a request, and any of its options. Each verb writes the listener's named options, which apply in the order of
/// the calls, and returns the builder it was called on. The verbs that say who may connect are
/// <see cref="ZabbixPeersBuilderExtensions"/>', and the ones that protect and time a connection
/// <see cref="ZabbixConnectionBuilderExtensions"/>'.
/// </summary>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixListenerBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixListenerBuilder
    {
        /// <summary>Binds Kestrel's socket transport on <paramref name="endPoint"/>. A later call replaces it.</summary>
        /// <param name="endPoint">The address and port; port <c>0</c> lets the platform pick one.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="endPoint"/> is <see langword="null"/>.</exception>
        public TBuilder UseSocketTransport(IPEndPoint endPoint)
        {
            ArgumentNullException.ThrowIfNull(endPoint);
            string address = endPoint.Address.ToString();
            int port = endPoint.Port;
            return builder.Configure(options =>
            {
                options.Address = address;
                options.Port = port;
            });
        }

        /// <summary>Binds Kestrel's socket transport on <paramref name="port"/> of every interface. A later call replaces it.</summary>
        /// <param name="port">The port; <c>0</c> lets the platform pick one.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> isn't 0 to 65535.</exception>
        public TBuilder UseSocketTransport(int port)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(port);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
            return builder.UseSocketTransport(new IPEndPoint(IPAddress.Any, port));
        }

        /// <summary>
        /// Answers each connection's request with <paramref name="handler"/>: one frame in, one frame out, as a trapper and a
        /// passive agent answer. A handler that throws is answered <c>failed</c>. A later <c>OnRequest</c> replaces it.
        /// </summary>
        /// <param name="handler">The reply's payload for a request: <c>new ZabbixTrapper(values.Writer).Handler</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnRequest(Func<ZabbixRequest, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            return builder.OnRequest(ZabbixConversationContext.Reply(handler));
        }

        /// <summary>
        /// Hands each connection, after its first frame, to <paramref name="conversation"/>, which reads and writes the frames
        /// that follow, as a passive proxy's conversations with its server go. A later <c>OnRequest</c> replaces it.
        /// </summary>
        /// <param name="conversation">The connection: its request, and the frames after it, both ways.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="conversation"/> is <see langword="null"/>.</exception>
        public TBuilder OnRequest(Func<ZabbixConversationContext, CancellationToken, ValueTask> conversation)
        {
            ArgumentNullException.ThrowIfNull(conversation);
            return builder.Configure(options => options.Conversation = conversation);
        }

        /// <summary>
        /// Answers each connection's request with <paramref name="handler"/>, which takes a service from the listener's
        /// container, resolved for each request in a scope of its own that ends when the handler returns; otherwise as
        /// <c>OnRequest(handler)</c>. A later <c>OnRequest</c> replaces it.
        /// </summary>
        /// <typeparam name="TService">The service the handler takes.</typeparam>
        /// <param name="handler">The reply's payload for a request: <c>(IntakeQueue queue, ZabbixRequest request, CancellationToken ct) =&gt; queue.TakeAsync(request, ct)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        public TBuilder OnRequest<TService>(Func<TService, ZabbixRequest, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> handler)
            where TService : notnull
        {
            ArgumentNullException.ThrowIfNull(handler);
            return builder.OnConversation<TBuilder, TService>(services => ZabbixConversationContext.Reply((request, cancellationToken)
                => ZabbixServiceDelegates.ReadAsync<TService, ReadOnlyMemory<byte>>(services, (service, token) => handler(service, request, token), cancellationToken)));
        }

        /// <summary>
        /// Hands each connection, after its first frame, to <paramref name="conversation"/>, which takes a service from the
        /// listener's container, resolved for each connection in a scope of its own that ends when the conversation does;
        /// otherwise as <c>OnRequest(conversation)</c>. A later <c>OnRequest</c> replaces it.
        /// </summary>
        /// <typeparam name="TService">The service the conversation takes.</typeparam>
        /// <param name="conversation">The service, and the connection: its request, and the frames after it, both ways.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="conversation"/> is <see langword="null"/>.</exception>
        public TBuilder OnRequest<TService>(Func<TService, ZabbixConversationContext, CancellationToken, ValueTask> conversation)
            where TService : notnull
        {
            ArgumentNullException.ThrowIfNull(conversation);
            return builder.OnConversation<TBuilder, TService>(services => async (context, cancellationToken) =>
            {
                AsyncServiceScope scope = services.CreateAsyncScope();
                await using (scope.ConfigureAwait(false))
                    await conversation(scope.ServiceProvider.GetRequiredService<TService>(), context, cancellationToken).ConfigureAwait(false);
            });
        }

        /// <summary>Sets any of the listener's options, in order with the other verbs.</summary>
        /// <param name="configure">Sets the options.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Configure(options => options.MaxConcurrentConnections = 1024);
        /// </code>
        /// </example>
        public TBuilder Configure(Action<ZabbixListenerOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(builder.Name, configure);
            return builder;
        }

        /// <summary>
        /// Binds the listener's options to a configuration section, in order with the other verbs: <c>Address</c>,
        /// <c>Port</c>, <c>AllowedPeers</c>, <c>TlsAccept</c>, the <c>Tls</c> subsection and the rest, as
        /// <see cref="ZabbixListenerOptions"/> names them. The section is read when the listener is built.
        /// </summary>
        /// <param name="section">The listener's section.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="section"/> is <see langword="null"/>.</exception>
        public TBuilder Bind(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(section);
            builder.Services.AddOptions<ZabbixListenerOptions>(builder.Name).Bind(section);
            return builder;
        }
    }

    // A conversation that takes a service: the listener's options, made when the listener is built, reach the container,
    // refuse a service it doesn't have, and give the conversation the container to make a scope in.
    private static TBuilder OnConversation<TBuilder, TService>(this TBuilder builder, Func<IServiceProvider, Func<ZabbixConversationContext, CancellationToken, ValueTask>> conversation)
        where TBuilder : IZabbixListenerBuilder
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptions<ZabbixListenerOptions>(builder.Name).Configure<IServiceProvider>((options, services) =>
        {
            ZabbixServiceDelegates.RequireFor<TService>(services, "OnRequest");
            options.Conversation = conversation(services);
        });
        return builder;
    }
}
