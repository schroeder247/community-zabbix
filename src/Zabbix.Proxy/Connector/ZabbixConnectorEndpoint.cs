// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Listening;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Connector;

/// <summary>
/// The connector endpoint's request: admitted, read whole, then delivered. What delivers it, a channel or a handler, is the
/// mapping's; what admits it, options read once or a registration's named options, is too.
/// </summary>
internal static class ZabbixConnectorEndpoint
{
    /// <summary>
    /// Delivers a body's records: <see langword="null"/> when every one was taken, or the reason the server is answered 503
    /// for, having logged why.
    /// </summary>
    public delegate ValueTask<string?> Delivery(HttpContext http, List<ZabbixConnectorRecord> records, ILogger logger);

    /// <summary>The request delegate: the <c>MapPost</c> overload that takes one needs no generator and reflects over nothing, so it stays native-AOT-clean.</summary>
    /// <param name="admission">The admission for this request: read per request, so a reload reaches it.</param>
    /// <param name="deliver">Delivers the records.</param>
    /// <returns>The request delegate.</returns>
    public static RequestDelegate Create(Func<ZabbixConnectorAdmission> admission, Delivery deliver)
        => async http =>
        {
            // The category stays the parser's, where the connector's events were logged before the endpoint had a class of its own.
            ILogger logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ZabbixConnectorFeed));
            if (await admission().RefusalAsync(http).ConfigureAwait(false) is { } refusal)
            {
                IPAddress peer = http.Connection.RemoteIpAddress ?? IPAddress.None;
                ListenerLog.ConnectorRefused(logger, peer, refusal.Reason);
                if (refusal.Status == StatusCodes.Status401Unauthorized) http.Response.Headers.WWWAuthenticate = "Bearer";
                await AnswerAsync(http, refusal.Status, refusal.Reason).ConfigureAwait(false);
                return;
            }
            var records = new List<ZabbixConnectorRecord>();
            try
            {
                await foreach (ZabbixConnectorRecord record in ZabbixConnectorFeed.ReadAsync(http.Request.Body, http.RequestAborted).ConfigureAwait(false))
                    records.Add(record);
            }
            catch (JsonException failure)
            {
                ListenerLog.ConnectorLineRejected(logger, failure.Message);
                await AnswerAsync(http, StatusCodes.Status400BadRequest, failure.Message).ConfigureAwait(false);
                return;
            }
            if (await deliver(http, records, logger).ConfigureAwait(false) is { } unavailable)
            {
                await AnswerAsync(http, StatusCodes.Status503ServiceUnavailable, unavailable).ConfigureAwait(false);
                return;
            }
            ListenerLog.ConnectorReceived(logger, records.Count);
            http.Response.StatusCode = StatusCodes.Status200OK;
        };

    private static Task AnswerAsync(HttpContext http, int status, string error)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(new ZabbixConnectorError(error), ZabbixConnectorJson.Default.ZabbixConnectorError, contentType: null, http.RequestAborted);
    }
}

/// <summary>
/// Who an endpoint admits, made from its options. The token is compared as SHA-256 digests with
/// <see cref="CryptographicOperations.FixedTimeEquals(ReadOnlySpan{byte}, ReadOnlySpan{byte})"/>, so neither its bytes nor its length show in the timing.
/// </summary>
internal sealed class ZabbixConnectorAdmission
{
    private readonly byte[]? _token;
    private readonly ZabbixAllowedPeers? _peers;

    private ZabbixConnectorAdmission(byte[]? token, ZabbixAllowedPeers? peers)
    {
        _token = token;
        _peers = peers;
    }

    /// <summary>The admission the options say, or why they say none: the endpoint fails closed.</summary>
    /// <param name="options">The options.</param>
    /// <param name="admission">The admission, when they say one.</param>
    /// <param name="error">Why not, when they don't.</param>
    /// <returns>Whether they say one.</returns>
    public static bool TryCreate(ZabbixConnectorOptions options, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ZabbixConnectorAdmission? admission, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? error)
    {
        admission = null;
        bool token = !string.IsNullOrEmpty(options.BearerToken);
        bool peers = options.AllowedPeers.Count > 0;
        if (!token && !peers && !options.AllowAnonymous)
        {
            error = "A connector endpoint needs a bearer token, a peer list, or AllowAnonymous set: it fails closed.";
            return false;
        }
        ZabbixAllowedPeers? allowed = null;
        if (peers && !ZabbixAllowedPeers.TryParse(string.Join(',', options.AllowedPeers), out allowed, out error))
            return false;
        admission = new ZabbixConnectorAdmission(token ? SHA256.HashData(Encoding.UTF8.GetBytes(options.BearerToken!)) : null, allowed);
        error = null;
        return true;
    }

    /// <summary>The admission the options say.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The admission.</returns>
    /// <exception cref="ArgumentException">The options name none of the three, or the peer list doesn't parse.</exception>
    public static ZabbixConnectorAdmission Of(ZabbixConnectorOptions options)
        => TryCreate(options, out ZabbixConnectorAdmission? admission, out string? error) ? admission : throw new ArgumentException(error, nameof(options));

    public async ValueTask<(int Status, string Reason)?> RefusalAsync(HttpContext http)
    {
        if (_peers is not null && !await _peers.ContainsAsync(http.Connection.RemoteIpAddress ?? IPAddress.None, http.RequestAborted).ConfigureAwait(false))
            return (StatusCodes.Status403Forbidden, "the peer is not allowed");
        if (_token is not null && !Presents(http.Request.Headers.Authorization.ToString()))
            return (StatusCodes.Status401Unauthorized, "the bearer token is missing or wrong");
        return null;
    }

    private bool Presents(string authorization)
    {
        const string Scheme = "Bearer ";
        if (!authorization.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return false;
        Span<byte> presented = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(authorization[Scheme.Length..].Trim()), presented);
        return CryptographicOperations.FixedTimeEquals(presented, _token);
    }
}

/// <summary>
/// A connector registered by <c>AddZabbixConnector</c>, keyed by its name: its presence is what mapping checks for, and it
/// keeps the admission of the options it last read, so a request makes a new one only after a reload.
/// </summary>
/// <param name="options">The options monitor.</param>
/// <param name="name">The connector's name.</param>
internal sealed class ZabbixConnectorRegistration(IOptionsMonitor<ZabbixConnectorOptions> options, string name)
{
    private Admitted? _last;

    /// <summary>The connector's name.</summary>
    public string Name => name;

    /// <summary>The admission of the options as they are now.</summary>
    /// <returns>The admission.</returns>
    /// <exception cref="OptionsValidationException">The options name no admission rule.</exception>
    public ZabbixConnectorAdmission Admission()
    {
        ZabbixConnectorOptions current = options.Get(name);
        Admitted? last = Volatile.Read(ref _last);
        if (last is not null && ReferenceEquals(last.Options, current)) return last.Admission;
        // Two requests racing after a reload each make one, and either is right.
        var admitted = new Admitted(current, ZabbixConnectorAdmission.Of(current));
        Volatile.Write(ref _last, admitted);
        return admitted.Admission;
    }

    private sealed record Admitted(ZabbixConnectorOptions Options, ZabbixConnectorAdmission Admission);
}

/// <summary>Refuses connector options that name no admission rule, or a peer list that doesn't parse, when they're read.</summary>
internal sealed class ZabbixConnectorOptionsValidator : IValidateOptions<ZabbixConnectorOptions>
{
    public ValidateOptionsResult Validate(string? name, ZabbixConnectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ZabbixConnectorAdmission.TryCreate(options, out _, out string? error) ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(error);
    }
}
