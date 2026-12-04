// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts a watch of items on a cadence: every value they collect from the moment it starts, kept running as a session.</para>
/// <para type="description">
/// The scope is <c>-Host</c> and <c>-Key</c> (one item), <c>-Host</c> alone (a host's items), <c>-HostGroup</c> (a
/// host group's items), or every host when none are given. Read the values with <c>Receive-ZbxWatch -Name</c>; stop it
/// with <c>Stop-ZbxWatch -Name</c>. It starts a session, so it honours <c>-WhatIf</c> and <c>-Confirm</c>
/// (ConfirmImpact Medium), as the other <c>Start-Zbx</c> session commands do.
/// </para>
/// </summary>
/// <remarks>
/// <c>Start</c>, not <c>Watch</c>: the command begins an operation that runs on after it returns, and the watch is the
/// resource its family (<c>Get-</c>, <c>Receive-</c>, <c>Show-</c>, <c>Stop-ZbxWatch</c>) acts on, as <c>Start-Job</c>
/// begins what <c>Receive-Job</c> and <c>Stop-Job</c> act on (Learn, "Approved Verbs for PowerShell Commands", Invoke vs.
/// Start).
/// </remarks>
[Cmdlet(VerbsLifecycle.Start, "ZbxWatch", SupportsShouldProcess = true, DefaultParameterSetName = ParameterSets.Every)]
[OutputType(typeof(ZabbixWatch))]
public sealed class StartZbxWatchCommand : ZabbixServerCmdlet
{
    /// <summary>The name this watch is kept under; unique among the runspace's watches.</summary>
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
    [ZabbixText<ZabbixItemKey>]
    [ValidateZabbixText<ZabbixItemKey>]
    public string? Key { get; set; }

    /// <summary>A host group's items: an id, a name, or the object (e.g. from <c>Get-ZbxHostGroup</c>).</summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSets.Group)]
    [ZabbixReference<ZabbixHostGroup>]
    [ZabbixCompleter<ZabbixHostGroup>]
    public ZabbixReference<ZabbixHostGroup>? HostGroup { get; set; }

    /// <summary>How often to read what the items collected; 30 seconds by default. Takes Zabbix's time suffix (<c>'30s'</c>, <c>'5m'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Writes the watch to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Starts the watch without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The watch is disposed through the async bridge (TryRun) when TryAdd loses the name race, and owned by ZabbixContext.Sessions (disposed on Stop-ZbxWatch, Remove-Module or the runspace closing) once TryAdd succeeds; the analyzer cannot see either transfer.")]
    protected override void ProcessRecord()
    {
        // An id selects by id, a name by name: the watcher resolves the selection itself, as it does every cadence.
        ZabbixHostNode? host = HostReference is { } hostReference
            ? hostReference.Id is { } hostId ? ZabbixClient.Hosts[hostId] : ZabbixClient.Hosts[hostReference.Name!]
            : null;
        IZabbixNode node = host is not null
            ? Key is not null ? host.Items[Key] : host
            : HostGroup is { } group ? group.Id is { } groupId ? ZabbixClient.HostGroups[groupId] : ZabbixClient.HostGroups[group.Name!]
            : ZabbixClient.AllHosts;

        if (ZabbixContext.Sessions.TryGet(Name!, out ZabbixWatch? _))
        {
            WriteError(new ErrorRecord(new InvalidOperationException($"a watch named '{Name}' is already running"), "ZabbixWatchNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }

        string scope = HostReference is not null ? Key is not null ? $"item '{Key}' on host {Said(HostReference)}" : $"items of host {Said(HostReference)}"
            : HostGroup is not null ? $"items of host group {Said(HostGroup)}" : "items of every host";
        if (!ShouldProcessUnlessForced($"{scope} as watch '{Name}'", "Start item watch", Force)) return;

        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        IZabbixWatcher watcher = node.Watch(new ZabbixWatchPlan(Interval));
        var watch = new ZabbixWatch(Name!, watcher, Connected, Connected.Time);
        // TryAdd is the authoritative gate (the TryGet above only avoids starting and then immediately stopping a
        // watcher this call would not keep); a race lost here — two commands naming the same watch in the same
        // instant — stops the watcher this call started, through the same async bridge every command uses.
        if (!ZabbixContext.Sessions.TryAdd(watch))
        {
            TryRun(async cancellationToken =>
            {
                await ((IAsyncDisposable)watch).DisposeAsync().ConfigureAwait(false);
                return true;
            }, out _, Name);
            WriteError(new ErrorRecord(new InvalidOperationException($"a watch named '{Name}' is already running"), "ZabbixWatchNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        if (PassThru) WriteObject(watch);
    }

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
