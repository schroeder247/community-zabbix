// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.PowerShell.Diagnostics;

/// <summary>One line a session's own loop kept in its ring buffer, for a <c>Get-Zbx&lt;Session&gt;Log</c> cmdlet.</summary>
public sealed record ZabbixSessionLogEntry
{
    /// <summary>Gets when it was logged, on the session's own clock.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>Gets the level.</summary>
    public required LogLevel Level { get; init; }

    /// <summary>Gets the logger's category.</summary>
    public required string Category { get; init; }

    /// <summary>Gets the formatted message.</summary>
    public required string Message { get; init; }
}
