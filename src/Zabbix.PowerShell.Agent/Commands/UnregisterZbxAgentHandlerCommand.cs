// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Unregisters the scriptblock handlers of item keys on a running active or passive agent session.</para>
/// <para type="description">
/// Removes the scriptblock a <c>Register-ZbxAgentHandler</c> registered for each <c>-KeyName</c>, and gives back the answer it
/// replaced: a built-in, bundled or plugin key of the same name answers again from the session's next check, and any other
/// key is no longer answered. A key no scriptblock was registered for is an <c>ObjectNotFound</c> error. Supports
/// <c>-WhatIf</c> and <c>-Confirm</c> (ConfirmImpact Medium).
/// </para>
/// </summary>
/// <remarks>
/// The pair of <c>Register-ZbxAgentHandler</c>, as <c>Unregister-Event</c> is of <c>Register-ObjectEvent</c>, with its
/// <c>-WhatIf</c>, <c>-Confirm</c> and <c>-Force</c>: the session remembers what each key answered before its first
/// scriptblock (<see cref="ZabbixAgentSession.UnregisterHandler(string)"/>), so a handler can be taken off a running
/// session without restarting it.
/// </remarks>
[Cmdlet(VerbsLifecycle.Unregister, "ZbxAgentHandler", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
public sealed class UnregisterZbxAgentHandlerCommand : ZabbixCmdlet
{
    /// <summary>
    /// The running agent session, active or passive: the session object, or its name (<c>Start-ZbxActiveAgent</c>'s or
    /// <c>Start-ZbxPassiveAgent</c>'s <c>-Name</c>), named or piped. A name no session has fails the binding.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Name")]
    [ZabbixSession<ZabbixAgentSession>]
    [ZabbixSessionCompleter<ZabbixAgentSession>]
    public ZabbixAgentSession Session { get; set; } = null!;

    /// <summary>
    /// The names of the item keys whose scriptblocks to remove; a binding from <c>New-ZbxAgentHandler</c> binds its own
    /// <c>KeyName</c> by property name. The pipeline's value is the session (<c>Get-ZbxSession web | Unregister-ZbxAgentHandler -KeyName app.health</c>).
    /// </summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrEmpty]
    [ZabbixAgentKeyName]
    [ZabbixAgentKeyCompleter(RegisteredOnly = true)]
    public string[] KeyName { get; set; } = [];

    /// <summary>Unregisters without the confirmation prompt a <c>$ConfirmPreference</c> of Medium or lower asks for; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        ZabbixAgentSession session = Session;
        foreach (string key in Visit(KeyName))
        {
            if (!session.HasRegisteredHandler(key))
            {
                WriteError(new ErrorRecord(
                    new ItemNotFoundException($"no scriptblock is registered for the key '{key}' on the agent session '{session.Name}'"), "ZabbixAgentHandlerNotFound", ErrorCategory.ObjectNotFound, key));
                continue;
            }
            if (!ShouldProcessUnlessForced($"key '{key}' on agent session '{session.Name}'", "Unregister agent handler", Force)) continue;
            _ = session.UnregisterHandler(key);
        }
    }
}
