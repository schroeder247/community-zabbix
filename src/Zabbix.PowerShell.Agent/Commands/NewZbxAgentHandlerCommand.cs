// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds a key name/scriptblock binding for piping into <c>Register-ZbxAgentHandler</c>, so a
/// catalogue of handlers can be built once and registered onto several sessions. Rows with a <c>KeyName</c> and a
/// <c>ScriptBlock</c> column can be piped in: one binding comes out for each.</para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxAgentHandler")]
[OutputType(typeof(ZabbixAgentHandlerBinding))]
public sealed class NewZbxAgentHandlerCommand : ZabbixCmdlet
{
    /// <summary>The name of the item key the scriptblock answers, without parameters (<c>app.queue</c>, not <c>app.queue[orders]</c>): the scriptblock answers the key with any parameters.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixAgentKeyName]
    public string KeyName { get; set; } = null!;

    /// <summary>The scriptblock; receives the dispatched key, then the values of <c>-ArgumentList</c>, and returns the answer. It runs in a runspace of the session's own, in this session's language mode; <c>$using:name</c> reads a variable of this scope, once, now.</summary>
    [Parameter(Mandatory = true, Position = 1, ValueFromPipelineByPropertyName = true)]
    public ScriptBlock ScriptBlock { get; set; } = null!;

    /// <summary>
    /// Values the scriptblock receives after the key, as <c>Invoke-Command -ArgumentList</c> hands them over: data the
    /// scriptblock reads, which never becomes code.
    /// </summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public object?[]? ArgumentList { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput() => WriteResult(new ZabbixAgentHandlerBinding { KeyName = KeyName, ScriptBlock = ScriptBlock, ArgumentList = ArgumentList ?? [], Script = CaptureScript(ScriptBlock) });
}
