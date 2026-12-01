// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Describes one API method as the Zabbix source states it (generated into <see cref="ZabbixApiMethods.All"/>).
/// </summary>
/// <param name="Method">The method, named as Zabbix routes it (lower case; the server lower-cases what it is sent).</param>
/// <param name="Since">The first version with the method.</param>
/// <param name="RemovedIn">The first version without it, or null.</param>
/// <param name="MinimumUserType">The least user type <c>ACCESS_RULES</c> admits, or null when anyone may call it.</param>
/// <param name="Traits">Whether it reads, whether it's safe to repeat, and whether it needs a session.</param>
/// <param name="AcceptsAuthenticationSince">The version from which the server also accepts an <c>Authorization</c> header on an anonymous method.</param>
/// <param name="Replacement">What to use where the method is gone.</param>
public sealed record ZabbixApiMethodInfo(
    ZabbixApiMethod Method,
    Version Since,
    Version? RemovedIn,
    ZabbixRoleType? MinimumUserType,
    ZabbixApiMethodTraits Traits,
    Version? AcceptsAuthenticationSince,
    string? Replacement)
{
    /// <summary>Gets whether nothing reachable from the method writes (<see cref="ZabbixApiMethodTraits.Read"/>).</summary>
    public bool IsRead => (Traits & ZabbixApiMethodTraits.Read) != 0;

    /// <summary>Gets whether sending the method twice has the effect of sending it once (<see cref="ZabbixApiMethodTraits.Idempotent"/>).</summary>
    public bool IsIdempotent => (Traits & ZabbixApiMethodTraits.Idempotent) != 0;

    /// <summary>Gets whether the method needs a session or a token; false for the methods called before a session exists (<see cref="ZabbixApiMethodTraits.RequiresAuthentication"/>).</summary>
    public bool RequiresAuthentication => (Traits & ZabbixApiMethodTraits.RequiresAuthentication) != 0;
}
