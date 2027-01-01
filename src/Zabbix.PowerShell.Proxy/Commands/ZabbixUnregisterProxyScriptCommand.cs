// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// The shared body of the proxy sessions' <c>Unregister-*</c> commands, each the pair of a <c>Register-*</c> command:
/// takes what that command registered away from the running session, confirmed with <c>ShouldProcess</c> unless
/// <see cref="Force"/>, as <c>Unregister-ZbxAgentHandler</c> does. Nothing registered is a non-terminating
/// <c>ObjectNotFound</c> error. The session keeps running.
/// </summary>
/// <typeparam name="TSession">The kind of session the command unregisters from.</typeparam>
public abstract class ZabbixUnregisterProxyScriptCommand<TSession> : ZabbixCmdlet
    where TSession : class
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixUnregisterProxyScriptCommand()
    {
    }

    /// <summary>
    /// The running session: the object <c>Get-</c> or a start's <c>-PassThru</c> writes, or its name. Abstract so the derived
    /// command declares it with <c>[Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]</c>, <c>[Alias("Name")]</c>
    /// and the binding and completer of its kind, which a generic base can't name.
    /// </summary>
    public abstract TSession Session { get; set; }

    /// <summary>Skips the confirmation prompt. <c>-WhatIf</c> still previews.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>The session's name, for the messages.</summary>
    private protected abstract string SessionName { get; }

    /// <summary>What the command takes away, as its messages name it (<c>task handler</c>, <c>configuration handler</c>).</summary>
    private protected abstract string What { get; }

    /// <summary>Whether the session has it registered.</summary>
    private protected abstract bool IsRegistered { get; }

    /// <summary>Takes it away.</summary>
    private protected abstract void Unregister();

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (!IsRegistered)
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no {What} is registered on the session '{SessionName}'"), "ZabbixProxyHandlerNotFound", ErrorCategory.ObjectNotFound, SessionName));
            return;
        }
        if (ShouldProcessUnlessForced($"{What} on session '{SessionName}'", "Unregister proxy handler", Force)) Unregister();
    }
}
