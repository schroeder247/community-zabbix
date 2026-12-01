// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// One field of a method's request or get parameters that not every version of the server takes (generated into the
/// field table behind <see cref="ZabbixApiMethods.TryGetField"/>): a get option newer than its get, or gone from it, and a
/// request field a version refuses (its validator no longer lists it and refuses what it does not list, no
/// <c>API_ALLOW_UNEXPECTED</c>), with the field that took its place, as the source names it.
/// </summary>
/// <param name="Method">The API method, as Zabbix routes it.</param>
/// <param name="Field">The wire field.</param>
/// <param name="Since">The first version that takes it.</param>
/// <param name="RemovedIn">The first version that no longer takes it, or null.</param>
/// <param name="Replacement">The field to send instead: the rule's own <c>'replacement'</c>, or the field the older service converted it into (<c>hostids</c> → <c>hosts</c>, <c>CMaintenance.php</c> 7.0:329).</param>
public sealed record ZabbixApiField(ZabbixApiMethod Method, string Field, Version Since, Version? RemovedIn, string? Replacement);
