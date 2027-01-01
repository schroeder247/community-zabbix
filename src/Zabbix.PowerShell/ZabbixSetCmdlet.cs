// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of every <c>Set-Zbx&lt;Entity&gt;</c> cmdlet (the generator emits the derived classes, and
/// <c>Set-ZbxHttpTest</c> is one by hand): the objects
/// named by <c>-Name</c>, <c>-Id</c> or the pipeline (<see cref="ZabbixTargetCmdlet{TEntity}"/>), resolved in one
/// <c>.get</c>, confirmed per object with <see cref="Cmdlet.ShouldProcess(string, string)"/> alone (the generated
/// <c>[Cmdlet]</c> attribute carries <c>ConfirmImpact.Medium</c>, the same contract <see cref="ZabbixNewCmdlet{TEntity}"/>
/// uses), updated through the SDK's batch runner (which splits a refused batch as a
/// <c>Remove-</c>'s delete does); with <c>-PassThru</c>, the objects changed are read back in one <c>.get</c> and written as the
/// entity (the shape <c>Get-Zbx&lt;Entity&gt;</c> returns), otherwise a sink. The
/// derived class declares <c>-Name</c> and <c>-Id</c>, one <c>[Parameter]</c> per <c>*UpdateRequest</c> field (left
/// <see langword="null"/> when not bound, so the request never sends it — the JSON context ignores
/// <see langword="null"/> members; the object's own name field is <c>-NewName</c>, named only), and
/// <see cref="BuildRequest"/>.
/// </summary>
/// <typeparam name="TEntity">The object changed.</typeparam>
/// <typeparam name="TRequest">The entity's <c>*UpdateRequest</c>.</typeparam>
public abstract class ZabbixSetCmdlet<TEntity, TRequest> : ZabbixBatchedTargetCmdlet<TEntity>
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixSetCmdlet()
    {
    }

    // One entry per run of pipeline records whose by-property-name values, and the parameters they bound, are the same:
    // those values and parameters, and the objects they apply to: a piped template's own Groups bind by property name
    // per record, and a request built once at the end from whatever the parameters held last would give every template
    // the last one's groups, which template.update REPLACES. The parameters are kept because a value alone cannot say
    // whether it was given: a switch's false is also its default (-ManualClose:$false against no -ManualClose).
    private readonly List<(object?[] Values, IReadOnlySet<string> Bound, List<ZabbixReference<TEntity>> References)> _records = [];
    private System.Reflection.PropertyInfo[]? _perRecord;

    // The parameters the run being built bound (EndProcessing), which IsBound answers from.
    private IReadOnlySet<string>? _bound;

    /// <summary>
    /// Changes without a confirmation prompt even where <c>$ConfirmPreference</c> is at or below
    /// <c>ConfirmImpact.Medium</c>; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply
    /// (<see cref="ZabbixCmdlet.ShouldProcessUnlessForced"/>).
    /// </summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>
    /// Writes the changed objects, read back in one <c>.get</c>; without it the command writes nothing and makes no
    /// read-back call.
    /// </summary>
    /// <remarks>
    /// A sink unless asked, like every <c>Set-</c> PowerShell has (Learn, "Strongly Encouraged Development Guidelines",
    /// "Support the PassThru Parameter").
    /// </remarks>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    private protected override string Doing => "change";

    /// <inheritdoc/>
    /// <remarks>
    /// Every field parameter takes a piped record's property of its name: an <c>Import-Csv</c> row with <c>HostId</c> and
    /// <c>Description</c> columns changes each row's host. A piped Zabbix record (<c>Get-ZbxHost | Set-ZbxHost</c>) keeps
    /// only what is its own (<see cref="ZabbixPipedRecord"/>), so the host's own fields are never sent back as changes.
    /// </remarks>
    private protected override void ProcessInput()
    {
        try
        {
            if (!TryTargets(out List<ZabbixReference<TEntity>> references)) return;
            ZabbixPipedRecord.DropEmptyCells(this, InputObject is [{ } piped] ? piped : null, Written);
            // The parameters PowerShell rebinds per record: every one that takes a value by property name.
            _perRecord ??= [.. GetType().GetProperties().Where(property => property.Name != nameof(InputObject)
                && property.GetCustomAttributes(typeof(ParameterAttribute), inherit: true).OfType<ParameterAttribute>().Any(use => use.ValueFromPipelineByPropertyName))];
            object?[] values = [.. _perRecord.Select(property => property.GetValue(this))];
            HashSet<string> bound = [.. MyInvocation.BoundParameters.Keys];
            if (_records.Count > 0 && Same(_records[^1].Values, values) && _records[^1].Bound.SetEquals(bound)) _records[^1].References.AddRange(references);
            else _records.Add((values, bound, references));
        }
        finally
        {
            ZabbixPipedRecord.Forget(this, Written);
        }
        // With -BatchSize, a full round of batches goes as soon as it has arrived, so a long pipeline streams.
        if (FullRound(_records.Sum(record => record.References.Count))) Flush();
    }

    /// <inheritdoc/>
    /// <remarks>The requests are built when the records are flushed (at the end of the input, or a full round of <c>-BatchSize</c>), each from its run of records: the parameters that run bound.</remarks>
    private protected override bool IsBound(string parameter) => _bound?.Contains(parameter) ?? base.IsBound(parameter);

    private static bool Same(object?[] left, object?[] right)
    {
        for (int i = 0; i < left.Length; i++)
        {
            bool same = (left[i], right[i]) switch
            {
                (null, null) => true,
                (IEnumerable a, IEnumerable b) when left[i] is not string => a.Cast<object?>().SequenceEqual(b.Cast<object?>()),
                var (a, b) => Equals(a, b),
            };
            if (!same) return false;
        }
        return true;
    }

    /// <inheritdoc/>
    private protected override void FinishInput() => Flush();

    // Changes what has arrived since the last flush.
    private void Flush()
    {
        if (_records.All(record => record.References.Count == 0)) return;
        (object?[] Values, IReadOnlySet<string> Bound, List<ZabbixReference<TEntity>> References)[] arrived = [.. _records];
        _records.Clear();
        string api = ShapeOf<TEntity>().Api;
        // One request per id; a later record's values for the same id win, as running the records one by one would.
        var requests = new Dictionary<ulong, TRequest>();
        foreach ((object?[] values, IReadOnlySet<string> bound, List<ZabbixReference<TEntity>> references) in arrived)
        {
            if (references.Count == 0) continue;
            for (int i = 0; i < values.Length; i++) _perRecord![i].SetValue(this, values[i]);
            _bound = bound;
            if (!TryRun(cancellationToken => ResolveTargetsAsync(references, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? targets, references.ToArray())) continue;
            // A reference a field names that resolves to nothing stops these objects' change: the request would
            // otherwise REPLACE the field with the part that resolved (-Template 'typo' would unlink all).
            if (!TryRun(PrepareRequestAsync, references.ToArray())) continue;
            // Confirmed per object by name (host 'web-01' (10084)), so -WhatIf lists what would change. A change that also
            // deletes (Consequence) asks even where the impact is below $ConfirmPreference, as Clear-ZbxHistory does.
            foreach (ulong id in Consequence is { } deletes ? ConfirmedDeleting(targets, $"Set {api} and {deletes}") : Confirmed(targets, $"Set {api}", Force))
            {
                // A request these values cannot make (a credential beside its own user name or password) is these
                // objects' error, as an argument the server refuses is: the other runs of records go on.
                try
                {
                    requests[id] = (TRequest)ZabbixParts.Fit(BuildRequest(id)!);
                }
                catch (ZabbixParameterException refused)
                {
                    WriteError(ZabbixErrors.From(refused, id));
                    break;
                }
            }
        }
        _bound = null;
        // A *.update is one transaction, as a *.delete is: the SDK's runner sends the batches and splits a refused one.
        var idOfRequest = requests.ToDictionary(pair => (object)pair.Value!, pair => pair.Key, ReferenceEqualityComparer.Instance);
        IReadOnlyList<ulong> changed = ChangeInBatches([.. requests.Keys], Batch, ThrottleLimit, Policy,
            (ids, options, cancellationToken) => OutcomeAsync(UpdateAsync(ZabbixClient, [.. ids.Select(id => requests[id])], options, cancellationToken), request => idOfRequest[request!]));
        if (changed.Count > 0) TryRun(cancellationToken => AfterChangeAsync(changed, cancellationToken), changed.ToArray());
        if (!PassThru || changed.Count == 0) return;
        if (TryRun(async cancellationToken => await NamedAsync(await ShapeOf<TEntity>().SelectByIdAsync(ZabbixClient, changed, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false), out IReadOnlyList<TEntity>? updated, changed.ToArray()))
        {
            foreach (TEntity entity in updated) WriteResult(entity);
        }
    }

    /// <summary>
    /// Resolves any <see cref="ZabbixReference{TEntity}"/>-array parameter (a nested collection field such
    /// as <c>-Group</c>/<c>-Template</c>, one <c>.get</c> per distinct referenced entity type) into the ids
    /// <see cref="BuildRequest"/> needs, once for the whole confirmed batch — before any request is built, so a name
    /// resolves exactly once no matter how many ids are confirmed. The base does nothing; a generated <c>Set-</c>
    /// cmdlet with a reference-array field overrides it.
    /// </summary>
    /// <param name="cancellationToken">The operation's token.</param>
    private protected virtual Task PrepareRequestAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// What this run of records' change also deletes, as the confirmation says it (<c>delete what the unlinked templates
    /// created</c>); <see langword="null"/> when it deletes nothing. Read after <see cref="PrepareRequestAsync"/>.
    /// </summary>
    private protected virtual string? Consequence => null;

    /// <summary>
    /// What follows the update for the objects it changed, before <c>-PassThru</c> reads them back: a generated
    /// <c>Set-</c> with <c>-UnlinkTemplate</c> unlinks there. The base does nothing.
    /// </summary>
    /// <param name="changed">The ids the update changed.</param>
    /// <param name="cancellationToken">The stop token.</param>
    private protected virtual Task AfterChangeAsync(IReadOnlyList<ulong> changed, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// What <paramref name="update"/> came to, as the batch runner reads it (<see cref="ZabbixServerCmdlet.ZabbixBatchIds.OfAsync"/>):
    /// the SDK's batch failure is typed by the request its call took, <typeparamref name="TRequest"/>. A command that
    /// sends one of two requests (a generated <c>Set-</c> with a scope, whose <typeparamref name="TRequest"/> is
    /// <see cref="object"/>) reads the failure of the one it sent.
    /// </summary>
    /// <param name="update">The SDK call (<see cref="UpdateAsync"/>).</param>
    /// <param name="idOf">The id of the object a request changes.</param>
    private protected virtual Task<ZabbixBatchIds?> OutcomeAsync(Task update, Func<TRequest, ulong> idOf) => ZabbixBatchIds.OfAsync(update, idOf);

    // Confirms each object of a change that also deletes: ShouldProcess, then ShouldContinue unless -Force.
    private List<ulong> ConfirmedDeleting(IEnumerable<(ulong Id, string Target)> targets, string action)
    {
        List<ulong> confirmed = [];
        foreach ((ulong id, string target) in targets.DistinctBy(target => target.Id))
        {
            if (ShouldChange(target, action, Force)) confirmed.Add(id);
        }
        return confirmed;
    }

    /// <summary>The confirmed id's request: <c>new TRequest { IdField = id.ToString(), Field = Field, ... }</c> (only bound parameters set).</summary>
    /// <param name="id">The confirmed id.</param>
    private protected abstract TRequest BuildRequest(ulong id);

    /// <summary>The SDK call: <c>client.&lt;Entities&gt;.UpdateAsync(requests, options, cancellationToken)</c>.</summary>
    /// <param name="client">The server.</param>
    /// <param name="requests">One request per confirmed id.</param>
    /// <param name="options">The batches to send them in.</param>
    /// <param name="cancellationToken">The stop token.</param>
    private protected abstract Task<IReadOnlyList<ulong>> UpdateAsync(ZabbixClient client, IReadOnlyList<TRequest> requests, ZabbixBatchOptions options, CancellationToken cancellationToken);
}
