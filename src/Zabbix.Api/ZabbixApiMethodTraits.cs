// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>What a method does, as the Zabbix source states it (<see cref="ZabbixApiMethodInfo.Traits"/>).</summary>
[Flags]
public enum ZabbixApiMethodTraits
{
    /// <summary>A write that isn't safe to repeat, and that a caller without a session may send.</summary>
    None = 0,

    /// <summary>Nothing reachable from the method writes (no <c>DB::insert</c>/<c>update</c>/<c>delete</c>, audit or server call).</summary>
    Read = 1,

    /// <summary>Sending it twice leaves the state sending it once does: every read, and the writes the API description marks safe to repeat.</summary>
    Idempotent = 2,

    /// <summary>It needs a session or a token: its <c>requiresAuthentication()</c>.</summary>
    RequiresAuthentication = 4,
}
