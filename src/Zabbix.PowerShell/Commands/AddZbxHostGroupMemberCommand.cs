// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Adds hosts to a host group (<c>host.massadd</c>).</para>
/// </summary>
[Cmdlet(VerbsCommon.Add, "ZbxHostGroupMember", SupportsShouldProcess = true)]
[OutputType(typeof(ZabbixHost))]
public sealed class AddZbxHostGroupMemberCommand : ZabbixBatchedCmdlet
{
    /// <summary>The hosts to add to the group: ids, technical names, or objects (e.g. from <c>Get-ZbxHost</c>), given here or piped.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>[]? Member { get; set; }

    /// <summary>The host group the hosts join: its name, its id, or the object <c>Get-ZbxHostGroup</c> writes.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [Alias("GroupId")]
    [ZabbixReference<ZabbixHostGroup>]
    [ZabbixCompleter<ZabbixHostGroup>]
    public ZabbixReference<ZabbixHostGroup>? Group { get; set; }

    /// <summary>Changes the hosts without asking, even when <c>$ConfirmPreference</c> would; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>Writes the hosts, read back after the change; without it the command writes nothing.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    private readonly List<ZabbixReference<ZabbixHost>> _hosts = [];

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        _hosts.AddRange(Member!);
        // With -BatchSize, a full round of hosts goes as soon as it has arrived, so a long pipeline streams.
        if (FullRound(_hosts.Count)) Flush();
    }

    /// <inheritdoc/>
    private protected override void FinishInput() => Flush();

    // Resolves the hosts that arrived since the last flush and the group, confirms each host by name, and sends
    // host.massadd through the SDK's batch runner: the hosts split into batches, each one call.
    private void Flush()
    {
        if (_hosts.Count == 0) return;
        Progress.Select(_hosts.Count);
        ZabbixReference<ZabbixHost>[] arrived = [.. _hosts];
        _hosts.Clear();
        if (!TryRun(async cancellationToken => (Hosts: await ResolveTargetsAsync(arrived, cancellationToken).ConfigureAwait(false), Others: await ResolveAsync([Group!], cancellationToken).ConfigureAwait(false)),
            out (IReadOnlyList<(ulong Id, string Target)> Hosts, IReadOnlyList<ulong> Others) resolved, arrived) || resolved.Others.Count == 0) return;
        IReadOnlyList<ulong> others = resolved.Others;
        IReadOnlyList<ulong> changed = ChangeInBatches(Confirmed(resolved.Hosts, $"Add to host group {Group}", Force), (ids, options, cancellationToken)
            => ZabbixBatchIds.OfAsync<ZabbixHostId>(ZabbixClient.Hosts.MassAddAsync(new ZabbixHostMassAddRequest { Hosts = [.. ids.Select(id => new ZabbixHostMassAddHostRequest { HostId = id })], Groups = [.. others.Select(id => new ZabbixHostMassAddGroupRequest { GroupId = id })] }, options, cancellationToken), id => id.Value));
        if (!PassThru || changed.Count == 0) return;
        if (TryRun(cancellationToken => ZabbixEntities.Of<ZabbixHost>().SelectByIdAsync(ZabbixClient, changed, cancellationToken), out IReadOnlyList<ZabbixHost>? hosts, changed.ToArray()))
        {
            foreach (ZabbixHost host in hosts) WriteResult(host);
        }
    }
}
