// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// Provides the base of a command over running sessions found by name: the <c>Stop-Zbx*</c> and
/// <c>Get-</c>/<c>Clear-Zbx*Log</c> cmdlets of the agent and proxy sessions. The derived cmdlet says which kind of session
/// it means; the selection, the not-found error and the parameter's contract are here, the same for every kind:
/// names and wildcard patterns, as <c>Get-Zbx*</c> and <c>Stop-Job -Name</c> take them, or the sessions themselves.
/// </summary>
public abstract class ZabbixSessionCmdlet : ZabbixCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixSessionCmdlet()
    {
    }

    /// <summary>
    /// The sessions' names (the <c>-Name</c> each was started with), with wildcards, or the sessions themselves, given or
    /// piped: a session binds by its name. Abstract so the derived command declares it with <c>[Parameter(Position = 0,
    /// ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]</c>, <c>[Alias("Session")]</c>,
    /// <c>[SupportsWildcards]</c> and the completer of its own kind, <c>[ZabbixSessionCompleter&lt;TSession&gt;]</c>, which a
    /// base class can't name.
    /// </summary>
    public abstract string[]? Name { get; set; }

    /// <summary>The kind of session, as a message names it (<c>active agent</c>, <c>passive proxy</c>).</summary>
    private protected abstract string SessionKind { get; }

    /// <summary>The not-found error's id (<c>ZabbixAgentNotFound</c>, <c>ZabbixActiveProxyNotFound</c>).</summary>
    private protected abstract string NotFoundErrorId { get; }

    /// <summary>The running sessions of this command's kind, oldest first.</summary>
    private protected abstract IReadOnlyList<IZabbixSession> Running { get; }

    /// <summary>
    /// The running sessions <see cref="Name"/> selects, each once, oldest first (every one of the kind when it is
    /// <see langword="null"/>), which the runspace's context owns. A name without wildcards that no session has is a
    /// non-terminating <c>ObjectNotFound</c> error, and the others are still answered; a pattern that selects none is no
    /// error, as with <c>Get-Process</c>.
    /// </summary>
    private protected IReadOnlyList<IZabbixSession> Selected()
    {
        IReadOnlyList<IZabbixSession> selected = ZabbixSessionNames.Select(Running, Name, out IReadOnlyList<string> missing);
        foreach (string name in missing)
            WriteError(new ErrorRecord(new ItemNotFoundException($"no {SessionKind} session is named '{name}'"), NotFoundErrorId, ErrorCategory.ObjectNotFound, name));
        return selected;
    }
}
