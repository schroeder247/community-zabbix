// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix;

/// <summary>
/// The exception that is thrown when the server's Zabbix version does not have the method, or does not take a field of
/// its request or get parameters. Thrown before anything is sent; <see cref="ZabbixApiMethods.Supports"/> and
/// <see cref="ZabbixApiMethods.SupportsField"/> are the Tester-Doers that avoid it.
/// </summary>
public sealed class ZabbixVersionException : NotSupportedException, IZabbixErrorTyped
{
    /// <summary>A refusal with no detail.</summary>
    public ZabbixVersionException()
    {
    }

    /// <summary>A refusal with a message.</summary>
    /// <param name="message">The message.</param>
    public ZabbixVersionException(string? message) : base(message)
    {
    }

    /// <summary>A refusal with a message and a cause.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public ZabbixVersionException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>
    /// The method refused for <paramref name="serverVersion"/>, as the client throws it: the message, <see cref="Since"/>,
    /// <see cref="RemovedIn"/> and <see cref="Replacement"/> come from <paramref name="capability"/>. A fake client builds
    /// one from what <see cref="ZabbixApiMethods.TryGet"/> answers.
    /// </summary>
    /// <param name="method">The API method.</param>
    /// <param name="serverVersion">The server's version.</param>
    /// <param name="capability">What the table says about the method.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serverVersion"/> or <paramref name="capability"/> is <see langword="null"/>.</exception>
    public ZabbixVersionException(ZabbixApiMethod method, Version serverVersion, ZabbixApiMethodInfo capability)
        : base(Describe(method, serverVersion, capability))
    {
        Method = method;
        ServerVersion = serverVersion;
        Since = capability.Since;
        RemovedIn = capability.RemovedIn;
        Replacement = capability.Replacement;
    }

    /// <summary>
    /// A server too old for what was asked of it, with the reason in <paramref name="message"/> and the failure that caused it,
    /// if any. The message comes first, as in every exception's constructors; the version and the cause follow, so a
    /// <see langword="null"/> cause binds this constructor and no other.
    /// </summary>
    /// <param name="message">The reason, a sentence.</param>
    /// <param name="serverVersion">The server's version.</param>
    /// <param name="innerException">The failure that caused this one, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serverVersion"/> is <see langword="null"/>.</exception>
    public ZabbixVersionException(string? message, Version serverVersion, Exception? innerException)
        : base(message, innerException)
    {
        ArgumentNullException.ThrowIfNull(serverVersion);
        ServerVersion = serverVersion;
    }

    /// <summary>A request field or get option <paramref name="serverVersion"/> does not take: not yet, or no longer.</summary>
    /// <param name="serverVersion">The server's version.</param>
    /// <param name="field">What the field table says about the field.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serverVersion"/> or <paramref name="field"/> is <see langword="null"/>.</exception>
    public ZabbixVersionException(Version serverVersion, ZabbixApiField field)
        : base(Describe(serverVersion, field))
    {
        Method = field.Method;
        Field = field.Field;
        ServerVersion = serverVersion;
        Since = field.Since;
        RemovedIn = field.RemovedIn;
        Replacement = field.Replacement;
    }

    /// <summary>The API method, e.g. <see cref="ZabbixApiMethod.HostMassUpdate"/>; <see langword="null"/> when the refusal names none.</summary>
    public ZabbixApiMethod? Method { get; }

    /// <summary>The request field or get option the server does not take, e.g. <c>hostids</c>; null when the whole method is missing.</summary>
    public string? Field { get; }

    /// <summary>What to use instead, when the source names it: a field (<c>hosts</c>) for a refused field, a sentence for a removed method.</summary>
    public string? Replacement { get; }

    /// <summary>The server's version.</summary>
    public Version? ServerVersion { get; }

    /// <summary>The first version with the method, or with the field when <see cref="Field"/> names one.</summary>
    public Version? Since { get; }

    /// <summary>The first version without it, if it was removed.</summary>
    public Version? RemovedIn { get; }

    // The base constructor's message is composed first, so the arguments are checked here, before it reads them.
    private static string Describe(ZabbixApiMethod method, Version server, ZabbixApiMethodInfo capability)
    {
        ArgumentNullException.ThrowIfNull(server, "serverVersion");
        ArgumentNullException.ThrowIfNull(capability);
        return capability.RemovedIn is { } removed && ZabbixApiMethods.AtLeast(server, removed)
            ? $"Zabbix {server} does not have {method}: it was removed in {removed.ToString(2)}" + (capability.Replacement is { } use ? $"; {use}." : ".")
            : $"Zabbix {server} does not have {method}: it arrived in {capability.Since.ToString(2)}.";
    }

    private static string Describe(Version server, ZabbixApiField field)
    {
        ArgumentNullException.ThrowIfNull(server, "serverVersion");
        ArgumentNullException.ThrowIfNull(field);
        return field.RemovedIn is { } removed && ZabbixApiMethods.AtLeast(server, removed)
            ? $"Zabbix {server} does not accept {field.Field} in {field.Method}: it was removed in {removed.ToString(2)}" + (field.Replacement is { } use ? $"; use {use}." : ".")
            : $"Zabbix {server} does not accept {field.Field} in {field.Method}: it arrived in {field.Since.ToString(2)}.";
    }

    /// <summary>The OpenTelemetry <c>error.type</c>: the call was not made because the server's version does not have it.</summary>
    string IZabbixErrorTyped.ErrorType => "version_unsupported";
}
