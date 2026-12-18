// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Protocol;

/// <summary>
/// Marks the failure of an exchange that happened before a byte of the request was written: every node refused the connect
/// or its TLS handshake. Only the link knows the phase, so only the link marks a failure, in its <see cref="Exception.Data"/>
/// under <c>Zabbix.Unsent</c>, and the exception keeps the type it has always had. A failure without the mark, a
/// decorator's own included, counts as committed: the server may have the request (docs/adr/0014-connection-resilience.md,
/// section 2).
/// </summary>
internal static class ZabbixUnsent
{
    /// <summary>The key of the mark in <see cref="Exception.Data"/>.</summary>
    public const string DataKey = "Zabbix.Unsent";

    /// <summary>Marks <paramref name="failure"/> as a request no node received.</summary>
    /// <param name="failure">The exchange's failure.</param>
    public static void Mark(Exception failure) => failure.Data[DataKey] = true;

    /// <summary>Whether <paramref name="failure"/> carries the mark: no node received the request.</summary>
    /// <param name="failure">What an exchange threw.</param>
    /// <returns>Whether the request was never written.</returns>
    public static bool IsUnsent(Exception failure) => failure.Data[DataKey] is true;
}
