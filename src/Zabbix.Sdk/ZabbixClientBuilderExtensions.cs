// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs of an API client's builder, the same on the builder <see cref="ZabbixClient.CreateBuilder"/> returns and
/// on the one <see cref="ZabbixClientServiceCollectionExtensions.AddZabbixClient(IServiceCollection, string)"/> returns. Each verb writes
/// the client's named registrations, which apply in the order of the calls, and returns the builder it was called on.
/// </summary>
/// <remarks>
/// The options keep the text that configuration spells, so <see cref="Bind"/> can fill them. <see cref="WithToken"/>,
/// <see cref="WithLogin"/> and <c>WithCredential</c> set the one credential, and a later one replaces an earlier one.
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixClientBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixClientBuilder
    {
        /// <summary>Sets where the server is: the web frontend's address, or the API's JSON-RPC endpoint.</summary>
        /// <param name="endpoint">
        /// The frontend's address, such as <c>https://zabbix.example/</c>, or the endpoint, <c>https://zabbix.example/api_jsonrpc.php</c>
        /// (<see cref="ZabbixClientOptions.GetApiEndpoint"/>).
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="endpoint"/> isn't an absolute address.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is <see langword="null"/>.</exception>
        public TBuilder WithEndpoint(Uri endpoint)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(endpoint);
            if (!endpoint.IsAbsoluteUri) throw new ArgumentException("The endpoint is an absolute address, such as https://zabbix.example/.", nameof(endpoint));
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.Endpoint = endpoint);
            return builder;
        }

        /// <summary>Sets where the server is: the web frontend's address, or the API's JSON-RPC endpoint.</summary>
        /// <param name="endpoint">
        /// The frontend's address, such as <c>https://zabbix.example/</c>, or the endpoint, <c>https://zabbix.example/api_jsonrpc.php</c>
        /// (<see cref="ZabbixClientOptions.GetApiEndpoint"/>).
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="endpoint"/> is empty.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is <see langword="null"/>.</exception>
        /// <exception cref="UriFormatException"><paramref name="endpoint"/> isn't an absolute address.</exception>
        public TBuilder WithEndpoint([StringSyntax(StringSyntaxAttribute.Uri)] string endpoint)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
            return builder.WithEndpoint(new Uri(endpoint, UriKind.Absolute));
        }

        /// <summary>
        /// Sends an API token (<em>Users, API tokens</em> in the frontend) with every call, as <c>Authorization: Bearer</c>. The
        /// token is the client's credential: a later <see cref="WithToken"/>, <see cref="WithLogin"/> or
        /// <c>WithCredential</c> replaces it. It's never logged.
        /// </summary>
        /// <param name="token">The API token.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="token"/> is empty, or holds whitespace or a control character.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="token"/> is <see langword="null"/>.</exception>
        public TBuilder WithToken([ZabbixSecret] string token)
            => builder.WithCredential(ZabbixCredential.FromApiToken(token));

        /// <summary>
        /// Logs in with a user's name and password (<c>user.login</c>) on the first call that needs a session, and again when the
        /// server ends it. The login is the client's credential: a later <see cref="WithToken"/>, <see cref="WithLogin"/> or
        /// <c>WithCredential</c> replaces it.
        /// </summary>
        /// <param name="login">The user's name and password; only those two are read.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">The user's name or password is empty.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="login"/> is <see langword="null"/>.</exception>
        public TBuilder WithLogin(NetworkCredential login)
        {
            ArgumentNullException.ThrowIfNull(login);
            return builder.WithCredential(ZabbixCredential.FromLogin(login.UserName, login.Password));
        }

        /// <summary>
        /// Gives the client <paramref name="credential"/>: your own, such as one that reads a vault, or
        /// <see cref="ZabbixCredential.Anonymous"/>, which sends no token. A later <see cref="WithToken"/>,
        /// <see cref="WithLogin"/> or <c>WithCredential</c> replaces it. Giving the options'
        /// <see cref="ZabbixClientOptions.ApiToken"/> too fails validation: they're two credentials for one client.
        /// </summary>
        /// <param name="credential">How the client's requests prove who they are. It stays yours: the client never disposes it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="credential"/> is <see langword="null"/>.</exception>
        public TBuilder WithCredential(ZabbixCredential credential)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(credential);
            Give(builder, new ZabbixCredentialInCode(credential), ServiceDescriptor.KeyedSingleton<ZabbixCredential>(builder.Name, credential));
            return builder;
        }

        /// <summary>
        /// Gives the client the credential <paramref name="credential"/> builds from the container, such as a session whose
        /// password comes from a secret store the container holds. A later credential verb replaces it, and giving the options'
        /// <see cref="ZabbixClientOptions.ApiToken"/> too fails validation.
        /// </summary>
        /// <param name="credential">Builds the credential, once, when the client is first resolved.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="credential"/> is <see langword="null"/>.</exception>
        public TBuilder WithCredential(Func<IServiceProvider, ZabbixCredential> credential)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(credential);
            Give(builder, new ZabbixCredentialInCode(null), ServiceDescriptor.KeyedSingleton<ZabbixCredential>(builder.Name, (provider, _) => credential(provider)));
            return builder;
        }

        /// <summary>
        /// Lets the credential go over plain <c>http</c> to a host that isn't a loopback host, where it crosses the network in clear
        /// on every call (<see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/>). Without it, such a client doesn't validate.
        /// </summary>
        /// <returns>The builder.</returns>
        public TBuilder AllowUnencryptedCredentials()
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.AllowUnencryptedCredentials = true);
            return builder;
        }

        /// <summary>Sets where the web frontend is, when it isn't at the endpoint's folder: where its page links open (<see cref="ZabbixClientOptions.FrontendUri"/>).</summary>
        /// <param name="frontend">The folder that holds <c>zabbix.php</c>, such as <c>https://zabbix.example/</c>: absolute, <c>http</c> or <c>https</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="frontend"/> is <see langword="null"/>.</exception>
        public TBuilder WithFrontend(Uri frontend)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(frontend);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.FrontendUri = frontend);
            return builder;
        }

        /// <summary>Sets how many connections the client holds open to the server at most (<see cref="ZabbixClientOptions.MaxConnectionsPerServer"/>).</summary>
        /// <param name="maxConnectionsPerServer">The most connections; 100 unless set, and 0 for the platform's default.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithMaxConnectionsPerServer(int maxConnectionsPerServer)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.MaxConnectionsPerServer = maxConnectionsPerServer);
            return builder;
        }

        /// <summary>Sets the largest reply the client reads, in bytes: a larger one fails its call (<see cref="ZabbixClientOptions.MaxResponseContentBytes"/>).</summary>
        /// <param name="maxResponseContentBytes">The most bytes one reply may hold; 16 MiB unless set, and at most 64 MiB.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithMaxResponseContentBytes(long maxResponseContentBytes)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.MaxResponseContentBytes = maxResponseContentBytes);
            return builder;
        }

        /// <summary>
        /// Splits every call over several objects into calls of at most <paramref name="batchSize"/> objects, unless the call
        /// or its query says otherwise (<see cref="ZabbixClientOptions.Batch"/>). 1 sends one object a call.
        /// </summary>
        /// <param name="batchSize">The most objects one call sends; at least 1.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSize"/> is below 1.</exception>
        public TBuilder WithBatchSize(int batchSize)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.Batch.BatchSize = batchSize);
            return builder;
        }

        /// <summary>
        /// Lets up to <paramref name="maxDegreeOfParallelism"/> batches of one call be in flight at once
        /// (<see cref="ZabbixBatchOptions.MaxDegreeOfParallelism"/>); it needs a batch size (<c>WithBatchSize</c>).
        /// </summary>
        /// <param name="maxDegreeOfParallelism">The most batches at once; at least 1.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDegreeOfParallelism"/> is below 1.</exception>
        public TBuilder WithMaxDegreeOfParallelism(int maxDegreeOfParallelism)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxDegreeOfParallelism, 1);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.Batch.MaxDegreeOfParallelism = maxDegreeOfParallelism);
            return builder;
        }

        /// <summary>
        /// Sets what the client does after the server refuses a batch (<see cref="ZabbixBatchOptions.FailurePolicy"/>),
        /// unless the call or its query says otherwise: <see cref="ZabbixBatchFailurePolicy.Stop"/>, the default, or
        /// <see cref="ZabbixBatchFailurePolicy.Continue"/>, <see cref="ZabbixBatchFailurePolicy.Bisect"/>,
        /// <see cref="ZabbixBatchFailurePolicy.RetryIndividually"/>.
        /// </summary>
        /// <param name="failurePolicy">The policy.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="failurePolicy"/> isn't one of the policies.</exception>
        public TBuilder WithBatchFailurePolicy(ZabbixBatchFailurePolicy failurePolicy)
        {
            ArgumentNullException.ThrowIfNull(builder);
            if (!Enum.IsDefined(failurePolicy)) throw new ArgumentOutOfRangeException(nameof(failurePolicy), failurePolicy, "Use Stop, Continue, Bisect or RetryIndividually.");
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.Batch.FailurePolicy = failurePolicy);
            return builder;
        }

        /// <summary>Sets how the client splits a call over several objects, unless the call or its query says otherwise (<see cref="ZabbixClientOptions.Batch"/>).</summary>
        /// <param name="configure">Sets <see cref="ZabbixBatchOptions.BatchSize"/>, <see cref="ZabbixBatchOptions.MaxDegreeOfParallelism"/> and <see cref="ZabbixBatchOptions.FailurePolicy"/>.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithBatchOptions(Action<ZabbixBatchOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => configure(options.Batch));
            return builder;
        }

        /// <summary>
        /// Sets how long one call may take, its retries included: the resilience handler's attempt and total timeouts,
        /// <see cref="ZabbixClientOptions.WriteTimeout"/>, and every method still on its default in
        /// <see cref="ZabbixClientOptions.Timeouts"/>. A method <c>WithTimeout(method, timeout)</c> names keeps its own, and
        /// so does every entry of <see cref="ZabbixClientOptions.Timeouts"/> the application or its configuration wrote.
        /// </summary>
        /// <param name="timeout">
        /// The longest a call may take. Unless set, a read has 10 seconds an attempt and 30 seconds in all, a write
        /// 100 seconds, and the methods <see cref="ZabbixClientOptions.Timeouts"/> starts with their own.
        /// </param>
        /// <returns>The builder.</returns>
        public TBuilder WithTimeout(TimeSpan timeout)
        {
            ArgumentNullException.ThrowIfNull(builder);
            // One call may take the whole deadline: the attempt's and the total's, and a circuit breaker that samples at least two
            // attempts, as the standard options' own validation asks.
            builder.Services.Configure<HttpStandardResilienceOptions>(ZabbixHttp.GetResilienceName(builder.Name), options =>
            {
                options.AttemptTimeout.Timeout = timeout;
                options.TotalRequestTimeout.Timeout = timeout;
                if (options.CircuitBreaker.SamplingDuration < timeout * 2) options.CircuitBreaker.SamplingDuration = timeout * 2;
            });
            // The deadline is the caller's for every call: the defaults a write and the long methods start with give way to
            // it, in order with the other verbs. An entry anyone wrote, before this verb or after, is not a default and stays.
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.UseTimeout(timeout));
            return builder;
        }

        /// <summary>
        /// Sets how long a call to <paramref name="method"/> may take, in place of the attempt and total timeouts: for a call the
        /// others don't fit, such as <see cref="ZabbixApiMethod.ConfigurationImport"/> of a template larger than its default of
        /// 300 seconds allows (<see cref="ZabbixClientOptions.Timeouts"/>, which keeps the method's name).
        /// </summary>
        /// <param name="method">The API method, such as <see cref="ZabbixApiMethod.HistoryGet"/>.</param>
        /// <param name="timeout">The longest a call to the method may take.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="method"/> is the default value.</exception>
        public TBuilder WithTimeout(ZabbixApiMethod method, TimeSpan timeout)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ZabbixApiMethod.ThrowIfDefault(method);
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.Timeouts[method.Name] = timeout);
            // A method the API table doesn't know passes the options' validation only when a verb named it, as here.
            builder.Services.Configure<ZabbixTimeoutMethods>(builder.Name, marked => marked.Names.Add(method.Name));
            return builder;
        }

        /// <summary>
        /// Names the application first in the <c>User-Agent</c> every request carries, before the SDK's own product
        /// (<see cref="ZabbixClientOptions.ApplicationName"/>): <c>inventory-sync Community.Zabbix/1.0.0 (.NET 10.0.1; Linux)</c>.
        /// A Zabbix operator reading the web server's log then tells this application's calls from another's.
        /// </summary>
        /// <param name="applicationName">One product token, such as <c>inventory-sync</c> or <c>inventory-sync/2.1</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="applicationName"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="applicationName"/> is not one product token: it's empty, or holds a space, a control character or a separator.</exception>
        public TBuilder WithApplicationName(string applicationName)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(applicationName);
            if (!ZabbixClientOptions.IsProductToken(applicationName)) throw new ArgumentException(ZabbixClientOptions.ApplicationNameMalformed, nameof(applicationName));
            builder.Services.Configure<ZabbixClientOptions>(builder.Name, options => options.ApplicationName = applicationName);
            return builder;
        }

        /// <summary>Sets any of the client's options, in order with the other verbs.</summary>
        /// <param name="configure">Sets the options.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Configure(options => options.Timeouts["configuration.import"] = TimeSpan.FromMinutes(5));
        /// </code>
        /// </example>
        public TBuilder Configure(Action<ZabbixClientOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(builder.Name, configure);
            return builder;
        }

        /// <summary>
        /// Binds the client's options to a configuration section, in order with the other verbs: the words of
        /// <see cref="ZabbixClientOptions"/> (<c>Endpoint</c>, <c>FrontendUri</c>, <c>ApiToken</c> or <c>UserName</c> and <c>Password</c>,
        /// <c>AllowUnencryptedCredentials</c>, <c>MaxConnectionsPerServer</c>, <c>MaxResponseContentBytes</c>, <c>Timeouts</c>,
        /// <c>ApplicationName</c>), and a <c>Resilience</c> subsection in
        /// the shape of <see cref="HttpStandardResilienceOptions"/>. The section is bound, not copied; what a reload changes is
        /// documented on <see cref="ZabbixClientOptions"/>.
        /// </summary>
        /// <param name="section">The client's section.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="section"/> is <see langword="null"/>.</exception>
        public TBuilder Bind(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(section);
            builder.Services.AddOptions<ZabbixClientOptions>(builder.Name).Bind(section);
            builder.Services.AddOptions<HttpStandardResilienceOptions>(ZabbixHttp.GetResilienceName(builder.Name)).Bind(section.GetSection("Resilience"));
            return builder;
        }

        /// <summary>
        /// Sends the client's requests through <paramref name="proxy"/>. It changes the client's own
        /// <see cref="SocketsHttpHandler"/>, after the SDK's settings, so the pooled connection lifetime, the redirect rule and
        /// the connection cap stay. A later <see cref="WithProxy"/> replaces it.
        /// </summary>
        /// <param name="proxy">The proxy, such as <c>new WebProxy("http://proxy.example:3128")</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="proxy"/> is <see langword="null"/>.</exception>
        public TBuilder WithProxy(IWebProxy proxy)
        {
            ArgumentNullException.ThrowIfNull(proxy);
            return builder.ConfigureSocketsHttpHandler(handler =>
            {
                handler.Proxy = proxy;
                handler.UseProxy = true;
            });
        }

        /// <summary>
        /// Presents <paramref name="certificate"/> when the server asks for one: mutual TLS. It's added to the client's own
        /// <see cref="SocketsHttpHandler"/>, after the SDK's settings, so the pooled connection lifetime, the redirect rule and
        /// the connection cap stay. Each call adds one more certificate.
        /// </summary>
        /// <param name="certificate">The client certificate, with its private key. It stays yours: the client never disposes it.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="certificate"/> is <see langword="null"/>.</exception>
        public TBuilder WithClientCertificate(X509Certificate2 certificate)
        {
            ArgumentNullException.ThrowIfNull(certificate);
            return builder.ConfigureSocketsHttpHandler(handler =>
            {
                handler.SslOptions ??= new SslClientAuthenticationOptions();
                (handler.SslOptions.ClientCertificates ??= []).Add(certificate);
            });
        }

        /// <summary>
        /// Changes the client's own <see cref="SocketsHttpHandler"/>, after the SDK's settings and the verbs before it: its
        /// <see cref="SocketsHttpHandler.SslOptions"/> for a custom trust, HTTP/2, or a setting no verb names. What it doesn't
        /// change stays the SDK's: the pooled connection lifetime, which follows DNS changes, the redirect rule and the
        /// connection cap.
        /// </summary>
        /// <param name="configure">Changes the handler. It runs once, when the client's pipeline is built.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.ConfigureSocketsHttpHandler(handler =&gt; handler.SslOptions.RemoteCertificateValidationCallback = ValidateAgainstOurCa);
        /// </code>
        /// </example>
        public TBuilder ConfigureSocketsHttpHandler(Action<SocketsHttpHandler> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure<ZabbixHandlerChanges>(builder.Name, changes => changes.Changes.Add(configure));
            return builder;
        }

        /// <summary>
        /// Configures the builder of the client's named <see cref="HttpClient"/>, as <c>ConfigureHttpClientDefaults</c> takes one,
        /// for what no other verb does, such as a delegating handler (<c>AddHttpMessageHandler</c>). The SDK's own pipeline
        /// (one long-lived <see cref="SocketsHttpHandler"/>, the standard resilience handler, the response buffering handler)
        /// is already in place, and a handler added here runs inside it. A primary handler given here
        /// (<c>ConfigurePrimaryHttpMessageHandler</c>) replaces the SDK's, and takes over the connection lifetime and DNS: the
        /// client keeps one handler for its lifetime, so a handler without a pooled connection lifetime never sees a DNS change.
        /// For a proxy, a client certificate or the handler's settings, use <see cref="WithProxy"/>,
        /// <see cref="WithClientCertificate"/> or <see cref="ConfigureSocketsHttpHandler"/>, which keep the SDK's handler.
        /// </summary>
        /// <param name="configure">Configures the client's <see cref="IHttpClientBuilder"/>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        public TBuilder ConfigureHttpClientBuilder(Action<IHttpClientBuilder> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            configure(builder.Services.AddHttpClient(ZabbixHttp.GetClientName(builder.Name)));
            return builder;
        }

        /// <summary>
        /// Configures the client's standard resilience handler: its retry, attempt and total timeouts, circuit breaker and
        /// rate limiter. The SDK's per-method deadlines are set first. Which outcomes are retried is decided first by the SDK's
        /// gate, which retries a read after a transient failure and a write only when it never left (a name resolution,
        /// connection or TLS failure), and then by <c>Retry.ShouldHandle</c>: one given here narrows the gate and never
        /// widens it, so a write that may have reached the server is never sent twice. To stop retrying, narrow it to
        /// nothing: <c>Retry.ShouldHandle = _ =&gt; PredicateResult.False()</c>.
        /// </summary>
        /// <param name="configure">Configures the client's <see cref="HttpStandardResilienceOptions"/>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        public TBuilder ConfigureResilience(Action<HttpStandardResilienceOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure(ZabbixHttp.GetResilienceName(builder.Name), configure);
            return builder;
        }

        /// <summary>
        /// Adds a strategy to the client's HTTP pipeline, inside the standard resilience handler, so it runs once for each
        /// attempt, as a handler <c>AddResilienceHandler</c> adds after the standard one does: a circuit breaker of your own,
        /// or a chaos fault in a test. It adds to the standard handler and never replaces it or its gate, and the response
        /// buffering handler stays innermost. Don't add a retry here: it would retry inside the standard handler's own.
        /// </summary>
        /// <param name="configure">Adds the strategy: <c>(pipeline, context) =&gt; pipeline.AddTimeout(…)</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// builder.Services.AddZabbixClient("prod")
        ///     .WithEndpoint(new Uri("https://zabbix.example/"))
        ///     .AddResilience((pipeline, _) =&gt; pipeline.AddTimeout(TimeSpan.FromSeconds(5)));
        /// </code>
        /// </example>
        public TBuilder AddResilience(Action<ResiliencePipelineBuilder<HttpResponseMessage>, ResilienceHandlerContext> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);
            builder.Services.Configure<ZabbixAddedResilience>(builder.Name, options => options.Strategies.Add(configure));
            return builder;
        }
    }

    // The one credential of a client: the last verb's. An instance is registered as one, so it stays the caller's: a
    // container disposes only what it creates, and a factory's credential is the container's. The record beside it tells
    // the options' validation (ZabbixCredentialValidator) that a credential was given in code, and which, when it's an instance.
    private static void Give(IZabbixClientBuilder builder, ZabbixCredentialInCode given, ServiceDescriptor credential)
    {
        builder.Services.RemoveAllKeyed<ZabbixCredential>(builder.Name);
        builder.Services.Add(credential);
        builder.Services.RemoveAllKeyed<ZabbixCredentialInCode>(builder.Name);
        builder.Services.AddKeyedSingleton(builder.Name, given);
    }
}
