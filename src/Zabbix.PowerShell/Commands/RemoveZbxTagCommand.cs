// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Removes tags from hosts, items, triggers and every other tagged object.</para>
/// <para type="description">
/// Removes every tag named <c>-Name</c> (with <c>-Value</c>, only the one with that value), or the tags <c>-Tag</c> gives, and
/// keeps the object's other tags. Pipe the objects: hosts, templates, items, triggers, web scenarios, services, and item,
/// trigger and host prototypes. Hosts may also be named with <c>-Host</c>. A tag inherited from a template or a host is
/// removed there, not on the object that inherits it.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Remove, "ZbxTag", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium, DefaultParameterSetName = ZabbixTagCommand.NameOnObject)]
[OutputType(typeof(ZabbixHost), typeof(ZabbixTemplate), typeof(ZabbixItem), typeof(ZabbixTrigger), typeof(ZabbixHttpTest), typeof(ZabbixService), typeof(ZabbixItemPrototype), typeof(ZabbixTriggerPrototype), typeof(ZabbixHostPrototype))]
public sealed class RemoveZbxTagCommand : ZabbixTagCommand
{
    /// <summary>Removes without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    /// <remarks>One confirmation, as Add-ZbxTag: a tag is removed, not the object; the second question ShouldContinue adds is for what cannot be undone.</remarks>
    private protected override string Action(string kind) => $"Remove tag {ZabbixTagCommandText.TagList(TagPairs)} from {kind}";

    /// <inheritdoc/>
    private protected override bool Forced => Force;

    /// <inheritdoc/>
    private protected override List<ZabbixTagRequest> Retag(IReadOnlyList<ZabbixTag> tags)
        => [.. tags
            .Where(tag => !TagPairs.Any(removed => string.Equals(tag.Tag, removed.Name, StringComparison.Ordinal) && (removed.Value is null || string.Equals(tag.Value, removed.Value, StringComparison.Ordinal))))
            .Select(tag => tag.ToRequest())];
}
