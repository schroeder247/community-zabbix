// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of every <c>New-Zbx&lt;Entity&gt;</c> cmdlet (the generator emits the derived classes). The derived
/// class declares one <c>[Parameter]</c> per <c>*CreateRequest</c> field (an API-required field is <c>Mandatory</c> in the
/// <c>Fields</c> set and optional in the <c>AdditionalProperty</c> set, where <c>-AdditionalProperty</c> may supply it and
/// the request is validated after the merge) and builds each record's request in <see cref="BuildRequestAsync"/>. The base
/// confirms each record with <see cref="Cmdlet.ShouldProcess(string, string)"/> alone (<c>ConfirmImpact.Medium</c>, below
/// the default <c>$ConfirmPreference</c> of <c>High</c>, so an ordinary call prompts for nothing; <c>-WhatIf</c> previews,
/// <c>-Confirm</c> asks), builds its request from that record's own bound values, and holds it. The held requests go to the
/// SDK's batch runner as <c>Set-</c> and <c>Remove-</c> send theirs (<see cref="ZabbixBatchedCmdlet"/>): every one in one
/// <c>.create</c> when the input ends, or a round of <c>-BatchSize</c> as it arrives, a refused call bisected down to the
/// records the server refuses unless <c>-ErrorAction Stop</c>. The created objects are read back in one <c>.get</c> and
/// written as the entity, in the order of the records, as <c>Get-Zbx&lt;Entity&gt;</c> writes it, so there is no
/// <c>-PassThru</c> switch. A derived class may add to what it writes (<see cref="CompleteAsync"/>). A refused record's
/// error names it as the confirmation did (<c>host 'web-01'</c>); when a call after <c>.create</c> answered fails, the
/// error names the created ids, since those objects exist, and what was read back is still written.
/// </summary>
/// <typeparam name="TEntity">The object created (for <see cref="ZabbixEntities"/>: its API name in the confirmation prompt, and the shape read back).</typeparam>
public abstract class ZabbixNewCmdlet<TEntity> : ZabbixBatchedCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixNewCmdlet()
    {
    }

    /// <summary>
    /// Creates without a confirmation prompt even where <c>$ConfirmPreference</c> is at or below
    /// <c>ConfirmImpact.Medium</c>; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply
    /// (<see cref="ZabbixCmdlet.ShouldProcessUnlessForced"/>).
    /// </summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <summary>
    /// A piped object, whose properties bind the command's parameters by name: an <c>Import-Csv</c> row or a
    /// <c>[pscustomobject]</c> with <c>Name</c>, <c>InterfaceIP</c>, … columns creates one object per row. A piped Zabbix
    /// record binds only what is its own (<see cref="ZabbixPipedRecord"/>: <c>Get-ZbxHost | New-ZbxItem</c> takes the
    /// host's id, never its name or description), and an object that binds nothing is refused.
    /// </summary>
    /// <remarks>
    /// Its own hidden parameter, as on <see cref="ZabbixGetCmdlet{TEntity, TParameters}.InputObject"/>: the binder binds a
    /// piped object to it by value and to the other parameters by property name, so the command sees which object the
    /// properties came from.
    /// </remarks>
    [Parameter(ValueFromPipeline = true, DontShow = true)]
    public PSObject? InputObject { get; set; }

    /// <summary>
    /// The name of the object to create, for the confirmation prompt and <c>-WhatIf</c> (<c>host 'web-01'</c>);
    /// <see langword="null"/> when it has none. The generated class returns its name parameter, or the name
    /// <c>-AdditionalProperty</c> gives.
    /// </summary>
    private protected virtual string? CreatedName => null;

    /// <summary>
    /// The names <c>-Name</c> gives when it takes several, one object created for each (a <c>New-</c> whose object needs
    /// nothing but its name: <c>New-ZbxHostGroup -Name 'Web', 'Databases'</c>); <see langword="null"/> on a command that
    /// takes one name, and when none is bound.
    /// </summary>
    private protected virtual string[]? CreatedNames => null;

    /// <summary>The one of <see cref="CreatedNames"/> whose request is being built; <see langword="null"/> when the command takes one name or none is bound.</summary>
    private protected string? CurrentName { get; private set; }

    // The parameters written on the command line: what the pipeline binds is what a record adds to them.
    private HashSet<string> _written = [];

    /// <inheritdoc/>
    protected override void BeginProcessing()
    {
        _written = [.. MyInvocation.BoundParameters.Keys];
        base.BeginProcessing();
    }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        try
        {
            // A piped $null is no input: nothing to create from it (the binder gives the by-value parameter $null).
            if (MyInvocation.ExpectingInput && InputObject is null) return;
            if (InputObject is { BaseObject: { } piped })
            {
                if (ZabbixPipedRecord.IsZabbixRecord(piped)) ZabbixPipedRecord.DropForeign(this, piped.GetType(), _written, nameof(InputObject));
                ZabbixPipedRecord.DropEmptyCells(this, InputObject, _written);
                if (!ZabbixPipedRecord.BoundAny(this, _written, nameof(InputObject)))
                {
                    // The binder's own id, as Get- writes it: the object is not this command's input.
                    WriteError(new ErrorRecord(new ParameterBindingException("The input object cannot be bound to any parameter of the command: " + ZabbixPipedRecord.WhyUnbound(piped) + "."),
                        ZabbixPipedRecord.EngineInputNotBound, ErrorCategory.InvalidArgument, InputObject));
                    return;
                }
            }
            string api = ShapeOf<TEntity>().Api;
            // One request per name where -Name gives several; one for the record otherwise.
            string?[] requested = CreatedNames is { Length: > 0 } names ? names : new string?[] { null };
            Progress.Select(requested.Length);
            foreach (string? one in requested)
            {
                CurrentName = one;
                string target = CreatedName is { Length: > 0 } name ? $"{api} '{name}'" : $"new {api}";
                // The request is built now, from this record's own bound values; it is sent with the others at the next flush.
                if (ShouldProcessUnlessForced(target, $"New {api}", Force) && TryRun(BuildRequestAsync, out object? request, target)) _pending.Add((ZabbixParts.Fit(request!), target));
            }
        }
        finally
        {
            CurrentName = null;
            // The next record's keys are its own (ZabbixPipedRecord.Forget): BoundAny and the required-field check read them.
            ZabbixPipedRecord.Forget(this, _written);
        }
        // With -BatchSize, a full round of records goes as soon as it has arrived, so a long pipeline streams.
        if (FullRound(_pending.Count)) Flush();
    }

    /// <inheritdoc/>
    private protected override void FinishInput() => Flush();

    // The requests built since the last flush, each with its record's name for the error records.
    private readonly List<(object Request, string Target)> _pending = [];

    // Creates what has arrived since the last flush, through the SDK's batch runner, then reads the created objects back.
    private void Flush()
    {
        if (_pending.Count == 0) return;
        (object Request, string Target)[] arrived = [.. _pending];
        _pending.Clear();
        string[] targets = [.. arrived.Select(record => record.Target)];
        Progress.BeginBatch(arrived.Length);
        // A run the Stop policy ended creates nothing more: each record is named as not sent.
        if (BatchStopped)
        {
            Progress.Settle(notSent: targets.Length);
            WriteNotSent(targets);
            return;
        }
        ZabbixBatchOptions options = BatchOptions(Batch, ThrottleLimit, Policy);
        if (!TryRun(cancellationToken => CreateAsync([.. arrived.Select(record => record.Request)], options, cancellationToken), out ZabbixCreateOutcome? outcome, targets.Length == 1 ? targets[0] : targets))
        {
            Progress.SettleFailure(targets.Length);
            BatchStopped = options.FailurePolicy == ZabbixBatchFailurePolicy.Stop;
            return;
        }
        Progress.Settle(outcome.Created.Count, outcome.Failures.Count, outcome.NotSent.Count);
        var targetOf = arrived.ToDictionary(record => record.Request, record => record.Target, ReferenceEqualityComparer.Instance);
        // One record per failed call, naming the records it carried, in input order.
        foreach (IGrouping<Exception, object> refused in outcome.Failures.GroupBy(pair => pair.Value, pair => pair.Key, ReferenceEqualityComparer.Instance as IEqualityComparer<Exception>))
        {
            string[] named = [.. refused.Select(request => targetOf[request])];
            WriteError(ZabbixErrors.From(refused.Key, named.Length == 1 ? named[0] : named));
        }
        if (options.FailurePolicy == ZabbixBatchFailurePolicy.Stop && outcome.Failures.Count > 0) BatchStopped = true;
        if (outcome.NotSent.Count > 0) WriteNotSent([.. outcome.NotSent.Select(request => targetOf[request])]);
        if (outcome.Created.Count == 0) return;
        ulong[] ids = [.. outcome.Created.Select(created => created.Id)];
        string createdTargets = string.Join(", ", outcome.Created.Select(created => targetOf[created.Request]));
        if (TryRun(cancellationToken => ReadBackAsync(createdTargets, ids, cancellationToken), out IReadOnlyList<object>? written, ids))
        {
            foreach (object entity in written) WriteResult(entity);
        }
    }

    // The created objects, read back in one .get and put in the order of the records.
    private async Task<IReadOnlyList<object>> ReadBackAsync(string target, IReadOnlyList<ulong> ids, CancellationToken cancellationToken)
    {
        IReadOnlyList<TEntity> created;
        try
        {
            ZabbixEntityShape<TEntity> shape = ShapeOf<TEntity>();
            var order = ids.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index);
            created = [.. (await NamedAsync(await shape.SelectByIdAsync(ZabbixClient, ids, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false))
                .OrderBy(entity => shape.IdOf(entity) is { } id && order.TryGetValue(id, out int index) ? index : int.MaxValue)];
        }
        catch (Exception failure) when (CreatedThenFailed(failure, target, ids, cancellationToken))
        {
            return [];
        }
        try
        {
            return await CompleteAsync(ids, created, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (CreatedThenFailed(failure, target, ids, cancellationToken))
        {
            // New-ZbxToken -Generate whose token.generate failed: the token exists, without its secret.
            return [.. created.Cast<object>()];
        }
    }

    /// <summary>
    /// What the command writes for the objects it created: the records read back, unless a derived class adds to them
    /// (<c>New-ZbxToken -Generate</c> adds each token's secret).
    /// </summary>
    /// <param name="ids">The ids <c>.create</c> answered.</param>
    /// <param name="created">The records read back.</param>
    /// <param name="cancellationToken">The stop token.</param>
    private protected virtual Task<IReadOnlyList<object>> CompleteAsync(IReadOnlyList<ulong> ids, IReadOnlyList<TEntity> created, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<object>>([.. created.Cast<object>()]);

    /// <summary>
    /// This record's request: <c>new TRequest { ... }</c> from the bound parameters, its references resolved and
    /// <c>-AdditionalProperty</c> merged; a <see cref="ZabbixParameterException"/> when the record cannot make one.
    /// </summary>
    /// <param name="cancellationToken">The stop token.</param>
    private protected abstract Task<object> BuildRequestAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The SDK call over the held requests: <c>ZabbixClient.&lt;Entities&gt;.CreateAsync(requests, options, cancellationToken)</c>,
    /// read by <see cref="CreatedAsync{TRequest}"/>.
    /// </summary>
    /// <param name="requests">The requests <see cref="BuildRequestAsync"/> built, in the order of the records.</param>
    /// <param name="options">The batches to send them in.</param>
    /// <param name="cancellationToken">The stop token.</param>
    private protected abstract Task<ZabbixCreateOutcome> CreateAsync(IReadOnlyList<object> requests, ZabbixBatchOptions options, CancellationToken cancellationToken);

    /// <summary>Runs a batched create and reads what it came to, request by request (<see cref="ZabbixBatchException{TItem}"/> when a batch failed).</summary>
    /// <typeparam name="TRequest">The entity's <c>*CreateRequest</c>.</typeparam>
    /// <param name="requests">The requests, in order.</param>
    /// <param name="create">The SDK call, answering one id per request.</param>
    /// <param name="createOne">The SDK call for one request, which sends it as the API's single object: one record is one plain call, as it always was.</param>
    /// <returns>The requests created with their ids, those refused with their failure, and those not sent.</returns>
    private protected static async Task<ZabbixCreateOutcome> CreatedAsync<TRequest>(IReadOnlyList<object> requests, Func<IReadOnlyList<TRequest>, Task<IReadOnlyList<ulong>>> create, Func<TRequest, Task<ulong>> createOne)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(createOne);
        TRequest[] typed = [.. requests.Cast<TRequest>()];
        try
        {
            IReadOnlyList<ulong> ids = typed.Length == 1 ? [await createOne(typed[0]).ConfigureAwait(false)] : await create(typed).ConfigureAwait(false);
            return new([.. typed.Zip(ids, (request, id) => ((object)request!, id))], [], []);
        }
        catch (ZabbixBatchException<TRequest> failure)
        {
            return new([.. failure.Succeeded.Zip(failure.Answered, (request, id) => ((object)request!, id))],
                [.. failure.Failures.Select(pair => new KeyValuePair<object, Exception>(pair.Key!, pair.Value))], [.. failure.NotSent.Select(request => (object)request!)]);
        }
    }

    /// <summary>What a batched create came to.</summary>
    /// <param name="Created">Each request created, with the id the server answered for it, in order.</param>
    /// <param name="Failures">Each request refused, with its call's failure, in order.</param>
    /// <param name="NotSent">The requests a <see cref="ZabbixBatchFailurePolicy.Stop"/> run did not send.</param>
    private protected sealed record ZabbixCreateOutcome(IReadOnlyList<(object Request, ulong Id)> Created, IReadOnlyList<KeyValuePair<object, Exception>> Failures, IReadOnlyList<object> NotSent);
}
