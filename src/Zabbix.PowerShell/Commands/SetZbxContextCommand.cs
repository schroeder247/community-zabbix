// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Makes a connected server the current one.</para>
/// <para type="description">Commands talk to the current server when no -Connection is given. Set-ZbxContext makes
/// another connection of this runspace current, by its name or by the object Connect-ZbxServer -PassThru wrote, so a
/// session with two servers (production and a standby) switches between them without -Connection on every command. It
/// changes this runspace only and sends nothing to a server. After Disconnect-ZbxServer closes the current server, no
/// other becomes current until this command names one.</para>
/// </summary>
/// <remarks>
/// <c>Set</c>, as <c>Set-Location</c> changes the session's current location: it supports <c>-WhatIf</c> and
/// <c>-Force</c> as every <c>Set-</c> command here does, at low impact, so it asks only when <c>$ConfirmPreference</c> is
/// lowered to Low.
/// </remarks>
[Cmdlet(VerbsCommon.Set, "ZbxContext", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Low)]
[OutputType(typeof(ZabbixContext))]
public sealed class SetZbxContextCommand : ZabbixCmdlet
{
    /// <summary>The connection to make current: its name (completed from <c>Get-ZbxContext</c>), or the connection object.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ZabbixConnectionTransformation]
    [ZabbixConnectionCompleter]
    public ZabbixConnection? Connection { get; set; }

    /// <summary>Writes the context, with its new current server, to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Makes the server current without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        ZabbixConnection connection = Connection!;
        if (!ShouldProcessUnlessForced(connection.Name, "Make the current server", Force)) return;
        // A connection the name does not hold in this runspace: another runspace's, or one disconnected since it was read.
        if (!ZabbixContext.TrySetCurrent(connection))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"this session has no connection '{connection.Name}': connect it here, or name one of Get-ZbxContext's servers"),
                "ZabbixConnectionNotFound", ErrorCategory.ObjectNotFound, connection.Name));
            return;
        }
        if (PassThru) WriteResult(ZabbixContext);
    }
}
