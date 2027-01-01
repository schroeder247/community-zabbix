// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds a condition on a tag, for the commands that select or match objects by tag.</para>
/// <para type="description">
/// The <c>-Tag</c> of <c>Get-ZbxHost</c>, <c>Get-ZbxItem</c>, <c>Get-ZbxProblem</c> and the other <c>Get-</c> commands of
/// tagged objects takes it, as do the <c>-Tag</c> of <c>New-ZbxMaintenance</c> and <c>New-ZbxConnector</c>, the
/// <c>-ProblemTag</c> of <c>New-ZbxService</c>, the <c>-ServiceTag</c> of <c>New-ZbxSla</c>, and their <c>Set-</c> commands.
/// Each of them also takes the common conditions without this command: <c>-Tag @{ env = 'prod' }</c> is a tag equal to a
/// value, and <c>-Tag env</c> a tag that exists. Use this command for the other operators.
/// </para>
/// <para type="description">
/// Not every place takes every operator: a service's problem tags and an SLA's service tags are <c>Equal</c> or
/// <c>Like</c>, and a maintenance's <c>Equal</c> or <c>Like</c>. The command that takes the condition refuses one it has
/// not. Nothing is sent to the server, so the command needs no connection.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxTagFilter")]
[OutputType(typeof(ZabbixTagFilter))]
public sealed class NewZbxTagFilterCommand : ZabbixBuilderCmdlet
{
    /// <summary>The tag's name.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrWhiteSpace]
    public string Tag { get; set; } = null!;

    /// <summary>The value the operator compares the tag's value with. <c>Exists</c> and <c>NotExists</c> use none.</summary>
    [Parameter(Position = 1, ValueFromPipelineByPropertyName = true)]
    [AllowEmptyString]
    public string? Value { get; set; }

    /// <summary>
    /// How the tag's value is compared: <c>Equal</c> (the default with <c>-Value</c>), <c>NotEqual</c>, <c>Like</c>
    /// (contains the text), <c>NotLike</c>, <c>Exists</c> (the default without <c>-Value</c>) or <c>NotExists</c>.
    /// </summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixTagOperator? Operator { get; set; }

    /// <inheritdoc/>
    private protected override object Build()
        => new ZabbixTagFilter { Tag = Tag, Operator = Operator ?? (Value is null ? ZabbixTagOperator.Exists : ZabbixTagOperator.Equal), Value = Value };
}
