// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>What every agent-host cmdlet shares: the running session and its handler keys.</summary>
public abstract class ZabbixAgentHostCommand : ZabbixServerCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixAgentHostCommand()
    {
    }

    /// <summary>
    /// The running agent session whose handler keys become items, and which remembers what was created on the server:
    /// the object <c>Get-ZbxActiveAgent</c>, <c>Get-ZbxPassiveAgent</c> or a start's <c>-PassThru</c> writes, or its name
    /// (<c>Start-ZbxActiveAgent</c>'s or <c>Start-ZbxPassiveAgent</c>'s <c>-Name</c>). A name no session has fails the binding.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [ZabbixSession<ZabbixAgentSession>]
    [ZabbixSessionCompleter<ZabbixAgentSession>]
    public ZabbixAgentSession Session { get; set; } = null!;

    private protected bool TryGetRecord(ZabbixAgentSession session, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ZabbixAgentHostRecord? record)
    {
        record = session.HostRecord;
        if (record is null)
        {
            WriteError(new ErrorRecord(
                new InvalidOperationException($"no agent host has been initialised for session '{session.Name}': run Initialize-ZbxAgentHost or Publish-ZbxAgentHost first"),
                "ZabbixAgentHostNotInitialized", ErrorCategory.InvalidOperation, session.Name));
            return false;
        }
        // The record's ids are the server's it was provisioned on: through another connection they name other objects,
        // which Unpublish-ZbxAgentHost would delete.
        // The same server reached again (Connect-ZbxServer once more makes a new connection to the same endpoint) is still
        // the server the ids are from.
        if (record.Connection is { } owner && ConnectedOrNull is { } current && !ReferenceEquals(owner, current) && owner.Endpoint != current.Endpoint)
        {
            WriteError(new ErrorRecord(
                new InvalidOperationException($"session '{session.Name}''s host was provisioned on {owner.Name}, and this command's connection is {current.Name}: its ids name other objects there. Pass -Connection for {owner.Name}, or make it current with Set-ZbxContext."),
                "ZabbixAgentHostOtherServer", ErrorCategory.InvalidOperation, session.Name));
            record = null;
            return false;
        }
        return true;
    }
}
