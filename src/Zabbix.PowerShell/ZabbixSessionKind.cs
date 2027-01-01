// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>Specifies what an <see cref="IZabbixSession"/> runs.</summary>
public enum ZabbixSessionKind
{
    /// <summary>An active agent, which asks the server for its checks and sends their values (<c>Start-ZbxActiveAgent</c>).</summary>
    ActiveAgent = 0,

    /// <summary>A passive agent, which the server connects to and asks for each value (<c>Start-ZbxPassiveAgent</c>).</summary>
    PassiveAgent = 1,

    /// <summary>An active proxy, which pulls its configuration from the server and uploads its data (<c>Start-ZbxActiveProxy</c>).</summary>
    ActiveProxy = 2,

    /// <summary>A passive proxy, which the server pushes the configuration to and pulls data from (<c>Start-ZbxPassiveProxy</c>).</summary>
    PassiveProxy = 3,

    /// <summary>A watch, which reads the latest values of items over the API (<c>Start-ZbxWatch</c>).</summary>
    Watch = 4,
}
