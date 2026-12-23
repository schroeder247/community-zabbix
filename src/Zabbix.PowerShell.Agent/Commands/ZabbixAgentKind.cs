// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>Specifies the agent a <see cref="ZabbixAgentSession"/> runs.</summary>
public enum ZabbixAgentKind
{
    /// <summary>An active agent, which asks the server for its checks and sends their values (<c>Start-ZbxActiveAgent</c>).</summary>
    Active = 0,

    /// <summary>A passive agent, which the server connects to and asks for each value (<c>Start-ZbxPassiveAgent</c>).</summary>
    Passive = 1,
}
