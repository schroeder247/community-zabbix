// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// Provides the JSON-RPC API layer's log events, ids 4000–4099.
/// 4000–4003 one call's way out and back; 4004–4009 the session and the server's version. The values these events carry
/// are never credentials: a token or password is not a parameter of any of them, and a classified parameter would be
/// dropped or erased by the extended generator this project uses (<see cref="ZabbixDataClassifications"/>).
/// </summary>
internal static partial class ApiLog
{
    /// <summary>A JSON-RPC request is leaving.</summary>
    [LoggerMessage(EventId = 4000, Level = LogLevel.Debug, Message = "JSON-RPC {Method} #{RequestId} →")]
    public static partial void Requesting(ILogger logger, string method, long requestId);

    /// <summary>The API answered with an error object; the caller gets a <see cref="ZabbixApiException"/>.</summary>
    public static void ApiError(ILogger logger, string method, long requestId, ZabbixApiException refusal)
    {
        // Only fixed JSON-RPC labels are safe to repeat. A plugin or proxy can echo arguments in
        // error.message as well as error.data. Keep the original response on the caller's exception.
        string label = refusal.ServerMessage switch
        {
            "Parse error." or "Invalid Request." or "Method not found." or "Invalid params." or "Internal error."
                or "Application error." or "System error." or "Database error." => refusal.ServerMessage,
            _ => "Request refused."
        };
        ApiError(logger, method, requestId, refusal.Code, refusal.Kind, label, refusal.Detail ?? "");
    }

    [LoggerMessage(EventId = 4001, Level = LogLevel.Warning, Message = "JSON-RPC {Method} #{RequestId} answered error {Code} ({Kind}): {ErrorMessage} {Detail}")]
    private static partial void ApiError(ILogger logger, string method, long requestId, int code, ZabbixApiErrorKind kind, string errorMessage, [ZabbixPeerText] string detail);

    /// <summary>The API answered with a result, and the result was read.</summary>
    [LoggerMessage(EventId = 4002, Level = LogLevel.Debug, Message = "JSON-RPC {Method} #{RequestId} ← result in {ElapsedMs:F1} ms")]
    public static partial void Replied(ILogger logger, string method, long requestId, double elapsedMs);

    /// <summary>
    /// The exchange failed: no reply in time, not a JSON-RPC reply, a result the model cannot read, or no token from the
    /// credential (a refused login among them).
    /// </summary>
    /// <remarks>Debug: the exception is the caller's, who decides what it means and logs it once at the level it chooses.</remarks>
    public static void Failed(ILogger logger, string method, long requestId, string errorType, Exception failure)
    {
        Exception? exception = ZabbixLoggableFailure.Of(failure, out string detail);
        Failed(logger, method, requestId, errorType, exception, detail);
    }

    [LoggerMessage(EventId = 4003, Level = LogLevel.Debug, Message = "JSON-RPC {Method} #{RequestId} failed ({ErrorType}): {Detail}")]
    private static partial void Failed(ILogger logger, string method, long requestId, string errorType, Exception? exception, [ZabbixPeerText] string detail);

    /// <summary>The server refused the session before running the method; the credential logs in again and the call is sent once more.</summary>
    [LoggerMessage(EventId = 4004, Level = LogLevel.Information, Message = "JSON-RPC {Method} #{RequestId}: the session was refused ({Kind}); logging in again and re-sending once")]
    public static partial void SessionRenewing(ILogger logger, string method, long requestId, ZabbixApiErrorKind kind);

    /// <summary>The server's API version was read.</summary>
    [LoggerMessage(EventId = 4005, Level = LogLevel.Information, Message = "Zabbix server {Server} at {Endpoint} speaks API {Version}")]
    public static partial void ApiVersion(ILogger logger, string server, Uri endpoint, Version version);

    /// <summary>A disposed client ended its credential's login session (<c>user.logout</c>).</summary>
    [LoggerMessage(EventId = 4006, Level = LogLevel.Debug, Message = "Zabbix server {Server}: the login session was logged out")]
    public static partial void LoggedOut(ILogger logger, string server);

    /// <summary>A disposed client could not end its credential's login session; the server expires it.</summary>
    public static void LogoutFailed(ILogger logger, string server, string errorType, Exception failure)
    {
        Exception? exception = ZabbixLoggableFailure.Of(failure, out string detail);
        LogoutFailed(logger, server, errorType, exception, detail);
    }

    [LoggerMessage(EventId = 4007, Level = LogLevel.Debug, Message = "Zabbix server {Server}: user.logout failed ({ErrorType}); the login session is left to expire: {Detail}")]
    private static partial void LogoutFailed(ILogger logger, string server, string errorType, Exception? exception, [ZabbixPeerText] string detail);
}
