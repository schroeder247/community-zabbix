// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Management.Automation;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// The shared body of the proxy sessions' <c>Register-*</c> commands: finds the running session by name, registers the
/// scriptblock on it with the values of <see cref="ArgumentList"/>, and writes the session with <see cref="PassThru"/>.
/// Each scriptblock runs on the session's own <see cref="ZabbixScriptRunspace"/>, from its text alone, so what it needs
/// from the caller comes as an argument, never spliced into its code.
/// </summary>
/// <typeparam name="TSession">The kind of session the command registers on.</typeparam>
public abstract class ZabbixRegisterProxyScriptCommand<TSession> : ZabbixCmdlet
    where TSession : class
{
    /// <summary>The running session's name: <c>Start-ZbxActiveProxy</c>'s or <c>Start-ZbxPassiveProxy</c>'s <c>-Name</c>.</summary>
    // Not by property name: a piped active-proxy session's own Session property is its token, not its name.
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string Session { get; set; } = null!;

    /// <summary>The scriptblock: it receives what the command's description says, then the values of <c>-ArgumentList</c>.</summary>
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

    /// <summary>The session kind the not-found error names: <c>active-proxy</c> or <c>passive-proxy</c>.</summary>
    private protected abstract string Kind { get; }

    /// <summary>The not-found error's id.</summary>
    private protected abstract string NotFoundErrorId { get; }

    /// <summary>Finds the running session of this kind named <paramref name="name"/>.</summary>
    /// <param name="name">The session's name.</param>
    /// <param name="session">The session, when one runs under that name.</param>
    private protected abstract bool TryGetSession(string name, [NotNullWhen(true)] out TSession? session);

    /// <summary>Registers the scriptblock on the session.</summary>
    /// <param name="session">The running session.</param>
    /// <param name="scriptBlock">The scriptblock.</param>
    /// <param name="arguments">The values it receives after the session's own.</param>
    private protected abstract void Register(TSession session, ScriptBlock scriptBlock, IReadOnlyList<object?> arguments);

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (!TryGetSession(Session, out TSession? session))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no {Kind} session is named '{Session}'"), NotFoundErrorId, ErrorCategory.ObjectNotFound, Session));
            return;
        }
        Register(session, ScriptBlock, ArgumentList ?? []);
        if (PassThru) WriteObject(session);
    }
}
