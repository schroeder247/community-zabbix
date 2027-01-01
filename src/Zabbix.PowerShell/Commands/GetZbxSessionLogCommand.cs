// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Gets the recent log lines of running agent and proxy sessions.</para>
/// <para type="description">
/// A session works in the background, off any command's pipeline, and keeps its recent log lines. This command reads them,
/// newest last, without changing them; <c>Clear-ZbxSessionLog</c> empties them. Each line carries its session's name as
/// <c>Session</c>. A watch keeps no log: its failures are the errors <c>Receive-Job</c> writes.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Get, "ZbxSessionLog", DefaultParameterSetName = ZabbixParameterSets.ByName)]
[OutputType(typeof(ZabbixSessionLogEntry))]
public sealed class GetZbxSessionLogCommand : ZabbixSessionCmdlet
{
    /// <summary>
    /// The sessions' names (the <c>-Name</c> each was started with), with wildcards, given or piped as text: every
    /// session that has the name, of whichever kind; <c>*</c> is every session. A name without wildcards that no session
    /// has is an <c>ObjectNotFound</c> error; a pattern that matches none does nothing.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ParameterSetName = ZabbixParameterSets.ByName)]
    [SupportsWildcards]
    [ValidateNotNullOrEmpty]
    [ZabbixAnySessionCompleter]
    public override string[]? Name { get; set; }

    /// <summary>Only the last N entries of each session.</summary>
    [Parameter]
    [ValidateRange(1, 1_000_000)]
    public int? Tail { get; set; }

    /// <summary>Only entries at or above this level.</summary>
    [Parameter]
    public LogLevel? Level { get; set; }

    private protected override bool Concerns(IZabbixSession session) => session is IZabbixLoggedSession;

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        foreach (IZabbixLoggedSession logged in Visit(Selected().OfType<IZabbixLoggedSession>()))
        {
            IEnumerable<ZabbixSessionLogEntry> entries = logged.Logs.Snapshot();
            if (Level is { } level) entries = entries.Where(entry => entry.Level >= level);
            List<ZabbixSessionLogEntry> ordered = [.. entries];
            if (Tail is { } tail && ordered.Count > tail) ordered = ordered[^tail..];
            // The session's name rides on each entry as a note, so the lines of several sessions can be told apart and grouped.
            string session = ((IZabbixSession)logged).Name;
            foreach (ZabbixSessionLogEntry entry in ordered)
            {
                PSObject line = PSObject.AsPSObject(entry);
                line.Properties.Remove("Session");
                line.Properties.Add(new PSNoteProperty("Session", session));
                WriteResult(line);
            }
        }
    }
}
