// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Removes a tag from hosts (<c>host.update</c>).</para>
/// <para type="description">Removes every tag named <c>-Name</c> (or, with <c>-Value</c>, only the one with that value), from the host's current tags — never blind.</para>
/// </summary>
[Cmdlet(VerbsCommon.Remove, "ZbxTag", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium, DefaultParameterSetName = ZabbixTagCommand.ByName)]
[OutputType(typeof(ZabbixHost))]
public sealed class RemoveZbxTagCommand : ZabbixTagCommand
{
    /// <summary>Removes without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    /// <remarks>One confirmation, as Add-ZbxTag: a tag is removed, not the host; the second question ShouldContinue adds is for what cannot be undone.</remarks>
    private protected override string Action => $"Remove tag {ZabbixTagCommandText.TagList(TagPairs)} from host";

    /// <inheritdoc/>
    private protected override bool Forced => Force;

    /// <inheritdoc/>
    private protected override List<ZabbixTagRequest> Retag(IReadOnlyList<ZabbixTag> tags)
        => [.. tags
            .Where(tag => !TagPairs.Any(removed => string.Equals(tag.Tag, removed.Name, StringComparison.Ordinal) && (removed.Value is null || string.Equals(tag.Value, removed.Value, StringComparison.Ordinal))))
            .Select(tag => tag.ToRequest())];
}
