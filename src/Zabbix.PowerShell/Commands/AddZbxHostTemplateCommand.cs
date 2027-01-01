// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Links templates to hosts (<c>host.massadd</c>).</para>
/// </summary>
[Cmdlet(VerbsCommon.Add, "ZbxHostTemplate", SupportsShouldProcess = true)]
[OutputType(typeof(ZabbixHost))]
public sealed class AddZbxHostTemplateCommand : ZabbixBatchedCmdlet
{
    /// <summary>The hosts to link the template to: ids, technical names, or objects (e.g. from <c>Get-ZbxHost</c>), given here or piped.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Host")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>[]? HostReference { get; set; }

    /// <summary>The template to link to the hosts: its name, its id, or the object <c>Get-ZbxTemplate</c> writes.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [Alias("TemplateId")]
    [ZabbixReference<ZabbixTemplate>]
    [ZabbixCompleter<ZabbixTemplate>]
    public ZabbixReference<ZabbixTemplate>? Template { get; set; }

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
        _hosts.AddRange(HostReference!);
        // With -BatchSize, a full round of hosts goes as soon as it has arrived, so a long pipeline streams.
        if (FullRound(_hosts.Count)) Flush();
    }

    /// <inheritdoc/>
    private protected override void FinishInput() => Flush();

    // Resolves the hosts that arrived since the last flush and the template, confirms each host by name, and sends
    // host.massadd through the SDK's batch runner: the hosts split into batches, each one call.
    private void Flush()
    {
        if (_hosts.Count == 0) return;
        Progress.Select(_hosts.Count);
        ZabbixReference<ZabbixHost>[] arrived = [.. _hosts];
        _hosts.Clear();
        if (!TryRun(async cancellationToken => (Hosts: await ResolveTargetsAsync(arrived, cancellationToken).ConfigureAwait(false), Others: await ResolveAsync([Template!], cancellationToken).ConfigureAwait(false)),
            out (IReadOnlyList<(ulong Id, string Target)> Hosts, IReadOnlyList<ulong> Others) resolved, arrived) || resolved.Others.Count == 0) return;
        IReadOnlyList<ulong> others = resolved.Others;
        IReadOnlyList<ulong> changed = ChangeInBatches(Confirmed(resolved.Hosts, $"Link template {Template}", Force), (ids, options, cancellationToken)
            => ZabbixBatchIds.OfAsync<ZabbixHostId>(ZabbixClient.Hosts.MassAddAsync(new ZabbixHostMassAddRequest { Hosts = [.. ids.Select(id => new ZabbixHostMassAddHostRequest { HostId = id })], Templates = [.. others.Select(id => new ZabbixHostMassAddTemplateRequest { TemplateId = id })] }, options, cancellationToken), id => id.Value));
        if (!PassThru || changed.Count == 0) return;
        if (TryRun(cancellationToken => ZabbixEntities.Of<ZabbixHost>().SelectByIdAsync(ZabbixClient, changed, cancellationToken), out IReadOnlyList<ZabbixHost>? hosts, changed.ToArray()))
        {
            foreach (ZabbixHost host in hosts) WriteResult(host);
        }
    }
}
