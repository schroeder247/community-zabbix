// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Describes one API method as the Zabbix source states it (generated into <see cref="ZabbixApiMethods.All"/>).
/// </summary>
public sealed record ZabbixApiMethodInfo
{
    /// <summary>Gets the method, named as Zabbix routes it (lower case; the server lower-cases what it is sent).</summary>
    public required ZabbixApiMethod Method { get; init; }

    /// <summary>Gets the first version with the method.</summary>
    public required Version Since { get; init; }

    /// <summary>Gets the first version without it, or null.</summary>
    public Version? RemovedIn { get; init; }

    /// <summary>Gets the least user type <c>ACCESS_RULES</c> admits, or null when anyone may call it.</summary>
    public ZabbixRoleType? MinimumUserType { get; init; }

    /// <summary>Gets whether it reads, whether it's safe to repeat, and whether it needs a session.</summary>
    public required ZabbixApiMethodTraits Traits { get; init; }

    /// <summary>Gets the version from which the server also accepts an <c>Authorization</c> header on an anonymous method, or null.</summary>
    public Version? AcceptsAuthenticationSince { get; init; }

    /// <summary>Gets what to use where the method is gone, or null.</summary>
    public string? Replacement { get; init; }

    /// <summary>Gets whether nothing reachable from the method writes (<see cref="ZabbixApiMethodTraits.Read"/>).</summary>
    public bool IsRead => (Traits & ZabbixApiMethodTraits.Read) != 0;

    /// <summary>Gets whether sending the method twice has the effect of sending it once (<see cref="ZabbixApiMethodTraits.Idempotent"/>).</summary>
    public bool IsIdempotent => (Traits & ZabbixApiMethodTraits.Idempotent) != 0;

    /// <summary>Gets whether the method needs a session or a token; false for the methods called before a session exists (<see cref="ZabbixApiMethodTraits.RequiresAuthentication"/>).</summary>
    public bool RequiresAuthentication => (Traits & ZabbixApiMethodTraits.RequiresAuthentication) != 0;
}
