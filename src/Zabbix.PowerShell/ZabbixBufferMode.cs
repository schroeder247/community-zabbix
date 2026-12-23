// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// Specifies where an agent's or a proxy's session keeps the values the server hasn't taken yet (<c>-BufferMode</c>), by the
/// words of Zabbix proxy's <c>ProxyBufferMode</c>.
/// </summary>
public enum ZabbixBufferMode
{
    /// <summary>In memory: what is waiting when the session ends is lost.</summary>
    Memory = 0,

    /// <summary>In files on disk: every value is written before it's sent, and outlives the session and the machine's restart.</summary>
    Disk = 1,

    /// <summary>In memory, and in files on disk once the memory fills or a value has waited too long: only what memory held when the process was killed is lost.</summary>
    Hybrid = 2,
}
