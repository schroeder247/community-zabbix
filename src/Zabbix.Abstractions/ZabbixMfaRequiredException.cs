// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Security.Authentication;
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix;

/// <summary>
/// The exception thrown when a <see cref="ZabbixSessionCredential"/>'s user must complete multi-factor authentication,
/// which the API can't do: <c>user.login</c> answers a session the server holds unconfirmed, and the API refuses it. Use a
/// <see cref="ZabbixApiTokenCredential"/> for such a user.
/// </summary>
/// <remarks>
/// It's an <see cref="AuthenticationException"/>, as the credential's refusal has always been, with an <c>error.type</c> of
/// its own, <c>mfa_required</c>: any other <see cref="AuthenticationException"/> the SDK throws is a refused TLS handshake.
/// </remarks>
public sealed class ZabbixMfaRequiredException : AuthenticationException, IZabbixErrorTyped
{
    /// <summary>A refusal with no detail.</summary>
    public ZabbixMfaRequiredException()
    {
    }

    /// <summary>A refusal with a message.</summary>
    /// <param name="message">The message.</param>
    public ZabbixMfaRequiredException(string? message) : base(message)
    {
    }

    /// <summary>A refusal caused by another.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public ZabbixMfaRequiredException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>The OpenTelemetry <c>error.type</c>: <c>mfa_required</c>, never a refused TLS handshake's.</summary>
    string IZabbixErrorTyped.ErrorType => "mfa_required";
}
