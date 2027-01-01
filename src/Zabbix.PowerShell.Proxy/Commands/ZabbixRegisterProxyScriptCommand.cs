// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// The shared body of the proxy sessions' <c>Register-*</c> commands: registers the scriptblock on the running session with the values of <see cref="ArgumentList"/>, and writes the session with <see cref="PassThru"/>.
/// Each scriptblock runs on the session's own <see cref="ZabbixScriptRunspace"/>, from its text alone, so what it needs
/// from the caller comes as an argument, never spliced into its code.
/// </summary>
/// <typeparam name="TSession">The kind of session the command registers on.</typeparam>
public abstract class ZabbixRegisterProxyScriptCommand<TSession> : ZabbixCmdlet
    where TSession : class
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixRegisterProxyScriptCommand()
    {
    }

    /// <summary>
    /// The running session: the object <c>Get-</c> or a start's <c>-PassThru</c> writes, or its name. Abstract so the derived
    /// command declares it with <c>[Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]</c>, <c>[Alias("Name")]</c> and the binding and completer of its
    /// kind, <c>[ZabbixSession&lt;TSession&gt;]</c> and <c>[ZabbixSessionCompleter&lt;TSession&gt;]</c>, which a generic
    /// base can't name. Never by property name: a piped active-proxy session's own <c>Session</c> property is its token.
    /// </summary>
    public abstract TSession Session { get; set; }

    /// <summary>The scriptblock: it receives what the command's description says, then the values of <c>-ArgumentList</c>. It runs in a runspace of the session's own, in this session's language mode; <c>$using:name</c> reads a variable of this scope, once, now.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    public ScriptBlock ScriptBlock { get; set; } = null!;

    /// <summary>
    /// Values the scriptblock receives after the session's own arguments, as <c>Invoke-Command -ArgumentList</c> hands them
    /// over: data the scriptblock reads, such as an inventory, which never becomes code.
    /// </summary>
    [Parameter]
    public object?[]? ArgumentList { get; set; }

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Registers the scriptblock on the session.</summary>
    /// <param name="session">The running session.</param>
    /// <param name="script">The scriptblock, with its <c>$using:</c> values and this session's language mode (<see cref="ZabbixHandlerScript"/>).</param>
    /// <param name="arguments">The values it receives after the session's own.</param>
    private protected abstract void Register(TSession session, ZabbixHandlerScript script, IReadOnlyList<object?> arguments);

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        Register(Session, CaptureScript(ScriptBlock), ArgumentList ?? []);
        if (PassThru) WriteResult(Session);
    }
}
