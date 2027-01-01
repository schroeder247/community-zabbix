// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Management.Automation;
using System.Runtime.CompilerServices;
using Community.Zabbix.PowerShell.Sessions;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Renders a running <c>Start-ZbxWatch</c> watch's current values as a console table, once, or with <c>-Live</c> redrawn until stopped.</para>
/// <para type="description">The job commands read, wait for and stop a watch; a live view has no job command, so this one stays. It finds the watch by its job's name, or by the job piped to it.</para>
/// </summary>
[Cmdlet(VerbsCommon.Show, "ZbxWatch")]
[OutputType(typeof(string))]
public sealed class ShowZbxWatchCommand : ZabbixCmdlet
{
    /// <summary>The watch's name: the name of the job <c>Start-ZbxWatch</c> wrote, which binds from the pipeline. Tab offers the running watches' names.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipelineByPropertyName = true)]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixSessionCompleter<ZabbixWatchJob>]
    public string? Name { get; set; }

    /// <summary>Keeps refreshing until stopped (Ctrl+C), instead of rendering the current snapshot once.</summary>
    [Parameter]
    public SwitchParameter Live { get; set; }

    /// <summary>How often to redraw the table under <c>-Live</c>: Zabbix's time suffix (<c>'2s'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(2);

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (!ZabbixContext.Sessions.TryGet(Name!, out ZabbixWatchJob? watch))
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no watch is named '{Name}'"), "ZabbixWatchNotFound", ErrorCategory.ObjectNotFound, Name));
            return;
        }
        WriteAll(RenderAsync(watch, ZabbixContext.Time), watch);
    }

    private async IAsyncEnumerable<string> RenderAsync(ZabbixWatchJob watch, TimeProvider time, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using PeriodicTimer? timer = Live ? new PeriodicTimer(Interval, time) : null;
        do
        {
            yield return Render(watch);
        }
        while (Live && timer is not null && await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
    }

    private static string Render(ZabbixWatchJob watch)
    {
        var rows = watch.Current
            .OrderBy(value => value.HostName, StringComparer.Ordinal)
            .ThenBy(value => value.Key.ToString(), StringComparer.Ordinal)
            .Select(value => new string?[] { value.HostName, value.Key.ToString(), value.Value, value.Clock.ToString("O", CultureInfo.InvariantCulture) })
            .ToList();
        string table = ZabbixAnsiRendering.Table(["Host", "Key", "Value", "Clock"], rows);
        return $"{watch.Name}  (succeeded={watch.SucceededPollCount} failed={watch.FailedPollCount} dropped={watch.DroppedCount})\n{table}";
    }
}
