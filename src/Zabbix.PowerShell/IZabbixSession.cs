// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// Represents something the PowerShell session keeps running between commands: a watcher, an agent, a proxy. It is
/// started by one command, found by name by the next, and stopped by <c>Stop-</c>, by <c>Remove-Module</c> or by the
/// runspace closing — never by a process-wide registry. Every kind of session is one of these, whichever module starts
/// it, so <c>Wait-ZbxSession</c> takes them all; only the modules' own session types implement it.
/// </summary>
public interface IZabbixSession : IAsyncDisposable
{
    /// <summary>The name the session knows it by (unique within its kind, case-insensitive).</summary>
    string Name { get; }

    /// <summary>When it was started.</summary>
    DateTimeOffset Started { get; }
}
