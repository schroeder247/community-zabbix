// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Unregisters the scriptblock handlers of item keys on a running active or passive agent session.</para>
/// <para type="description">
/// Removes the scriptblock a <c>Register-Zbx*AgentHandler</c> registered for each <c>-Key</c>, and gives back the answer it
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
    /// <summary>The running agent session's name (<c>Start-ZbxActiveAgent</c>/<c>Start-ZbxPassiveAgent</c>'s <c>-Name</c>).</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string Session { get; set; } = null!;

    /// <summary>The item keys' names whose scriptblocks to remove; a binding from <c>New-ZbxAgentHandler</c> binds its own key.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrEmpty]
    public string[] Key { get; set; } = [];

    /// <summary>Unregisters without the confirmation prompt a <c>$ConfirmPreference</c> of Medium or lower asks for; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (!ZabbixContext.Sessions.TryGet(Session, out ZabbixAgentSession? session))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no agent session is named '{Session}'"), "ZabbixAgentNotFound", ErrorCategory.ObjectNotFound, Session));
            return;
        }
        foreach (string key in Key)
        {
            if (!session.HasRegisteredHandler(key))
            {
                WriteError(new ErrorRecord(
                    new ItemNotFoundException($"no scriptblock is registered for the key '{key}' on the agent session '{Session}'"), "ZabbixAgentHandlerNotFound", ErrorCategory.ObjectNotFound, key));
                continue;
            }
            if (!ShouldProcessUnlessForced($"key '{key}' on agent session '{Session}'", "Unregister agent handler", Force)) continue;
            _ = session.UnregisterHandler(key);
        }
    }
}
