// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Asks the server to push its configuration to proxies now, rather than at their next sync (<c>task.create</c>, <c>ZBX_TM_DATA_TYPE_PROXYIDS</c>).</para>
/// </summary>
[Cmdlet(VerbsData.Sync, "ZbxProxyConfig", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true)]
[OutputType(typeof(ulong))]
public sealed class SyncZbxProxyConfigCommand : ZabbixTargetCmdlet<ZabbixProxy>
{
    /// <summary>The proxies to push the configuration to, by name: case-insensitive and exact, with no wildcards; a name two proxies share is an error, and neither is synced. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixProxy>]
    public override string[]? Name { get; set; }

    /// <summary>The proxies to push the configuration to, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ValidateRange(ValidateRangeKind.Positive)]
    public override ulong[]? Id { get; set; }

    /// <summary>Syncs without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    private readonly List<ZabbixReference<ZabbixProxy>> _proxies = [];

    /// <inheritdoc/>
    private protected override string Doing => "sync the configuration of";

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        if (TryTargets(out List<ZabbixReference<ZabbixProxy>> references)) _proxies.AddRange(references);
    }

    /// <inheritdoc/>
    protected override void EndProcessing()
    {
        if (!TryConfirm(_proxies, "Sync configuration of proxy", Force, out IReadOnlyList<ulong> ids)) return;
        var request = new ZabbixTaskCreateRequest
        {
            Type = ZabbixTaskType.ProxyConfigurationReload,
            Request = new ZabbixTaskRequest { ProxyIds = [.. ids] },
        };
        // The created task ids (task.create's taskids).
        if (TryRun(cancellationToken => ZabbixClient.Tasks.CreateAsync(request, cancellationToken), out ulong taskId, ids))
            WriteObject(taskId);
    }
}
