// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>Specifies how a remote command a proxy ran ended, as its task result reports it (the result's <c>status</c>).</summary>
public enum ZabbixProxyTaskResultStatus
{
    /// <summary>The command ran, and the result's <c>info</c> is its output (<c>ZBX_TM_REMOTE_COMMAND_COMPLETED</c>, 0 on the wire).</summary>
    Completed = 0,

    /// <summary>The command failed or couldn't run, and the result's <c>info</c> says why (1 on the wire).</summary>
    Failed = 1,
}
