// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>A record selected by a unique identity must be unambiguous, especially before a write.</summary>
internal static class ZabbixLookup
{
    internal static T? Single<T>(IReadOnlyList<T> records) where T : class => records.Count switch
    {
        0 => null,
        1 => records[0],
        _ => throw new InvalidDataException("Zabbix returned multiple records for a single identity."),
    };
}
