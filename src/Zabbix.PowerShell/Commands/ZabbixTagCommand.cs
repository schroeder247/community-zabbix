// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Provides what <c>Add-ZbxTag</c> and <c>Remove-ZbxTag</c> share: which objects, and which tags. The objects come from
/// the pipeline, of any kind that carries tags (<c>Get-ZbxItem -Host web01 | Add-ZbxTag env prod</c>), or are hosts named by
/// <c>-Host</c>. The tags are one <c>-Name</c> and <c>-Value</c>, or several as <c>-Tag</c>, which takes them from the
/// pipeline beside <c>-Host</c> (<c>New-ZbxTag env prod | Add-ZbxTag -Host web01</c>). Every tag applies to every object,
/// in one update an object.
/// </summary>
/// <remarks>
/// <c>-Name</c> and <c>-Value</c> take nothing by property name: a piped host or event has a <c>Name</c> of its own, which
/// is no tag.
/// </remarks>
public abstract class ZabbixTagCommand : ZabbixBatchedCmdlet
{
    private readonly List<IZabbixTagRound> _rounds = [];

    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixTagCommand()
    {
    }

    /// <summary>The parameter set of one tag by name on the objects piped.</summary>
    public const string NameOnObject = "NameOnObject";

    /// <summary>The parameter set of one tag by name on the hosts named.</summary>
    public const string NameOnHost = "NameOnHost";

    /// <summary>The parameter set of several tags on the objects piped.</summary>
    public const string TagOnObject = "TagOnObject";

    /// <summary>The parameter set of several tags, piped or given, on the hosts named.</summary>
    public const string TagOnHost = "TagOnHost";

    /// <summary>
    /// The objects, from the pipeline: hosts, templates, items, triggers, web scenarios, services, and item, trigger and
    /// host prototypes, as their <c>Get-</c> commands write them, of several kinds together if need be. A piped name or id is a host's.
    /// </summary>
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = NameOnObject)]
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = TagOnObject)]
    [ValidateNotNull]
    public PSObject[]? InputObject { get; set; }

    /// <summary>The hosts: ids, technical names, or objects from <c>Get-ZbxHost</c>. Pipe any other kind of object.</summary>
    [Parameter(Mandatory = true, ParameterSetName = NameOnHost)]
    [Parameter(Mandatory = true, ParameterSetName = TagOnHost)]
    [Alias("Host")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>[]? HostReference { get; set; }

    /// <summary>The tag's name, such as <c>env</c>; with <c>-Value</c> it is one tag of the object.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = NameOnObject)]
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = NameOnHost)]
    [ValidateNotNullOrWhiteSpace]
    public string? Name { get; set; }

    /// <summary>The tag's value (on <c>Remove-ZbxTag</c>, every value when omitted).</summary>
    [Parameter(Position = 1, ParameterSetName = NameOnObject)]
    [Parameter(Position = 1, ParameterSetName = NameOnHost)]
    public string? Value { get; set; }

    /// <summary>The tags: a hashtable of names to values (<c>@{ env = 'prod'; role = 'web' }</c>), <c>New-ZbxTag</c>'s output, a read object's <c>.Tags</c>, or any object with a tag (or name) and a value. From the pipeline too when <c>-Host</c> names the hosts.</summary>
    [Parameter(Mandatory = true, ParameterSetName = TagOnObject)]
    [Parameter(Mandatory = true, ValueFromPipeline = true, ParameterSetName = TagOnHost)]
    [ZabbixTagPair]
    public ZabbixTagRequest[]? Tag { get; set; }

    /// <summary>Writes the changed objects back, read again with their tags, instead of nothing.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <summary>Every tag of the call, in order, once.</summary>
    private protected List<(string Name, string? Value)> TagPairs { get; } = [];

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        // Each kind has its own final round. Only the last one knows the command's total (FinishInput).
        Progress.MultipleSelections = true;
        Progress.Select(HostReference?.Length ?? InputObject?.Length ?? 0);
        foreach (ZabbixReference<ZabbixHost> host in HostReference ?? []) Take(host);
        foreach (PSObject given in InputObject ?? []) TakeInput(given);
        IEnumerable<(string Name, string? Value)> tags = Tag is not null
            ? Tag.Select(tag => (tag.Tag ?? string.Empty, (string?)tag.Value))
            : [(Name!, Value)];
        foreach ((string name, string? value) in tags)
            if (name.Length > 0 && !TagPairs.Contains((name, value))) TagPairs.Add((name, value));
        // With -BatchSize, a full round of piped objects goes as soon as it has arrived; piped tags all apply to every
        // host, so they wait for the end of the input.
        if (ParameterSetName is NameOnObject or TagOnObject)
            foreach (IZabbixTagRound round in _rounds)
                if (FullRound(round.Count)) round.Flush(this);
    }

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        for (int i = 0; i < _rounds.Count; i++)
        {
            // Every kind's targets are counted once the last round starts, so the totals are the command's.
            Progress.MultipleSelections = i < _rounds.Count - 1;
            _rounds[i].Flush(this);
        }
    }

    /// <summary>The change to an object of <paramref name="kind"/>, as the prompt says it (<c>Add tag env=prod to host</c>).</summary>
    /// <param name="kind">The kind of object, as a message names it.</param>
    private protected abstract string Action(string kind);

    /// <summary>Whether <c>-Force</c> was given.</summary>
    private protected abstract bool Forced { get; }

    /// <summary>An object's tags after the change, from the tags it carries.</summary>
    /// <param name="tags">The object's tags.</param>
    private protected abstract List<ZabbixTagRequest> Retag(IReadOnlyList<ZabbixTag> tags);

    // A piped object goes to the round of its kind; a name, an id or a row that names a host is a host.
    private void TakeInput(PSObject given)
    {
        object value = given.BaseObject is PSCustomObject ? given : given.BaseObject;
        if (Take(value)) return;
        if (!ZabbixPipedRecord.IsZabbixRecord(value) && ZabbixReference<ZabbixHost>.TryFrom(given, out ZabbixReference<ZabbixHost>? host))
        {
            Take(host);
            return;
        }
        WriteError(new ErrorRecord(new ArgumentException($"a {value.GetType().Name} carries no tags of its own: pipe one of {ZabbixTagTarget.Kinds}"), "ZabbixNotTaggable", ErrorCategory.InvalidType, given));
    }

    private bool Take(object value)
    {
        foreach (IZabbixTagRound round in _rounds)
            if (round.TryAdd(value)) return true;
        foreach (ZabbixTagTarget target in ZabbixTagTarget.All)
        {
            IZabbixTagRound round = target.NewRound();
            if (!round.TryAdd(value)) continue;
            _rounds.Add(round);
            return true;
        }
        return false;
    }

    // Resolves the objects that arrived since the last flush, confirms each by name, reads their tags in one get, and
    // sends the update with each object's new tags through the SDK's batch runner. An update REPLACES the tags, so each
    // request carries the object's whole list as read.
    internal void Change<TEntity, TRequest>(ZabbixTagTarget<TEntity, TRequest> target, IReadOnlyList<ZabbixReference<TEntity>> arrived)
        where TEntity : class
    {
        if (!TryConfirm(arrived, Action(target.Noun), Forced, out IReadOnlyList<ulong> ids)) return;
        if (!TryRun(cancellationToken => target.ReadAsync(ZabbixClient, ids, cancellationToken), out IReadOnlyList<TEntity>? current, ids.ToArray())) return;
        Func<TEntity, ulong?> idOf = ZabbixEntities.Of<TEntity>().IdOf;
        Dictionary<ulong, TRequest> requests = current.ToDictionary(entity => idOf(entity)!.Value, entity => target.Update(idOf(entity)!.Value, Retag(target.TagsOf(entity))));
        IReadOnlyList<ulong> changed = ChangeInBatches([.. requests.Keys], (batch, options, cancellationToken)
            => ZabbixBatchIds.OfAsync<TRequest>(target.WriteAsync(ZabbixClient, [.. batch.Select(id => requests[id])], options, cancellationToken), target.IdOf));
        if (!PassThru.IsPresent || changed.Count == 0) return;
        // The -PassThru re-read selects the tags it just changed.
        if (TryRun(cancellationToken => target.ReadAsync(ZabbixClient, changed, cancellationToken), out IReadOnlyList<TEntity>? written, changed.ToArray()))
        {
            foreach (TEntity entity in written) WriteResult(entity);
        }
    }
}

internal static class ZabbixTagCommandText
{
    internal static string TagList(IEnumerable<(string Name, string? Value)> tags)
        => string.Join(", ", tags.Select(tag => tag.Value is null ? tag.Name : tag.Name + "=" + tag.Value));
}
