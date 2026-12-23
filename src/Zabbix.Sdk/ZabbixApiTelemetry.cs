// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix;

/// <summary>
/// Provides the JSON-RPC API layer's traces and metrics: one client span and one <see cref="CallDuration"/> sample per
/// call, written by one Start/Finish pair so the two always agree, under <see cref="ZabbixTelemetryNames.Api"/>. An
/// application subscribes to every SDK layer with <c>AddSource(ZabbixTelemetryNames.Subscription)</c> / <c>AddMeter(ZabbixTelemetryNames.Subscription)</c> (<c>Community.Zabbix.*</c>),
/// or to this one by <see cref="SourceName"/> and <see cref="MeterName"/>.
/// </summary>
/// <remarks>
/// Names follow the OpenTelemetry JSON-RPC and RPC metrics semantic conventions at the version
/// <see cref="ZabbixRpcConventions"/> pins, and are read from there. The span and the duration carry <c>rpc.system.name</c> =
/// <c>jsonrpc</c>, <c>rpc.method</c>, <c>server.address</c> and <c>server.port</c>. <c>rpc.method</c> is the method's name
/// when <see cref="ZabbixApiMethods"/> knows it, and <c>_OTHER</c> otherwise, so a raw call to a mistyped name adds no
/// series; the span then also carries the caller's name as <c>rpc.method_original</c> and is named <c>jsonrpc</c>, and
/// otherwise is named for the method. The span alone carries <c>jsonrpc.protocol.version</c> (<c>2.0</c>) and
/// <c>jsonrpc.request.id</c>, which is unbounded. A failure adds <c>error.type</c>: for an <c>error</c> object the
/// conventions ask for the returned status code, so it is the JSON-RPC code (<c>-32602</c>), also set as
/// <c>rpc.status_code</c>, with <c>zabbix.api.error.code</c> and the classified <c>zabbix.api.error.kind</c> beside it;
/// otherwise the well-known name from <see cref="ZabbixErrorType.Of"/> (<c>timeout</c> for a pipeline deadline,
/// <c>invalid_response</c> for a reply or result the SDK cannot read).
/// </remarks>
internal sealed class ZabbixApiTelemetry : ZabbixLayerTelemetry
{
    /// <summary>The activity source's name.</summary>
    public const string SourceName = ZabbixTelemetryNames.Api;

    /// <summary>The meter's name.</summary>
    public const string MeterName = ZabbixTelemetryNames.Api;

    /// <summary>The call duration histogram, in seconds.</summary>
    public const string CallDuration = ZabbixRpcConventions.ClientCallDuration;

    /// <summary>The <c>rpc.system.name</c> value.</summary>
    public const string RpcSystem = ZabbixRpcConventions.JsonRpcSystem;

    private static readonly ActivitySource s_activities = new(SourceName, ScopeVersion(typeof(ZabbixApiTelemetry).Assembly));

    /// <summary>The layer, on the host's meter factory and clock.</summary>
    /// <param name="meters">The meter factory.</param>
    /// <param name="time">The clock durations are measured on.</param>
    public ZabbixApiTelemetry(IMeterFactory meters, TimeProvider time)
        : base(s_activities, MeterName, CallDuration, "The duration of a Zabbix JSON-RPC call, reply read and result deserialized.", meters, time)
    {
    }

    /// <summary>Opens a call: the tags a sampler reads go in with the start, the request's own on the span only.</summary>
    /// <param name="method">The method, as the caller wrote it.</param>
    /// <param name="endpoint">The API's address.</param>
    /// <param name="id">The request's id.</param>
    /// <returns>The operation.</returns>
    internal ZabbixOperation Start(string method, Uri endpoint, long id)
    {
        string? known = KnownMethod(method);
        TagList spanOnly = new()
        {
            { ZabbixRpcConventions.JsonRpcProtocolVersion, "2.0" },
            { ZabbixRpcConventions.JsonRpcRequestId, id.ToString(CultureInfo.InvariantCulture) },
        };
        if (!string.Equals(known, method, StringComparison.Ordinal)) spanOnly.Add(ZabbixRpcConventions.MethodOriginal, method);
        return Start(known ?? RpcSystem, ActivityKind.Client, new TagList
        {
            { ZabbixRpcConventions.SystemName, RpcSystem },
            { ZabbixRpcConventions.Method, known ?? ZabbixRpcConventions.OtherMethod },
            { "server.address", endpoint.Host },
            { "server.port", endpoint.Port },
        }, spanOnly);
    }

    // The catalogue is the list of known methods the conventions ask an instrumentation to be configured with; its own
    // spelling is the one recorded, so HOST.GET and host.get are one series.
    private static string? KnownMethod(string method)
        => ZabbixApiMethod.TryParse(method, out ZabbixApiMethod parsed) && ZabbixApiMethods.TryGet(parsed, out ZabbixApiMethodInfo? info) ? info.Method.Name : null;

    internal void Finish(in ZabbixOperation operation, ZabbixApiException refusal)
    {
        string code = refusal.Code.ToString(CultureInfo.InvariantCulture);
        Finish(operation, refusal, errorType: code, extra: new TagList
        {
            { ZabbixRpcConventions.StatusCode, code },
            { ZabbixTelemetryNames.Tags.ApiErrorCode, refusal.Code },
            { ZabbixTelemetryNames.Tags.ApiErrorKind, KindName(refusal.Kind) },
        });
    }

    /// <summary>
    /// The <c>error.type</c> of a call whose credential gave no token, so nothing of it was sent: a refused login by its
    /// kind (<c>login_failed</c>), since its code is the login's own reply's, on the login's own span; any other failure by
    /// its own type (<c>mfa_required</c>, <c>timeout</c>).
    /// </summary>
    /// <param name="failure">What the credential threw.</param>
    /// <returns>The error type.</returns>
    internal static string CredentialErrorType(Exception failure) => failure is ZabbixApiException refusal ? KindName(refusal.Kind) : ZabbixErrorType.Of(failure);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "OpenTelemetry attribute values are snake_case by convention.")]
    private static string KindName(ZabbixApiErrorKind kind) => kind switch
    {
        ZabbixApiErrorKind.Unknown => "unknown",
        ZabbixApiErrorKind.Validation => "validation",
        ZabbixApiErrorKind.NotAuthorized => "not_authorized",
        ZabbixApiErrorKind.SessionTerminated => "session_terminated",
        ZabbixApiErrorKind.TokenExpired => "token_expired",
        ZabbixApiErrorKind.LoginFailed => "login_failed",
        ZabbixApiErrorKind.Permission => "permission",
        ZabbixApiErrorKind.PermissionOrNotFound => "permission_or_not_found",
        ZabbixApiErrorKind.MethodNotFound => "method_not_found",
        ZabbixApiErrorKind.AuthorizationHeaderRefused => "authorization_header_refused",
        ZabbixApiErrorKind.Transient => "transient",
        ZabbixApiErrorKind.Database => "database",
        _ => kind.ToString().ToLowerInvariant(),
    };
}
