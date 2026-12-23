// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Community.Zabbix.Connector;
using Community.Zabbix.Hosting;
using Community.Zabbix.Listening;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Maps the endpoint a Zabbix connector posts its stream to: newline-delimited JSON, one item value or one event per line.
/// The SDK maps nothing by default; an application maps it where it wants it, in a <c>Microsoft.NET.Sdk.Web</c> project.
/// </summary>
/// <remarks>
/// A request is first admitted: a missing or wrong bearer token is answered 401, a peer outside the list 403, and the
/// server retries neither. The body is then read whole, and a bad line is answered 400 with <c>{"error":…}</c> before any
/// record is delivered, since the server doesn't retry a 400 and half a batch would make the loss partial and silent.
/// Then the records are delivered, to a channel or a handler, and the answer is 200 once they're taken, or 503 when they
/// can't be, which the server answers by sending the whole body again.
/// <para>Delivery is at least once, never exactly once. The server sends the whole body again on any answer outside
/// 200–204 and 400/401/403/404/405/415/422, and on a transport failure (<c>zbx_http_request_sync_perform</c>,
/// <c>src/libs/zbxhttp/http.c</c>), so records can arrive twice: a consumer de-duplicates by <c>itemid</c>, <c>clock</c>
/// and <c>ns</c>, or by <c>eventid</c>.</para>
/// <para>The endpoint stays out of the API description: its body is Zabbix's stream, not a contract of the application's.</para>
/// </remarks>
public static class ZabbixConnectorEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the connector's endpoint over the options <c>AddZabbixConnector</c> registered, and writes each record into
    /// <paramref name="sink"/>. <c>Wait</c> on a full channel paces the server and loses nothing; a drop policy loses and
    /// counts. A completed channel is answered 503, and the server sends the whole body again.
    /// </summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The path: <c>/zabbix/connector</c>.</param>
    /// <param name="sink">Where the records go.</param>
    /// <returns>The endpoint's builder, for the application's own conventions.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><c>AddZabbixConnector</c> registered no options.</exception>
    /// <exception cref="OptionsValidationException">The options name no admission rule: the endpoint fails closed.</exception>
    /// <example>
    /// <code language="csharp">
    /// builder.Services.AddZabbixConnector(builder.Configuration.GetSection("Zabbix:Connector"));
    /// WebApplication app = builder.Build();
    /// app.MapZabbixConnector("/zabbix/connector", records.Writer);
    /// </code>
    /// </example>
    public static ZabbixConnectorEndpointConventionBuilder MapZabbixConnector(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, ChannelWriter<ZabbixConnectorRecord> sink)
        => endpoints.MapZabbixConnector(pattern, Options.DefaultName, sink);

    /// <summary>Maps the endpoint of the connector registered as <paramref name="connectorName"/>, and writes each record into <paramref name="sink"/>.</summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The path: <c>/zabbix/connector</c>.</param>
    /// <param name="connectorName">The name <c>AddZabbixConnector</c> registered the options under.</param>
    /// <param name="sink">Where the records go.</param>
    /// <returns>The endpoint's builder, for the application's own conventions.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><c>AddZabbixConnector</c> registered no options under <paramref name="connectorName"/>.</exception>
    /// <exception cref="OptionsValidationException">The options name no admission rule: the endpoint fails closed.</exception>
    public static ZabbixConnectorEndpointConventionBuilder MapZabbixConnector(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, string connectorName, ChannelWriter<ZabbixConnectorRecord> sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        return Map(endpoints, pattern, Registered(endpoints, connectorName), Write(sink));
    }

    /// <summary>
    /// Maps the connector's endpoint with admission read once from <paramref name="options"/>, and writes each record into
    /// <paramref name="sink"/>. <c>AddZabbixConnector</c> with the other overloads reads the options for each request, so a
    /// reload reaches them.
    /// </summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The path: <c>/zabbix/connector</c>.</param>
    /// <param name="sink">Where the records go.</param>
    /// <param name="options">Who may post: a bearer token, a peer list, or an explicit <see cref="ZabbixConnectorOptions.AllowAnonymous"/>.</param>
    /// <returns>The endpoint's builder, for the application's own conventions.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> names none of the three, or its peer list doesn't parse: the endpoint fails closed.</exception>
    public static ZabbixConnectorEndpointConventionBuilder MapZabbixConnector(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, ChannelWriter<ZabbixConnectorRecord> sink, ZabbixConnectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(options);
        ZabbixConnectorAdmission admission = ZabbixConnectorAdmission.Of(options);
        return Map(endpoints, pattern, () => admission, Write(sink));
    }

    /// <summary>
    /// Maps the connector's endpoint over the options <c>AddZabbixConnector</c> registered, and hands each body's records to
    /// <paramref name="handler"/>. The answer is 200 once the handler returns, and 503 when it throws, which the server
    /// answers by sending the whole body again.
    /// </summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The path: <c>/zabbix/connector</c>.</param>
    /// <param name="handler">Takes a body's records, in order, with the request's cancellation.</param>
    /// <returns>The endpoint's builder, for the application's own conventions.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><c>AddZabbixConnector</c> registered no options.</exception>
    /// <exception cref="OptionsValidationException">The options name no admission rule: the endpoint fails closed.</exception>
    public static ZabbixConnectorEndpointConventionBuilder MapZabbixConnector(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern,
        Func<IReadOnlyList<ZabbixConnectorRecord>, CancellationToken, ValueTask> handler)
        => endpoints.MapZabbixConnector(pattern, Options.DefaultName, handler);

    /// <summary>Maps the endpoint of the connector registered as <paramref name="connectorName"/>, and hands each body's records to <paramref name="handler"/>.</summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The path: <c>/zabbix/connector</c>.</param>
    /// <param name="connectorName">The name <c>AddZabbixConnector</c> registered the options under.</param>
    /// <param name="handler">Takes a body's records, in order, with the request's cancellation.</param>
    /// <returns>The endpoint's builder, for the application's own conventions.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><c>AddZabbixConnector</c> registered no options under <paramref name="connectorName"/>.</exception>
    /// <exception cref="OptionsValidationException">The options name no admission rule: the endpoint fails closed.</exception>
    public static ZabbixConnectorEndpointConventionBuilder MapZabbixConnector(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, string connectorName,
        Func<IReadOnlyList<ZabbixConnectorRecord>, CancellationToken, ValueTask> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Map(endpoints, pattern, Registered(endpoints, connectorName), Handle((_, records, cancellationToken) => handler(records, cancellationToken)));
    }

    /// <summary>
    /// Maps the connector's endpoint over the options <c>AddZabbixConnector</c> registered, and hands each body's records to
    /// <paramref name="handler"/> with a service from the request's scope.
    /// </summary>
    /// <typeparam name="TService">The service the handler takes.</typeparam>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The path: <c>/zabbix/connector</c>.</param>
    /// <param name="handler">Takes the service and a body's records: <c>(OrdersDb db, IReadOnlyList&lt;ZabbixConnectorRecord&gt; records, CancellationToken ct) =&gt; db.SaveAsync(records, ct)</c>.</param>
    /// <returns>The endpoint's builder, for the application's own conventions.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><c>AddZabbixConnector</c> registered no options, or the container has no <typeparamref name="TService"/>.</exception>
    /// <exception cref="OptionsValidationException">The options name no admission rule: the endpoint fails closed.</exception>
    public static ZabbixConnectorEndpointConventionBuilder MapZabbixConnector<TService>(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern,
        Func<TService, IReadOnlyList<ZabbixConnectorRecord>, CancellationToken, ValueTask> handler)
        where TService : notnull
        => endpoints.MapZabbixConnector(pattern, Options.DefaultName, handler);

    /// <summary>
    /// Maps the endpoint of the connector registered as <paramref name="connectorName"/>, and hands each body's records to
    /// <paramref name="handler"/> with a service from the request's scope.
    /// </summary>
    /// <typeparam name="TService">The service the handler takes.</typeparam>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The path: <c>/zabbix/connector</c>.</param>
    /// <param name="connectorName">The name <c>AddZabbixConnector</c> registered the options under.</param>
    /// <param name="handler">Takes the service and a body's records.</param>
    /// <returns>The endpoint's builder, for the application's own conventions.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><c>AddZabbixConnector</c> registered no options under <paramref name="connectorName"/>, or the container has no <typeparamref name="TService"/>.</exception>
    /// <exception cref="OptionsValidationException">The options name no admission rule: the endpoint fails closed.</exception>
    public static ZabbixConnectorEndpointConventionBuilder MapZabbixConnector<TService>(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, string connectorName,
        Func<TService, IReadOnlyList<ZabbixConnectorRecord>, CancellationToken, ValueTask> handler)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(handler);
        Func<ZabbixConnectorAdmission> admission = Registered(endpoints, connectorName);
        ZabbixServiceDelegates.RequireFor<TService>(endpoints.ServiceProvider, "MapZabbixConnector");
        // The request's own services are its scope: a scoped service lives for the request and is released with it.
        return Map(endpoints, pattern, admission, Handle((http, records, cancellationToken) => handler(http.RequestServices.GetRequiredService<TService>(), records, cancellationToken)));
    }

    // The options AddZabbixConnector registered under the name, read for each request; read once here, so options that
    // name no admission rule refuse the mapping as they refuse the host's start.
    private static Func<ZabbixConnectorAdmission> Registered(IEndpointRouteBuilder endpoints, string connectorName)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(connectorName);
        ZabbixConnectorRegistration registration = endpoints.ServiceProvider.GetKeyedService<ZabbixConnectorRegistration>(connectorName)
            ?? throw new InvalidOperationException(connectorName.Length == 0
                ? "MapZabbixConnector needs the connector's options: call services.AddZabbixConnector(…) when the application registers its services."
                : $"MapZabbixConnector needs the options of the connector '{connectorName}': call services.AddZabbixConnector(\"{connectorName}\", …) when the application registers its services.");
        _ = registration.Admission();
        return registration.Admission;
    }

    private static ZabbixConnectorEndpointConventionBuilder Map(IEndpointRouteBuilder endpoints, string pattern, Func<ZabbixConnectorAdmission> admission, ZabbixConnectorEndpoint.Delivery deliver)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);
        // The RequestDelegate overload: the delegate-parameter form reflects over the handler and is not AOT-safe.
        IEndpointConventionBuilder endpoint = endpoints.MapPost(pattern, ZabbixConnectorEndpoint.Create(admission, deliver));
        endpoint.ExcludeFromDescription();
        return new ZabbixConnectorEndpointConventionBuilder(endpoint);
    }

    private static ZabbixConnectorEndpoint.Delivery Write(ChannelWriter<ZabbixConnectorRecord> sink)
        => async (http, records, logger) =>
        {
            int taken = 0;
            try
            {
                foreach (ZabbixConnectorRecord record in records)
                {
                    await sink.WriteAsync(record, http.RequestAborted).ConfigureAwait(false);
                    taken++;
                }
                return null;
            }
            catch (ChannelClosedException)
            {
                ListenerLog.ConnectorSinkClosed(logger, taken, records.Count);
                return "the receiver is not taking records";
            }
        };

    private static ZabbixConnectorEndpoint.Delivery Handle(Func<HttpContext, IReadOnlyList<ZabbixConnectorRecord>, CancellationToken, ValueTask> handler)
        => async (http, records, logger) =>
        {
            try
            {
                await handler(http, records, http.RequestAborted).ConfigureAwait(false);
                return null;
            }
            catch (Exception failure) when (!(failure is OperationCanceledException && http.RequestAborted.IsCancellationRequested))
            {
                // The answer says only that the records weren't taken: the exception's message is the application's, and
                // the server logs what it reads.
                ListenerLog.ConnectorHandlerFailed(logger, failure, records.Count);
                return "the receiver did not take the records";
            }
        };
}
