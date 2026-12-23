// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.Commands;

/// <summary>Specifies the part of the server or a proxy <c>Invoke-ZbxDiagnostic</c> asks about.</summary>
public enum ZabbixDiagnosticSection
{
    /// <summary>The history cache: the values received and not yet written to the database.</summary>
    HistoryCache = 0,

    /// <summary>The value cache: the history values triggers and calculated items read.</summary>
    ValueCache = 1,

    /// <summary>The preprocessing queue.</summary>
    Preprocessing = 2,

    /// <summary>The alert queue.</summary>
    Alerting = 3,

    /// <summary>The queue of low-level discovery values.</summary>
    LowLevelDiscovery = 4,
}
