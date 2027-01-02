// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Builds an override operation for the -Operation of New-ZbxLldOverride.</para>
/// <para type="description">
/// An operation picks the prototypes of one kind, all of them or the ones whose name matches, and says what is different in
/// the objects made from them. Each kind takes its own changes: an item its update interval, history, trends, status and
/// tags; a trigger its severity, status and tags; a host its status, templates, tags and inventory mode; a graph and a
/// discovery rule only whether they are created, and a discovery rule its status and update interval too. Nothing is sent to
/// the server, so the command needs no connection.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.New, "ZbxLldOverrideOperation")]
[OutputType(typeof(ZabbixDiscoveryRuleOverrideOperationRequest))]
public sealed class NewZbxLldOverrideOperationCommand : ZabbixBuilderCmdlet
{
    /// <summary>The kind of prototype the operation changes.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    public ZabbixOperationObject OperationObject { get; set; }

    /// <summary>The text the prototype's name is compared with; every prototype of the kind when omitted.</summary>
    [Parameter(Position = 1, ValueFromPipelineByPropertyName = true)]
    public string? Value { get; set; }

    /// <summary>How the name is compared with <c>-Value</c>: <c>Equal</c>, <c>NotEqual</c>, <c>Like</c> (contains), <c>NotLike</c>, <c>RegularExpression</c> or <c>NotRegularExpression</c>; the server takes <c>Equal</c> when omitted.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixConditionOperator? Operator { get; set; }

    /// <summary>Whether the objects are created at all.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixDiscoverMode? Discover { get; set; }

    /// <summary>Whether the objects are created enabled or disabled.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixPrototypeStatus? Status { get; set; }

    /// <summary>The update interval of the items or discovery rules.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixValue<ZabbixInterval>]
    public ZabbixInterval? Delay { get; set; }

    /// <summary>How long the items' history is kept.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixValue<ZabbixDuration>]
    public ZabbixDuration? History { get; set; }

    /// <summary>How long the items' trends are kept.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixValue<ZabbixDuration>]
    public ZabbixDuration? Trends { get; set; }

    /// <summary>The severity of the triggers.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixSeverity? Severity { get; set; }

    /// <summary>The tags of the items, triggers or hosts: <c>New-ZbxTag</c>'s output, or a hashtable of names to values.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [ZabbixTagPair]
    public ZabbixTagRequest[]? Tag { get; set; }

    /// <summary>The templates linked to the hosts: ids, or the objects from <c>Get-ZbxTemplate</c>.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    [Alias("TemplateId")]
    [ZabbixReference<ZabbixTemplate>(IdsOnly = true)]
    [ZabbixIdCompleter<ZabbixTemplate>]
    public ZabbixReference<ZabbixTemplate>[]? Template { get; set; }

    /// <summary>How the hosts' inventory is filled in.</summary>
    [Parameter(ValueFromPipelineByPropertyName = true)]
    public ZabbixHostInventoryMode? InventoryMode { get; set; }

    /// <inheritdoc/>
    private protected override object Build()
    {
        ZabbixDiscoveryRuleOverrideOperationRequest given = Given();
        // An operation read from the server holds what it sets in records of its own (OperationStatus.Status), which bind no
        // parameter by name: each stands where the parameter is not given.
        if (InputObject?.BaseObject is not ZabbixLowLevelDiscoveryReadOverrideOperation) return given;
        ZabbixDiscoveryRuleOverrideOperationRequest read = ZabbixJsonBinder.Bind(InputObject, ZabbixContracts.Of<ZabbixDiscoveryRuleOverrideOperationRequest>());
        return given with
        {
            OperationDiscover = given.OperationDiscover ?? read.OperationDiscover,
            OperationStatus = given.OperationStatus ?? read.OperationStatus,
            OperationPeriod = given.OperationPeriod ?? read.OperationPeriod,
            OperationHistory = given.OperationHistory ?? read.OperationHistory,
            OperationTrends = given.OperationTrends ?? read.OperationTrends,
            OperationSeverity = given.OperationSeverity ?? read.OperationSeverity,
            OperationTag = given.OperationTag ?? read.OperationTag,
            OperationTemplate = given.OperationTemplate ?? read.OperationTemplate,
            OperationInventory = given.OperationInventory ?? read.OperationInventory,
        };
    }

    private ZabbixDiscoveryRuleOverrideOperationRequest Given() => new()
    {
        OperationObject = OperationObject,
        Operator = Operator,
        Value = Value,
        OperationDiscover = Discover is { } discover ? new() { Discover = discover } : null,
        OperationStatus = Status is { } status ? new() { Status = status } : null,
        OperationPeriod = Delay is { } delay ? new() { Delay = delay } : null,
        OperationHistory = History is { } history ? new() { History = history } : null,
        OperationTrends = Trends is { } trends ? new() { Trends = trends } : null,
        OperationSeverity = Severity is { } severity ? new() { Severity = severity } : null,
        OperationTag = Tag is null ? null : [.. Tag.Select(tag => new ZabbixDiscoveryRuleOverrideOperationTagRequest { Tag = tag.Tag, Value = tag.Value })],
        OperationTemplate = Template is null ? null : [.. Template.Select(template => new ZabbixDiscoveryRuleOverrideOperationTemplateRequest { TemplateId = template.RequireId(nameof(Template)) })],
        OperationInventory = InventoryMode is { } mode ? new() { InventoryMode = mode } : null,
    };
}
