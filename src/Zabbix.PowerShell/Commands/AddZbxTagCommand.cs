// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Adds tags to hosts, items, triggers and every other tagged object, beside the tags they have.</para>
/// <para type="description">
/// Pipe the objects: hosts, templates, items, triggers, web scenarios, services, and item, trigger and host prototypes.
/// Hosts may also be named with <c>-Host</c>. An API update replaces an object's whole tag list, so this reads each
/// object's tags first and sends them back with the new ones added: existing tags are never lost, and a tag the object
/// already has with the same value is kept once. Every tag goes to every object, and only <c>-PassThru</c>
/// returns the updated objects.
/// </para>
/// </summary>
[Cmdlet(VerbsCommon.Add, "ZbxTag", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium, DefaultParameterSetName = ZabbixTagCommand.NameOnObject)]
[OutputType(typeof(ZabbixHost), typeof(ZabbixTemplate), typeof(ZabbixItem), typeof(ZabbixTrigger), typeof(ZabbixHttpTest), typeof(ZabbixService), typeof(ZabbixItemPrototype), typeof(ZabbixTriggerPrototype), typeof(ZabbixHostPrototype))]
public sealed class AddZbxTagCommand : ZabbixTagCommand
{
    /// <summary>Adds without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    /// <remarks>Adding a tag merges, it removes nothing, so there is no second ShouldContinue gate (ConfirmImpact Medium).</remarks>
    private protected override string Action(string kind) => $"Add tag {ZabbixTagCommandText.TagList(TagPairs)} to {kind}";

    /// <inheritdoc/>
    private protected override bool Forced => Force;

    /// <inheritdoc/>
    private protected override List<ZabbixTagRequest> Retag(IReadOnlyList<ZabbixTag> tags)
    {
        var requests = tags.Select(tag => tag.ToRequest()).ToList();
        // An update refuses a repeated (tag, value) pair (CHost.php:2600 makes the pair unique in the tags rule): a pair
        // the object already carries is kept once.
        foreach ((string name, string? value) in TagPairs)
        {
            var tag = new ZabbixTagRequest { Tag = name, Value = value ?? string.Empty };
            if (!requests.Contains(tag)) requests.Add(tag);
        }
        return requests;
    }
}
