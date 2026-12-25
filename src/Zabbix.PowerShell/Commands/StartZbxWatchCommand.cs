// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts a watch of items on a cadence, as a job: every value they collect from the moment it starts.</para>
/// <para type="description">
/// The scope is <c>-Host</c> and <c>-Key</c> (one item), <c>-Host</c> alone (a host's items), <c>-HostGroup</c> (a
/// host group's items), or every host when none are given. It writes the job, as <c>Start-Job</c> does: <c>Get-Job</c>
/// lists it, <c>Receive-Job</c> reads the values, <c>Stop-Job</c> stops it and <c>Show-ZbxWatch</c> draws its current
/// values. The job's values start with the watch's first read, the latest value of each item (and every value an item
/// collected since the command ran), and go on with each value read after, each once. It starts something that keeps
/// running, so it honours <c>-WhatIf</c> and <c>-Confirm</c> (ConfirmImpact Medium), as the other <c>Start-Zbx</c>
/// commands do. A host or host group name that matches nothing, and a <c>-Key</c> the host has no item for, is an
/// error and starts no job.
/// </para>
/// </summary>
/// <remarks>
/// <c>Start</c>, not <c>Watch</c>: the command begins an operation that runs on after it returns, as <c>Start-Job</c>
/// begins what <c>Receive-Job</c> and <c>Stop-Job</c> act on (Learn, "Approved Verbs for PowerShell Commands", Invoke vs.
/// Start). A watch is the job itself, so the command has no <c>-AsJob</c>.
/// </remarks>
[Cmdlet(VerbsLifecycle.Start, "ZbxWatch", SupportsShouldProcess = true, DefaultParameterSetName = ParameterSets.Every)]
[OutputType(typeof(ZabbixWatchJob))]
public sealed class StartZbxWatchCommand : ZabbixServerCmdlet
{
    /// <summary>The job's name; unique among the runspace's running watches.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string? Name { get; set; }

    /// <summary>
    /// The host: its items, or with <c>-Key</c> its one item. An id, a technical name, or the object (e.g. from
    /// <c>Get-ZbxHost</c>). Every host when neither it nor <c>-HostGroup</c> is given.
    /// </summary>
    [Parameter(Mandatory = true, Position = 1, ParameterSetName = ParameterSets.Host)]
    [Alias("Host")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>? HostReference { get; set; }

    /// <summary>The item key on <c>-Host</c>: that host's one item. A key Zabbix can't read is refused at binding.</summary>
    [Parameter(Position = 2, ParameterSetName = ParameterSets.Host)]
    [ZabbixValue<ZabbixItemKey>(Required = true)]
    [ZabbixItemKeyCompleter(HostParameter = nameof(HostReference))]
    public ZabbixItemKey? Key { get; set; }

    /// <summary>A host group's items: an id, a name, or the object (e.g. from <c>Get-ZbxHostGroup</c>).</summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSets.Group)]
    [ZabbixReference<ZabbixHostGroup>]
    [ZabbixCompleter<ZabbixHostGroup>]
    public ZabbixReference<ZabbixHostGroup>? HostGroup { get; set; }

    /// <summary>How often to read what the items collected; 30 seconds by default. Takes Zabbix's time suffix (<c>'30s'</c>, <c>'5m'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How many values the job holds that nobody has received, before it drops the oldest (counted in
    /// <c>DroppedCount</c>); 4096 by default. It is also the bound of the watch's own reader.
    /// </summary>
    [Parameter]
    [ValidateRange(1, int.MaxValue)]
    public int? MaxItems { get; set; }

    /// <summary>How often to read the set of items again, to pick up items created since; one minute by default. Takes Zabbix's time suffix (<c>'5m'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan? RefreshInterval { get; set; }

    /// <summary>
    /// How late a value may reach the server's history and still be read: each read starts this far before the newest
    /// clock read so far. One <c>-Interval</c> by default. Takes Zabbix's time suffix (<c>'2m'</c>), seconds or a time span.
    /// </summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan? AllowedLateness { get; set; }

    /// <summary>Starts the watch without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The job is stopped and disposed here when TryAdd loses the name race; once added, the job repository owns it (Remove-Job, Remove-Module) and ZabbixContext.Sessions stops it when its connection or the runspace closes.")]
    protected override void ProcessRecord()
    {
        // An id selects by id, a name by name: the watcher resolves the selection itself, as it does every cadence.
        ZabbixHostNode? host = HostReference is { } hostReference
            ? hostReference.Id is { } hostId ? ZabbixClient.Hosts[hostId] : ZabbixClient.Hosts[hostReference.Name!]
            : null;
        ZabbixNode node = host is not null
            ? Key is { } key ? host.Items[key] : host
            : HostGroup is { } group ? group.Id is { } groupId ? ZabbixClient.HostGroups[groupId] : ZabbixClient.HostGroups[group.Name!]
            : ZabbixClient.AllHosts;

        if (ZabbixContext.Sessions.TryGet(Name!, out ZabbixWatchJob? _))
        {
            WriteError(NameInUse());
            return;
        }

        string scope = HostReference is not null ? Key is not null ? $"item '{Key}' on host {Said(HostReference)}" : $"items of host {Said(HostReference)}"
            : HostGroup is not null ? $"items of host group {Said(HostGroup)}" : "items of every host";
        if (!ShouldProcessUnlessForced($"{scope} as watch '{Name}'", "Start item watch", Force)) return;
        // A scope that names nothing is an error now, before a job exists: a watch of it would run and never write a value.
        if (!TryRun(RefuseUnknownScopeAsync, scope)) return;

        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        // The watch's first read waits for the job's reader, which the job attaches in its constructor: the job's output
        // starts with the first read's values, whenever the server answers it.
        var plan = new ZabbixWatchPlan(Interval) { AllowedLateness = AllowedLateness, StartsOnFirstReader = true };
        if (MaxItems is { } maxItems) plan = plan with { MaxItems = maxItems };
        if (RefreshInterval is { } refresh) plan = plan with { RefreshInterval = refresh };
        ZabbixWatcher watcher = node.Watch(plan);
        var job = new ZabbixWatchJob(Name!, $"Start-ZbxWatch {scope}", watcher, Connected, ZabbixContext.Sessions);
        // TryAdd is the authoritative gate (the TryGet above only avoids starting and then immediately stopping a
        // watcher this call would not keep); a race lost here, two commands naming the same watch in the same
        // instant, stops the job this call started.
        if (!ZabbixContext.Sessions.TryAdd(job))
        {
            job.Dispose();
            WriteError(NameInUse());
            return;
        }
        job.AddTo(Runspace.DefaultRunspace, JobRepository);
        WriteObject(job);
    }

    // The host or host group a name gives exists and is one object, and with -Key the host has the item. An id is taken
    // as given, as on every command, except with -Key, where the item's read answers for the host too.
    private async Task RefuseUnknownScopeAsync(CancellationToken cancellationToken)
    {
        if (HostGroup is not null) await ResolveFieldAsync([HostGroup], nameof(HostGroup), cancellationToken).ConfigureAwait(false);
        if (HostReference is null) return;
        ulong hostId = (await ResolveFieldAsync([HostReference], nameof(HostReference), cancellationToken).ConfigureAwait(false))[0];
        if (Key is not { } key) return;
        IReadOnlyList<ZabbixItem> items = await ZabbixClient.Items.GetAsync(new ZabbixItemGetParameters
        {
            HostIds = [ZabbixHostId.FromUInt64(hostId)],
            Filter = new() { Key = [key] },
            Limit = 1,
        }, cancellationToken).ConfigureAwait(false);
        if (items.Count == 0)
            throw new ZabbixParameterException("ZabbixWatchItemNotFound", nameof(Key), $"host {Said(HostReference)} has no item with the key '{key}' on {Connected.Name}; no watch was started");
    }

    private ErrorRecord NameInUse()
        => new(new InvalidOperationException($"a watch named '{Name}' is already running"), "ZabbixWatchNameInUse", ErrorCategory.ResourceExists, Name);

    // A reference as a prompt names it: by its name when it has one, else by its id.
    private static string Said<TEntity>(ZabbixReference<TEntity> reference)
        => reference.Name is { } name ? $"'{name}'" : reference.Id!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static class ParameterSets
    {
        public const string Every = "Every";
        public const string Host = "Host";
        public const string Group = "Group";
    }
}
