// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.ComponentModel.DataAnnotations;
using System.Net;

namespace Community.Zabbix;

/// <summary>
/// Represents the options for one Zabbix server. Bound by <c>AddZabbixClient</c> from code, from a configuration section or
/// from a hashtable, and validated before anything starts. The leaves are exactly the configuration keys. A credential
/// handed over in code (a <see cref="ZabbixCredential"/>, given to the server's builder or constructor), <see cref="ApiToken"/>
/// and a login (<see cref="UserName"/> and <see cref="Password"/>) are three ways to give the one credential: giving two
/// fails validation.
/// </summary>
/// <remarks>
/// These values are read once, when the server's transport, credential and socket handler are first
/// resolved, and are not re-read on a configuration reload: a changed endpoint, token, connection cap or per-method
/// deadline takes effect in a new container (a restart). What does reload is the <c>Resilience</c> subsection: the standard
/// resilience handler reads its <c>HttpStandardResilienceOptions</c> through the options monitor and rebuilds its pipeline
/// when the bound section changes.
/// </remarks>
public sealed class ZabbixClientOptions : IValidatableObject
{
    /// <summary>
    /// Where the API is: the web frontend's address, e.g. <c>https://zabbix.example/</c>, or the JSON-RPC endpoint itself,
    /// <c>https://zabbix.example/api_jsonrpc.php</c>. An address whose path names no <c>.php</c> script is the frontend's,
    /// and the API is its <c>api_jsonrpc.php</c> (<see cref="GetApiEndpoint"/>). User info written into it
    /// (<c>https://user:password@…</c>) is dropped: <see cref="System.Net.Http.HttpClient"/> never sends it, and the SDK never
    /// keeps, logs or traces it; authenticate with <see cref="ApiToken"/> or a <c>ZabbixCredential</c>.
    /// </summary>
    [Required]
    public Uri? Endpoint { get; set; }

    /// <summary>The script every Zabbix frontend serves the API from.</summary>
    public const string ApiScript = "api_jsonrpc.php";

    /// <summary>
    /// The JSON-RPC endpoint <paramref name="address"/> names: the address itself when its path names a <c>.php</c> script,
    /// otherwise <see cref="ApiScript"/> in the folder it names. <c>https://zabbix.example/</c> and
    /// <c>https://zabbix.example/zabbix</c> become <c>…/api_jsonrpc.php</c> in that folder; a relative address is
    /// returned as it is, for the endpoint's own validation to refuse.
    /// </summary>
    /// <param name="address">The frontend's address or the endpoint.</param>
    /// <returns>The endpoint the SDK posts to.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="address"/> is <see langword="null"/>.</exception>
    public static Uri GetApiEndpoint(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!address.IsAbsoluteUri || address.AbsolutePath.EndsWith(".php", StringComparison.OrdinalIgnoreCase)) return address;
        var builder = new UriBuilder(address);
        builder.Path = builder.Path.TrimEnd('/') + "/" + ApiScript;
        return builder.Uri;
    }

    /// <summary>
    /// Where the web frontend is, when it is not where the API is: the folder that holds <c>zabbix.php</c>, e.g.
    /// <c>https://zabbix.example/</c>, absolute and <c>http</c> or <c>https</c>. Unset, it is the endpoint's own folder
    /// (<c>https://zabbix.example/api_jsonrpc.php</c> gives <c>https://zabbix.example/</c>), which is right whenever the API
    /// is reached through the frontend's web server, as Zabbix ships it. Only the frontend's page links read it.
    /// </summary>
    public Uri? FrontendUri { get; set; }

    /// <summary>The API token sent as <c>Authorization: Bearer</c>; the alternative to a credential given in code, never beside one.</summary>
    [ZabbixSecret]
    public string? ApiToken { get; set; }

    /// <summary>
    /// The user who logs in (<c>user.login</c>) when the options carry a login instead of a token: the alternative to
    /// <see cref="ApiToken"/>, given with <see cref="Password"/>, and never beside a credential given in code. The client logs
    /// in on the first call that needs a session, and again when the server ends it, as <c>WithLogin</c> has it.
    /// </summary>
    public string? UserName { get; set; }

    /// <summary>The password of <see cref="UserName"/>; given with it, or not at all. It's never logged.</summary>
    [ZabbixSecret]
    public string? Password { get; set; }

    /// <summary>
    /// The application's name, put first in the <c>User-Agent</c> every request carries:
    /// <c>inventory-sync Community.Zabbix/1.0.0 (.NET 10.0.1; Linux)</c>, so a Zabbix operator reading the web server's log
    /// can tell this application's calls from another's. One product token of the header (RFC 9110, section 10.1.5), such
    /// as <c>inventory-sync</c> or <c>inventory-sync/2.1</c>: no spaces. Unset, the header names the SDK alone.
    /// </summary>
    public string? ApplicationName { get; set; }

    /// <summary>
    /// Whether a credential may be sent to an endpoint that is plain <c>http</c> on another host; <see langword="false"/>
    /// by default. An API token or a <c>user.login</c> password sent over <c>http</c> crosses the network in clear on every
    /// call, so the client refuses to start with one unless this is set. A loopback endpoint (<c>localhost</c>,
    /// <c>127.0.0.1</c>, <c>::1</c>) never leaves the machine and is allowed, as the W3C Secure Contexts specification
    /// treats it as potentially trustworthy.
    /// </summary>
    public bool AllowUnencryptedCredentials { get; set; }

    /// <summary>The most connections held open to the server; 0 means the platform's default.</summary>
    [Range(0, int.MaxValue)]
    public int MaxConnectionsPerServer { get; set; } = 100;

    /// <summary>
    /// The largest reply body the transport will hold, in bytes; 16 MiB by default. A reply is read whole inside the request's
    /// deadline before it is parsed, so this is also the most memory one call can take; a larger reply fails the call with
    /// <see cref="InvalidDataException"/> and is not retried. All Zabbix API clients in the process share a 128 MiB budget for
    /// buffered reply bodies. Set up to 64 MiB for an exceptional read, and prefer a narrower request or a paged
    /// <c>EnumerateAsync</c> for a large result.
    /// </summary>
    [Range(1D, (double)MaximumResponseContentBytes)]
    public long MaxResponseContentBytes { get; set; } = DefaultResponseContentBytes;

    internal const long DefaultResponseContentBytes = 16L << 20;
    internal const long MaximumResponseContentBytes = 64L << 20;
    internal const long ResponseBufferCapacity = 128L << 20;

    /// <summary>
    /// A deadline per JSON-RPC method, for the calls the standard handler's defaults (10 s per attempt, 30 s in total) do not
    /// fit. The value replaces both the attempt and the total timeout for that method, so a call that passes it fails once and
    /// is not sent again while the server still works on the first. Keys are method names, matched without regard to case
    /// (Zabbix lower-cases the method before routing it: <c>strtolower</c> in <c>CLocalApiClient::callMethod</c>).
    /// </summary>
    /// <remarks>
    /// The table starts with the SDK's defaults for the methods that outlast a light read: 300 seconds, the least
    /// <c>max_execution_time</c> a Zabbix frontend accepts for its PHP, for <c>configuration.import</c>,
    /// <c>configuration.importcompare</c>, <c>configuration.export</c>, <c>history.clear</c> and the mass and propagate
    /// methods of hosts, host interfaces, templates and their groups; 100 seconds for <c>history.get</c> and
    /// <c>trend.get</c>. Set a key to change one, or remove it to put the method back on the general deadlines. Every other
    /// method that changes the server has <see cref="WriteTimeout"/>.
    /// </remarks>
    public IDictionary<string, TimeSpan> Timeouts => _timeouts;

    private readonly ZabbixSeededTimeouts _timeouts = new(s_defaultTimeouts);

    /// <summary>
    /// The deadline of a method that changes the server and that <see cref="Timeouts"/> doesn't name, in place of the attempt
    /// and total timeouts; 100 seconds by default. A write that passes its deadline fails with <see cref="TimeoutException"/>
    /// while the server may still commit it, and is never sent again, so it gets longer than a read, which is retried.
    /// </summary>
    public TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(100);

    // PHP's least max_execution_time a frontend's setup accepts (CFrontendSetup.php, MIN_PHP_MAX_EXECUTION_TIME): the
    // longest a frontend set up as Zabbix asks is sure to run one call.
    private static readonly TimeSpan s_longest = TimeSpan.FromSeconds(300);

    // A read of stored values: wider than any configuration read, and never worth a second copy while the first runs.
    private static readonly TimeSpan s_values = TimeSpan.FromSeconds(100);

    private static readonly FrozenDictionary<string, TimeSpan> s_defaultTimeouts = new Dictionary<string, TimeSpan>
    {
        ["configuration.export"] = s_longest,
        ["configuration.import"] = s_longest,
        ["configuration.importcompare"] = s_longest,
        ["history.clear"] = s_longest,
        ["history.get"] = s_values,
        ["host.massadd"] = s_longest,
        ["host.massremove"] = s_longest,
        ["host.massupdate"] = s_longest,
        ["hostgroup.massadd"] = s_longest,
        ["hostgroup.massremove"] = s_longest,
        ["hostgroup.massupdate"] = s_longest,
        ["hostgroup.propagate"] = s_longest,
        ["hostinterface.massadd"] = s_longest,
        ["hostinterface.massremove"] = s_longest,
        ["template.massadd"] = s_longest,
        ["template.massremove"] = s_longest,
        ["template.massupdate"] = s_longest,
        ["templategroup.massadd"] = s_longest,
        ["templategroup.massremove"] = s_longest,
        ["templategroup.massupdate"] = s_longest,
        ["templategroup.propagate"] = s_longest,
        ["trend.get"] = s_values,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Makes <paramref name="timeout"/> the deadline of every call the caller gave none of its own: <see cref="WriteTimeout"/>,
    /// and each method of <see cref="Timeouts"/> still on the SDK's default, which leaves the table for the general deadlines.
    /// An entry anyone wrote (a verb, a configuration section, a <c>Configure</c> delegate) is the caller's whatever its value,
    /// the default's own included, and stays.
    /// </summary>
    /// <param name="timeout">The deadline one call may take.</param>
    internal void UseTimeout(TimeSpan timeout)
    {
        WriteTimeout = timeout;
        _timeouts.RemoveDefaults();
    }

    /// <summary>
    /// How the client splits a call over several objects unless the call or the query says otherwise: unset, each such call
    /// sends everything at once. <c>Batch:BatchSize</c>, <c>Batch:MaxDegreeOfParallelism</c> and <c>Batch:FailurePolicy</c> (<c>Stop</c>, <c>Continue</c>, <c>Bisect</c> or <c>RetryIndividually</c>) in configuration.
    /// </summary>
    [Microsoft.Extensions.Options.ValidateObjectMembers(typeof(ZabbixBatchOptionsValidator))]
    public ZabbixBatchOptions Batch { get; } = new();

    /// <summary>Writes every option to <paramref name="target"/>, as a constructor that takes the options does, so a later change to these doesn't reach the client.</summary>
    /// <param name="target">The client's own options.</param>
    internal void CopyTo(ZabbixClientOptions target)
    {
        target.Endpoint = Endpoint;
        target.FrontendUri = FrontendUri;
        target.ApiToken = ApiToken;
        target.UserName = UserName;
        target.Password = Password;
        target.ApplicationName = ApplicationName;
        target.AllowUnencryptedCredentials = AllowUnencryptedCredentials;
        target.MaxConnectionsPerServer = MaxConnectionsPerServer;
        target.MaxResponseContentBytes = MaxResponseContentBytes;
        target._timeouts.CopyFrom(_timeouts);
        target.WriteTimeout = WriteTimeout;
        target.Batch.BatchSize = Batch.BatchSize;
        target.Batch.MaxDegreeOfParallelism = Batch.MaxDegreeOfParallelism;
        target.Batch.FailurePolicy = Batch.FailurePolicy;
    }

    /// <summary>The validation message for a client with no endpoint.</summary>
    internal const string EndpointRequired = "Endpoint is required: the web frontend's address or its api_jsonrpc.php.";

    // Whether the options carry a login: UserName and Password, both set. A method, so configuration binding never sees it.
    private bool HasLogin() => !string.IsNullOrEmpty(UserName) && !string.IsNullOrEmpty(Password);

    /// <summary>The message for an application name that is not one product token.</summary>
    internal const string ApplicationNameMalformed = "ApplicationName is one product token of the User-Agent header, such as inventory-sync or inventory-sync/2.1: no spaces, control characters or separators.";

    /// <summary>
    /// Whether <paramref name="text"/> is one product of a <c>User-Agent</c> header, a token with an optional <c>/version</c>
    /// token, as <see cref="System.Net.Http.Headers.ProductHeaderValue"/> reads one.
    /// </summary>
    /// <param name="text">The application's name.</param>
    /// <returns>Whether the header can carry it as it is.</returns>
    internal static bool IsProductToken(string text)
        => text.Length > 0 && System.Net.Http.Headers.ProductHeaderValue.TryParse(text, out System.Net.Http.Headers.ProductHeaderValue? product) && product.ToString() == text;

    /// <summary>The validation message for a credential that would cross the network in clear.</summary>
    internal const string UnencryptedCredential = "The endpoint is plain http to another host, so a credential would cross the network in clear; use https, or set AllowUnencryptedCredentials.";

    /// <summary>Whether a credential may be sent to <paramref name="endpoint"/>: over <c>https</c>, to a loopback host, or when the options allow it.</summary>
    /// <param name="endpoint">The endpoint; <see langword="null"/> is left to the endpoint's own validation.</param>
    /// <param name="allowUnencrypted">The options' <see cref="AllowUnencryptedCredentials"/>.</param>
    /// <returns>Whether the credential may be sent.</returns>
    internal static bool AllowsCredentialsTo(Uri? endpoint, bool allowUnencrypted)
        => allowUnencrypted || endpoint is not { IsAbsoluteUri: true } || endpoint.Scheme != Uri.UriSchemeHttp || IsLoopback(endpoint);

    // Uri.IsLoopback is the rule for a Uri, "loopback" included: a Uri writes that host as localhost (Host, IdnHost), and
    // HttpClient connects to localhost (measured on .NET 10). The string rule below is for a name a resolver reads as written.
    // Asked of a copy of the caller's Uri, never the Uri itself: a Uri works out IsLoopback the first time it is asked, and
    // makes its host visible before the loopback flag, so an instance several threads share answers false to one of them
    // while another works it out (measured on .NET 10.0.14: 396 times in 20,000 trials of 10 threads for localhost and
    // 127.0.0.1), and clients built at once from one endpoint would refuse a loopback server as another host.
    private static bool IsLoopback(Uri endpoint) => new Uri(endpoint.OriginalString, UriKind.Absolute).IsLoopback;

    /// <summary>
    /// Whether a credential may be sent to <paramref name="host"/>: the rule of <see cref="AllowsCredentialsTo(Uri?, bool)"/>
    /// for a connection that names its peer by host, as the wire's does. It may go over an encrypted connection, to a
    /// loopback host, or when the options allow it.
    /// </summary>
    /// <param name="host">The host as the connection resolves it: an IP address (IPv6 without brackets) or a name.</param>
    /// <param name="encrypted">Whether the connection is encrypted.</param>
    /// <param name="allowUnencrypted">The options' <c>AllowUnencryptedCredentials</c>.</param>
    /// <returns>Whether the credential may be sent.</returns>
    internal static bool AllowsCredentialsTo(string host, bool encrypted, bool allowUnencrypted)
        => allowUnencrypted || encrypted || IsLoopback(host);

    // An address is loopback as the socket reaches it (127.0.0.0/8, ::1), and a name only when it is localhost, which resolvers
    // keep on the machine (RFC 6761). Not through Uri, which also reads "loopback" as localhost: a resolver looks that name up
    // as written.
    private static bool IsLoopback(string host)
        => IPAddress.TryParse(host, out IPAddress? address) ? IPAddress.IsLoopback(address) : string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FrontendUri is { } frontend
            && (!frontend.IsAbsoluteUri || (frontend.Scheme != Uri.UriSchemeHttp && frontend.Scheme != Uri.UriSchemeHttps)))
        {
            // The scheme, never the URI: an absolute one may carry user info, which nothing the SDK writes renders.
            yield return new ValidationResult(frontend.IsAbsoluteUri
                ? $"FrontendUri must be an absolute http or https URI, not a {frontend.Scheme} one."
                : "FrontendUri must be an absolute http or https URI, not a relative one.", [nameof(FrontendUri)]);
        }
        if (ApiToken is { Length: > 0 } token && !ZabbixApiTokenCredential.IsWellFormed(token))
            yield return new ValidationResult("ApiToken holds whitespace or a control character; a token read from a file keeps its line end, trim it.", [nameof(ApiToken)]);
        if (ApiToken is { Length: > 0 } && !AllowsCredentialsTo(Endpoint, AllowUnencryptedCredentials))
            yield return new ValidationResult(UnencryptedCredential, [nameof(ApiToken), nameof(Endpoint)]);
        if (string.IsNullOrEmpty(UserName) != string.IsNullOrEmpty(Password))
            yield return new ValidationResult("UserName and Password make one login: give both, or neither.", [nameof(UserName), nameof(Password)]);
        if (HasLogin() && ApiToken is { Length: > 0 })
            yield return new ValidationResult("The options carry an ApiToken and a login (UserName and Password); give one of them.", [nameof(ApiToken), nameof(UserName)]);
        if (HasLogin() && !AllowsCredentialsTo(Endpoint, AllowUnencryptedCredentials))
            yield return new ValidationResult(UnencryptedCredential, [nameof(Password), nameof(Endpoint)]);
        if (ApplicationName is { } application && !IsProductToken(application))
            yield return new ValidationResult(ApplicationNameMalformed, [nameof(ApplicationName)]);
        foreach (KeyValuePair<string, TimeSpan> timeout in Timeouts)
        {
            if (timeout.Value <= TimeSpan.Zero)
                yield return new ValidationResult($"Timeouts:{timeout.Key} must be positive.", [nameof(Timeouts)]);
        }
        if (WriteTimeout <= TimeSpan.Zero)
            yield return new ValidationResult("WriteTimeout must be positive.", [nameof(WriteTimeout)]);
    }
}
