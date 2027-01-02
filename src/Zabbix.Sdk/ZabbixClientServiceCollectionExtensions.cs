// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;

namespace Community.Zabbix;

/// <summary>
/// Registers a <see cref="ZabbixClient"/> in a container: its named options, validated when the host starts, the named
/// <see cref="HttpClient"/> on one long-lived <see cref="SocketsHttpHandler"/> with the standard resilience handler, redaction,
/// metrics, the transport, and the client, which the container builds, shares and disposes: a caller's dispose leaves it
/// running. A named client is a keyed service, which <see cref="IZabbixClientFactory"/> returns by name.
/// <see cref="ZabbixClient.CreateBuilder"/> and the client's constructors build their client through the same registration,
/// in a container of its own.
/// </summary>
public static class ZabbixClientServiceCollectionExtensions
{
    /// <summary>
    /// Registers a client for every server <paramref name="configuration"/> declares under <see cref="ZabbixConfigurationSections.Clients"/>, by name, bound
    /// to its own subsection, and the unnamed client, injected as the plain type, from <see cref="ZabbixConfigurationSections.Client"/> when the
    /// document has that row. The section is read once here to learn the names, so a name added by a reload is not
    /// registered; everything under a name is bound, not copied, so its options monitor sees a reload, and what each
    /// consumer does with that is its own contract (for a client: <see cref="ZabbixClientOptions"/>, where only the
    /// <c>Resilience</c> words take effect live). The agents' and proxies' sections are bound by their own packages'
    /// roots (<see cref="ZabbixConfigurationSections"/>).
    /// </summary>
    /// <param name="services">The container.</param>
    /// <param name="configuration">
    /// The <c>Zabbix</c> section, or the host's whole configuration (<c>builder.Configuration</c>): a configuration that
    /// holds none of the document's maps but a <see cref="ZabbixConfigurationSections.Section"/> is read from that section, as the agent's
    /// and the proxy's roots read it.
    /// </param>
    /// <returns>The container, so that calls can be chained.</returns>
    /// <example>
    /// <code language="json">
    /// { "Zabbix": { "Clients": { "prod": { "Endpoint": "https://zbx.example/api_jsonrpc.php", "ApiToken": "..." } } } }
    /// </code>
    /// <code language="csharp">
    /// builder.Services.AddZabbixClients(
    ///     builder.Configuration.GetSection(ZabbixConfigurationSections.Section));
    /// // later, from the container
    /// ZabbixClient prod = services.GetRequiredService&lt;IZabbixClientFactory&gt;().CreateClient("prod");
    /// </code>
    /// </example>
    public static IServiceCollection AddZabbixClients(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        IConfiguration read = DocumentOf(configuration);
        foreach (IConfigurationSection server in read.GetSection(ZabbixConfigurationSections.Clients).GetChildren())
            services.AddZabbixClient(server.Key).Bind(server);
        if (read.GetSection(ZabbixConfigurationSections.Client) is { } unnamed && unnamed.Exists())
            services.AddZabbixClient().Bind(unnamed);

        return services;
    }

    // The host's whole configuration passed for the document would otherwise register nothing, and say so only when a
    // client is first resolved by its name (ZabbixConfigurationSections.Maps; Zabbix.Agent's roots apply the same rule).
    private static IConfiguration DocumentOf(IConfiguration configuration)
        => !ZabbixConfigurationSections.Maps.Any(map => configuration.GetSection(map).Exists())
           && configuration.GetSection(ZabbixConfigurationSections.Section) is { } section && section.Exists()
            ? section
            : configuration;

    /// <summary>
    /// Registers the unnamed client, which is also injected as plain <see cref="ZabbixClient"/>. The container shares the
    /// client: it disposes it, and a caller's dispose leaves it running.
    /// </summary>
    /// <param name="services">The container to register the client in.</param>
    /// <returns>The client's builder, whose verbs set it up.</returns>
    /// <example>
    /// <code language="csharp">
    /// builder.Services.AddZabbixClient()
    ///     .WithEndpoint("https://zabbix.example/")
    ///     .WithToken(token);
    /// </code>
    /// </example>
    public static IZabbixClientBuilder AddZabbixClient(this IServiceCollection services) => services.AddZabbixClient(Options.DefaultName);

    /// <summary>
    /// Registers a client named <paramref name="name"/>. Registering a name again continues setting up that client, as
    /// <c>AddHttpClient</c> does: the second call adds nothing to the HTTP pipeline, so the standard resilience handler is never
    /// stacked. The container shares the client: it disposes it, and a caller's dispose leaves it running.
    /// </summary>
    /// <param name="services">The container to register the client in.</param>
    /// <param name="name">The name; <see cref="Options.DefaultName"/> is the unnamed client.</param>
    /// <returns>The client's builder, whose verbs set it up.</returns>
    /// <example>
    /// <code language="csharp">
    /// builder.Services.AddZabbixClient("prod")
    ///     .WithEndpoint("https://zabbix.example/")
    ///     .WithToken(token)
    ///     .WithTimeout(ZabbixApiMethod.ConfigurationImport, TimeSpan.FromMinutes(5));
    /// // later, from the container
    /// ZabbixClient prod = services.GetRequiredService&lt;IZabbixClientFactory&gt;().CreateClient("prod");
    /// </code>
    /// </example>
    public static IZabbixClientBuilder AddZabbixClient(this IServiceCollection services, string name)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(name);

        var builder = new Registration(name, services);
        // The keyed root is registered exactly once per name, below; its presence says this name's pipeline exists.
        if (services.Any(descriptor => descriptor.IsKeyedService && descriptor.ServiceType == typeof(ZabbixClient) && Equals(descriptor.ServiceKey, name)))
            return builder;

        services.AddOptions<ZabbixClientOptions>(name).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ZabbixClientOptions>, ZabbixClientOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ZabbixClientOptions>, ZabbixCredentialValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ZabbixClientOptions>, ZabbixTimeoutsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddZabbixTelemetry();
        services.AddRedaction();
        services.TryAddSingleton<IZabbixClientFactory, ZabbixClientFactory>();
        // What the client's calls last met: its health check answers from it, and probes only when it's old.
        services.TryAddKeyedSingleton<ZabbixClientActivity>(name);

        // The credential is a keyed service: the builder's credential verbs replace this default, a file's ApiToken or
        // login, or anonymous without either (the options' validation refuses both at once).
        services.TryAddKeyedSingleton<ZabbixCredential>(name, (provider, key) =>
            provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(NameOf(key)) switch
            {
                { ApiToken: { Length: > 0 } token } => new ZabbixApiTokenCredential(token),
                { UserName: { Length: > 0 } user, Password: { Length: > 0 } password } => ZabbixCredential.FromLogin(user, password),
                _ => ZabbixCredential.Anonymous,
            });

        AddHttpPipeline(services, name);

        // Keyed by the client's name only: the client's own transport, and the seam the module's server-protocol session
        // logs in through. Never unkeyed: ZabbixClient.SendAsync is the one raw door (decisions.md, "One raw door").
        services.TryAddKeyedSingleton<IZabbixTransport>(name, static (provider, key) =>
        {
            string name = NameOf(key);
            ZabbixClientOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(name);
            Uri endpoint = ZabbixClientOptions.GetApiEndpoint(options.Endpoint ?? throw new OptionsValidationException(name, typeof(ZabbixClientOptions), [ZabbixClientOptions.EndpointRequired]));
            ZabbixCredential credential = provider.GetRequiredKeyedService<ZabbixCredential>(name);
            // Whatever registered the credential, none goes out in clear: the options' own validation sees only a file's
            // ApiToken, and this is where the credential and the endpoint first meet.
            if (!ReferenceEquals(credential, ZabbixCredential.Anonymous) && !ZabbixClientOptions.AllowsCredentialsTo(endpoint, options.AllowUnencryptedCredentials))
                throw new OptionsValidationException(name, typeof(ZabbixClientOptions), [ZabbixClientOptions.UnencryptedCredential]);
            return new JsonRpcTransport(
                name,
                ZabbixHttp.WithoutUserInfo(endpoint),
                provider.GetRequiredService<IHttpClientFactory>(),
                credential,
                new Dictionary<string, TimeSpan>(options.Timeouts, StringComparer.OrdinalIgnoreCase),
                options.WriteTimeout,
                // The API layer logs under its public type, as the wire logs under ZabbixWireClient: an operator's filter
                // never names an internal class.
                provider.GetRequiredService<ILoggerFactory>().CreateLogger<ZabbixClient>(),
                provider.GetRequiredService<ZabbixApiTelemetry>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredKeyedService<ZabbixClientActivity>(name),
                // a copy, so the options a monitor hands out later change no transport already built
                options.Batch is { BatchSize: null, FailurePolicy: ZabbixBatchFailurePolicy.Stop } ? null : options.Batch.Clone());
        });
        // The container holds the client through its owner, which releases it when the container is disposed; the client it
        // hands out is shared, so a caller's dispose leaves it running.
        services.TryAddKeyedSingleton(name, static (provider, key) =>
        {
            string name = NameOf(key);
            // The client's HTTP pipeline is built before the client, so the container (which releases what it created in
            // reverse order) releases the pipeline after the client, and the client's DisposeAsync can still log out.
            using (provider.GetRequiredService<IHttpClientFactory>().CreateClient(ZabbixHttp.GetClientName(name)))
            {
            }
            return new ZabbixClientOwner(new ZabbixClient(name, provider));
        });
        services.TryAddKeyedSingleton(name, static (provider, key) => provider.GetRequiredKeyedService<ZabbixClientOwner>(key).Client);

        // The unnamed client is the plain unkeyed service too, so the one-server case injects ZabbixClient; its transport
        // stays keyed (above).
        if (name == Options.DefaultName)
            services.TryAddSingleton(static provider => provider.GetRequiredKeyedService<ZabbixClient>(Options.DefaultName));

        return builder;
    }

    /// <summary>
    /// The client's named <see cref="HttpClient"/>: one long-lived <see cref="SocketsHttpHandler"/>, no client-wide deadline,
    /// the factory's request logging removed, the standard resilience handler with the retry gate and the per-method
    /// deadlines, the handler <c>AddResilience</c> adds to inside it, and the buffering handler innermost.
    /// </summary>
    private static void AddHttpPipeline(IServiceCollection services, string name)
    {
        // The SDK and its version on every request, after the application's name when it gives one, so the web server's log
        // tells these calls apart. Added first, so a ConfigureHttpClientBuilder that clears the header wins. The name is read
        // once, when the factory first builds this client's options, and not each time it hands out an HttpClient: the
        // client's logout runs while the container is being disposed, when nothing can be resolved from it.
        services.AddOptions<HttpClientFactoryOptions>(ZabbixHttp.GetClientName(name))
            .Configure<IOptionsMonitor<ZabbixClientOptions>>((factory, clients) =>
            {
                string? application = clients.Get(name).ApplicationName;
                factory.HttpClientActions.Add(client => ZabbixHttp.SetUserAgent(client.DefaultRequestHeaders.UserAgent, application));
            });
        services.AddHttpClient(ZabbixHttp.GetClientName(name))
            // No client-wide deadline: every deadline is the resilience handler's (attempt and total), and the body is
            // read inside them by the innermost handler below, so HttpClient.Timeout would only be a second, outer clock.
            .ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(provider =>
            {
                ZabbixClientOptions options = provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(name);
                var handler = new SocketsHttpHandler
                {
                    MaxConnectionsPerServer = options.MaxConnectionsPerServer > 0 ? options.MaxConnectionsPerServer : int.MaxValue,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5),                          // DNS rotation without handler rotation
                    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                    // A JSON-RPC endpoint never redirects. Followed, a 301 or 302 turns the POST into a GET without a
                    // body, whose answer then reads as "not JSON"; the redirect status is the caller's answer instead.
                    AllowAutoRedirect = false,
                    // Replies are repetitive JSON, a page of thousands of objects or of history, which a web server that
                    // compresses application/json sends at a fraction of its size. The reply bound counts the bytes after
                    // decompression (the buffering handler reads above this one), so a small reply can't expand past it.
                    AutomaticDecompression = DecompressionMethods.All,
                };
                // WithProxy, WithClientCertificate and ConfigureSocketsHttpHandler change this handler after the SDK's
                // settings, so a proxy or a certificate keeps the pooled lifetime, the redirect rule and the connection cap.
                foreach (Action<SocketsHttpHandler> change in provider.GetRequiredService<IOptionsMonitor<ZabbixHandlerChanges>>().Get(name).Changes)
                    change(handler);
                return handler;
            })
            // One primary handler for the client's lifetime: the socket cap is one pool, never fragmented by the
            // factory's rotation, without skipping the factory.
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan)
            // The factory's default request logging is removed for this client. At Trace it logs the request headers, and
            // although the message text shows "Authorization: *", the structured state carries the raw values
            // (Authorization=["Bearer …"]) on Microsoft.Extensions.Http 10.0.11, even with RedactLoggedHeaders(_ => true) in
            // place; the test "a token never renders" pins this. Any structured sink (OTLP, Seq) would ship
            // the token. The SDK's own events (ApiLog 4000-4007), the Polly events and System.Net.Http's own metrics and
            // spans still describe every exchange.
            .RemoveAllLoggers()
            // An application's ConfigureHttpClientDefaults may have put a resilience handler on every client, as Aspire's
            // service defaults do. Outside the gate, its stock predicate would send a write again after a 5xx or an
            // attempt timeout; removed here, the one handler below decides what is sent again, behind the gate. This is
            // what RemoveAllResilienceHandlers does, on the factory's stable API: that method is marked for evaluation only.
            .ConfigureAdditionalHttpMessageHandlers(static (handlers, _) =>
            {
                for (int i = handlers.Count - 1; i >= 0; i--)
                    if (handlers[i] is ResilienceHandler) handlers.RemoveAt(i);
            })
            .AddStandardResilienceHandler()
            .Configure(options =>
            {
                // Which outcomes are retried is the gate's (ZabbixApiRetryGate), joined below to whatever ShouldHandle the
                // caller's ConfigureResilience or Bind left, so a caller narrows the gate and never replaces it: a write
                // that may have reached the server is never sent twice. Until a caller sets one, it narrows nothing.
                options.Retry.ShouldHandle = ZabbixApiRetryGate.EveryOutcome;

                // A method named in ZabbixClientOptions.Timeouts and a write carry their own deadline (configuration.import
                // is not a microservice call); every other request keeps the configured ones, read when the request starts.
                options.AttemptTimeout.TimeoutGenerator = arguments => new(DeadlineOf(arguments.Context, options.AttemptTimeout.Timeout));
                options.TotalRequestTimeout.TimeoutGenerator = arguments => new(DeadlineOf(arguments.Context, options.TotalRequestTimeout.Timeout));
            });
        // After every Configure and Bind, and again on each reload: the gate in front of the caller's ShouldHandle.
        services.PostConfigure<HttpStandardResilienceOptions>(ZabbixHttp.GetResilienceName(name), static options => options.Retry.ShouldHandle = ZabbixApiRetryGate.Join(options.Retry.ShouldHandle));
        // Inside the standard handler, so a strategy AddResilience adds runs once for each attempt, as a handler
        // AddResilienceHandler adds after the standard one does; empty, it passes each request on.
        services.AddHttpClient(ZabbixHttp.GetClientName(name)).AddResilienceHandler(ZabbixHttp.AddedResilienceName, (pipeline, context) =>
        {
            foreach (Action<ResiliencePipelineBuilder<HttpResponseMessage>, ResilienceHandlerContext> strategy in context.GetOptions<ZabbixAddedResilience>(name).Strategies)
                strategy(pipeline, context);
        });
        // Innermost: the body is read under the attempt's token, so a stalled body is a timed-out attempt.
        services.AddHttpClient(ZabbixHttp.GetClientName(name)).AddHttpMessageHandler(provider =>
            new ZabbixResponseBufferingHandler(provider.GetRequiredService<IOptionsMonitor<ZabbixClientOptions>>().Get(name).MaxResponseContentBytes));
    }

    // A keyed registration is resolved by the client's name, the key every one of these was registered under.
    private static string NameOf(object? key) => key as string ?? throw new InvalidOperationException("A Zabbix client is resolved by its name.");

    // The builder over the application's container: the verbs write there, and the container builds the client.
    private sealed record Registration(string Name, IServiceCollection Services) : IZabbixClientBuilder;

    // A request's own deadline, else the configured one. A batch that holds methods without a deadline of their own waits
    // for its calls one after another: the deadlines its methods name, and the configured one for each other call, up to
    // the ceiling ZabbixHttp.BatchDeadlineOf keeps.
    private static TimeSpan DeadlineOf(ResilienceContext context, TimeSpan configured)
    {
        if (context.GetRequestMessage() is not { } request) return configured;
        if (request.Options.TryGetValue(ZabbixHttp.Deadline, out TimeSpan deadline)) return deadline;
        return request.Options.TryGetValue(ZabbixHttp.BatchDeadline, out (TimeSpan Named, TimeSpan Longest, int Unnamed) batch)
            ? ZabbixHttp.BatchDeadlineOf(batch.Named, batch.Longest, configured, batch.Unnamed)
            : configured;
    }
}
