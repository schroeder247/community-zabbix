// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Provides what <c>Add-ZbxTag</c> and <c>Remove-ZbxTag</c> share: the hosts, always <c>-Host</c>, and the tags, in two
/// parameter sets. <b>ByName</b>: the tag as <c>-Name</c>/<c>-Value</c>, by position, the hosts from the pipeline or
/// named (<c>Get-ZbxHost web01 | Add-ZbxTag env prod</c>, <c>Add-ZbxTag env prod -Host web01</c>). <b>ByTag</b>: the tags
/// from the pipeline (<c>New-ZbxTag env prod | Add-ZbxTag -Host web01</c>, a read host's <c>.Tags</c>, a
/// <c>[pscustomobject]</c> with <c>Name</c>/<c>Value</c>), the hosts named. Every tag applies to every host, in one
/// <c>host.update</c> per host.
/// </summary>
/// <remarks>
/// <c>-Name</c> and <c>-Value</c> take nothing by property name: a piped host or event has a <c>Name</c> of its own, which
/// is no tag. Without them on the command line, the <b>ByName</b> set cannot be completed, so the binder takes the piped
/// objects as tags.
/// </remarks>
public abstract class ZabbixTagCommand : ZabbixBatchedCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixTagCommand()
    {
    }

    /// <summary>The parameter set that takes the hosts from the pipeline and the tag by name.</summary>
    public const string ByName = "ByName";

    /// <summary>The parameter set that takes the tags from the pipeline and the hosts as <c>-Host</c>.</summary>
    public const string ByTag = "ByTag";

    /// <summary>
    /// The hosts: ids, technical names, or objects (e.g. from <c>Get-ZbxHost</c>). From the pipeline when the tag is given
    /// by name; named when the tags come from the pipeline.
    /// </summary>
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = ByName)]
    [Parameter(Mandatory = true, ParameterSetName = ByTag)]
    [Alias("Host")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>[]? HostReference { get; set; }

    /// <summary>The tag's name, such as <c>env</c>; with <c>-Value</c> it is one tag of the object.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ByName)]
    [ValidateNotNullOrWhiteSpace]
    public string? Name { get; set; }

    /// <summary>The tag's value (on <c>Remove-ZbxTag</c>, every value when omitted).</summary>
    [Parameter(Position = 1, ParameterSetName = ByName)]
    public string? Value { get; set; }

    /// <summary>The tags, from the pipeline: <c>New-ZbxTag</c>'s output, a read host's <c>.Tags</c>, or any object or hashtable with a tag (or name) and a value.</summary>
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = ByTag)]
    [ZabbixTagPair]
    public ZabbixTagRequest[]? Tag { get; set; }

    /// <summary>Writes the changed hosts back (one <c>host.get</c> for the whole batch), instead of nothing.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Every host of the call, in order, once.</summary>
    private protected List<ZabbixReference<ZabbixHost>> Hosts { get; } = [];

    /// <summary>Every tag of the call, in order, once.</summary>
    private protected List<(string Name, string? Value)> TagPairs { get; } = [];

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        foreach (ZabbixReference<ZabbixHost> host in HostReference ?? [])
            if (!Hosts.Contains(host)) Hosts.Add(host);
        IEnumerable<(string Name, string? Value)> given = ParameterSetName == ByTag
            ? (Tag ?? []).Select(tag => (tag.Tag ?? string.Empty, (string?)tag.Value))
            : [(Name!, Value)];
        foreach ((string name, string? value) in given)
            if (name.Length > 0 && !TagPairs.Contains((name, value))) TagPairs.Add((name, value));
        // With -BatchSize, a full round of piped hosts goes as soon as it has arrived; piped tags all apply to every host,
        // so they wait for the end of the input.
        if (ParameterSetName == ByName && FullRound(Hosts.Count)) Flush();
    }

    /// <inheritdoc/>
    protected override void EndProcessing() => Flush();

    /// <summary>The change, as the prompt says it (<c>Add tag env=prod to host</c>).</summary>
    private protected abstract string Action { get; }

    /// <summary>Whether <c>-Force</c> was given.</summary>
    private protected abstract bool Forced { get; }

    /// <summary>A host's tags after the change, from the tags it carries.</summary>
    /// <param name="tags">The host's tags.</param>
    private protected abstract List<ZabbixTagRequest> Retag(IReadOnlyList<ZabbixTag> tags);

    // Resolves the hosts that arrived since the last flush, confirms each by name, reads their tags in one host.get, and
    // sends host.update with each host's new tags through the SDK's batch runner. A host.update REPLACES the tags, so each
    // request carries the host's whole list as read.
    private void Flush()
    {
        if (Hosts.Count == 0) return;
        ZabbixReference<ZabbixHost>[] arrived = [.. Hosts];
        Hosts.Clear();
        if (!TryConfirm(arrived, Action, Forced, out IReadOnlyList<ulong> ids)) return;
        if (!TryRun(cancellationToken => ZabbixClient.Hosts.GetAsync(new ZabbixHostGetParameters { HostIds = [.. ids], SelectTags = ZabbixOutput.Extend }, cancellationToken),
            out IReadOnlyList<ZabbixHost>? current, ids.ToArray())) return;
        Dictionary<ulong, ZabbixHostUpdateRequest> requests = current.ToDictionary(host => host.HostId!.Value.Value, host => new ZabbixHostUpdateRequest { HostId = host.HostId!.Value, Tags = Retag(host.Tags ?? []) });
        IReadOnlyList<ulong> changed = ChangeInBatches([.. requests.Keys], (batch, options, cancellationToken)
            => ZabbixBatchIds.OfAsync<ZabbixHostUpdateRequest>(ZabbixClient.Hosts.UpdateAsync([.. batch.Select(id => requests[id])], options, cancellationToken), request => request.HostId.Value));
        if (!PassThru.IsPresent || changed.Count == 0) return;
        // The -PassThru re-read selects the tags it just changed.
        if (TryRun(cancellationToken => ZabbixClient.Hosts.GetAsync(new ZabbixHostGetParameters { HostIds = [.. changed], SelectTags = ZabbixOutput.Extend }, cancellationToken), out IReadOnlyList<ZabbixHost>? hosts, changed.ToArray()))
        {
            foreach (ZabbixHost host in hosts) WriteObject(host);
        }
    }
}

internal static class ZabbixTagCommandText
{
    internal static string TagList(IEnumerable<(string Name, string? Value)> tags)
        => string.Join(", ", tags.Select(tag => tag.Value is null ? tag.Name : tag.Name + "=" + tag.Value));
}
