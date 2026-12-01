// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Registers a scriptblock as a running active-proxy session's task handler: runs a task the
/// server hands back in an upload's acknowledgement.</para>
/// <para type="description">
/// The scriptblock runs on the session's own dedicated
/// runspace, receiving the task (a <c>ZabbixProxyTask</c>) as its argument; for a remote command its last output becomes
/// the result's <c>info</c> text, reported back as a success — throwing reports a failure with the exception's message
/// instead. The result is pushed as a small follow-up page right after the tasks arrive. A task with no result in
/// Zabbix's protocol, such as check-now, runs the scriptblock and reports nothing.
/// </para>
/// </summary>
/// <remarks>The task type is <see cref="ZabbixProxyTask"/>.</remarks>
[Cmdlet(VerbsLifecycle.Register, "ZbxActiveProxyTaskHandler")]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class RegisterZbxActiveProxyTaskHandlerCommand : ZabbixCmdlet
{
    /// <summary>The running active-proxy session's name (<c>Start-ZbxActiveProxy</c>'s <c>-Name</c>).</summary>
    // Not by property name: a piped active-proxy session's own Session property is its uplink's token, not its name.
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string Session { get; set; } = null!;

    /// <summary>The handler; receives the task, returns the text to report back as a remote command's result.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    public ScriptBlock ScriptBlock { get; set; } = null!;

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (!ZabbixContext.Sessions.TryGet(Session, out ZabbixActiveProxySession? session))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no active-proxy session is named '{Session}'"), "ZabbixActiveProxyNotFound", ErrorCategory.ObjectNotFound, Session));
            return;
        }
        session.RegisterTaskHandler(ScriptBlock);
        if (PassThru) WriteObject(session);
    }
}
