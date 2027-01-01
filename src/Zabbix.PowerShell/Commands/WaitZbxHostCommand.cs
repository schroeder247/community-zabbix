// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Waits for a host to exist — the autoregistration companion.</para>
/// <para type="description">An agent's first autoregistration attempt always fails by design; the host appears on its next refresh. Polls <c>host.get</c> every <c>-Interval</c> until the host appears or <c>-Timeout</c> passes (each a Zabbix time suffix such as <c>'5s'</c>, seconds or a time span).</para>
/// </summary>
[Cmdlet(VerbsLifecycle.Wait, "ZbxHost", DefaultParameterSetName = ZabbixParameterSets.Pipeline)]
[OutputType(typeof(ZabbixHost))]
public sealed class WaitZbxHostCommand : ZabbixServerCmdlet
{
    /// <summary>
    /// The host's technical name, matched exactly, as Zabbix stores it (as <c>Get-ZbxHost -Name</c> matches a name with
    /// no wildcard). A number or an object is no name.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixHost>]
    public string? Name { get; set; }

    /// <summary>
    /// The host to wait for, from the pipeline: its name as text, a host (its technical name), or a row that is not a
    /// Zabbix record by its <c>Name</c> (an <c>Import-Csv</c> row); anything else is refused, as the binder refuses an
    /// object it cannot bind.
    /// </summary>
    /// <remarks>
    /// Hidden, as a <c>Get-</c>'s and a <c>Remove-</c>'s is: by value with conversion, <c>-Name</c> would take a row as
    /// its text (<c>@{Name=web-01; InterfaceIP=…}</c>) and poll for a host of that name.
    /// </remarks>
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = ZabbixParameterSets.Pipeline, DontShow = true)]
    public PSObject? InputObject { get; set; }

    /// <summary>How long to wait: Zabbix's time suffix (<c>'2m'</c>), seconds or a time span; two minutes by default (two active-agent refresh cycles at the common 60s interval).</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>How often to poll: Zabbix's time suffix (<c>'5s'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(2);

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        string? name = ParameterSetName == ZabbixParameterSets.ByName ? Name : InputObject?.BaseObject switch
        {
            string text when !string.IsNullOrWhiteSpace(text) => text,
            ZabbixHost piped => piped.HostName,
            PSCustomObject => InputObject.Properties["Name"]?.Value?.ToString() is { Length: > 0 } column ? column : null,
            _ => null,
        };
        if (name is null)
        {
            WriteError(new ErrorRecord(new ParameterBindingException("The input object cannot be bound to any parameter of the command: it is not a host's name, a host, or a row with a Name."),
                ZabbixPipedRecord.EngineInputNotBound, ErrorCategory.InvalidArgument, InputObject));
            return;
        }
        if (TryRun(async cancellationToken =>
            {
                // The name exactly, as Zabbix stores it: the filter every name resolution sends.
                var parameters = new ZabbixHostGetParameters { Filter = new() { HostName = [name] } };
                TimeProvider time = Connected.Time;
                // A deadline on the monotonic clock: setting the machine's clock neither ends nor extends the wait.
                long waitStarted = time.GetTimestamp();
                TimeSpan timeout = Timeout;
                using var timer = new PeriodicTimer(Interval, time);
                while (true)
                {
                    IReadOnlyList<ZabbixHost> hosts = await ZabbixClient.Hosts.ListAsync(parameters, cancellationToken).ConfigureAwait(false);
                    if (hosts.Count > 0) return hosts[0];
                    if (time.GetElapsedTime(waitStarted) >= timeout || !await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                        throw new TimeoutException($"host '{name}' did not appear within {Timeout}");
                }
            }, out ZabbixHost? host, name))
        {
            WriteResult(host);
        }
    }
}
