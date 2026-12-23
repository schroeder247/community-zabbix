// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Listening;

/// <summary>Defines the pre-shared keys a listener accepts beside its options', looked up at each handshake, so they may change while it runs.</summary>
internal interface IZabbixPskSource
{
    /// <summary>Whether there is any key now: without one the listener accepts what its options say.</summary>
    bool HasKeys { get; }

    /// <summary>The hex key under an identity, or <see langword="null"/>.</summary>
    string? FindKey(string identity);
}
