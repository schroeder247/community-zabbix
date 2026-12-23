// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The base of the <c>Set-</c> and <c>Remove-</c> commands, which change every object piped to them in calls of
/// <c>-BatchSize</c>, <c>-ThrottleLimit</c> at once, through the SDK's own batch runner (<c>ZabbixBatchOptions</c>): each
/// batch is one call, <c>-FailurePolicy</c> says what follows a refused one, each failure is an error record naming the
/// objects its call carried, and the outcome, the records and their order are the same whatever <c>-ThrottleLimit</c> is.
/// </summary>
/// <typeparam name="TEntity">The record the command changes.</typeparam>
public abstract class ZabbixBatchedTargetCmdlet<TEntity> : ZabbixTargetCmdlet<TEntity>, IDynamicParameters
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixBatchedTargetCmdlet()
    {
    }

    /// <summary>
    /// Sends the objects in calls of at most this many, as they arrive on the pipeline: a batch goes once
    /// <c>-BatchSize</c> times <c>-ThrottleLimit</c> objects are waiting, and the rest when the input ends. Unset, every
    /// object waits for the end of the input and goes in one call. It adds <c>-ThrottleLimit</c>, the most batches in
    /// flight at once (1, the default, sends each after the last one answered), as <c>ForEach-Object -Parallel</c> takes it.
    /// </summary>
    /// <remarks><c>ZabbixBatchOptions.BatchSize</c> in the SDK.</remarks>
    [Parameter]
    [ValidateRange(1, int.MaxValue)]
    public int BatchSize { get; set; }

    /// <summary>
    /// The most batches in flight at once, as <c>ForEach-Object -Parallel</c> takes it: 1, the default, sends each batch
    /// after the server answered the last one. The outcome, the error records and their order are the same whatever the
    /// limit is. Without <c>-BatchSize</c> every object goes in one call, so there is nothing to run at once.
    /// </summary>
    /// <remarks>
    /// <c>ZabbixBatchOptions.MaxDegreeOfParallelism</c> in the SDK. This summary is the help text of the dynamic
    /// parameter <c>-ThrottleLimit</c> (Zabbix.PowerShell.HelpGen reads it from the member of the parameter's name).
    /// </remarks>
    private protected int ThrottleLimit => DynamicValue(nameof(ThrottleLimit)) is int limit ? limit : 1;

    /// <summary>The dynamic parameters: <c>-ThrottleLimit</c> beside <c>-BatchSize</c>, and the command's own.</summary>
    /// <returns>The parameters, or <see langword="null"/> when there are none.</returns>
    public object? GetDynamicParameters() => DynamicParameters();

    /// <inheritdoc/>
    private protected override void AddDynamicParameters(RuntimeDefinedParameterDictionary dynamic)
    {
        base.AddDynamicParameters(dynamic);
        if (BatchSize > 0) dynamic.Add(nameof(ThrottleLimit), DynamicParameter(nameof(ThrottleLimit), typeof(int), new ValidateRangeAttribute(1, int.MaxValue)));
    }

    /// <summary>
    /// What happens after the server refuses a batch: <c>Stop</c> writes the batch's error and sends nothing more;
    /// <c>Continue</c> writes it and goes on; <c>Bisect</c> and <c>RetryIndividually</c> send the batch again in parts, so
    /// only the objects the server refuses are errors. Unset, it follows the error preference: <c>Stop</c> under
    /// <c>-ErrorAction Stop</c>, else <c>Bisect</c>.
    /// </summary>
    /// <remarks><c>ZabbixBatchOptions.FailurePolicy</c> in the SDK.</remarks>
    [Parameter]
    public ZabbixBatchFailurePolicy FailurePolicy { get; set; }

    /// <summary>The batch size, or <see langword="null"/> when <c>-BatchSize</c> isn't bound.</summary>
    private protected int? Batch => BatchSize > 0 ? BatchSize : null;

    /// <summary>The policy, or <see langword="null"/> when <c>-FailurePolicy</c> isn't bound.</summary>
    private protected ZabbixBatchFailurePolicy? Policy => MyInvocation.BoundParameters.ContainsKey(nameof(FailurePolicy)) ? FailurePolicy : null;

    /// <summary>Whether <paramref name="waiting"/> objects make a flush: <c>-BatchSize</c> is bound and a full round of batches waits.</summary>
    /// <param name="waiting">The objects buffered since the last flush.</param>
    private protected bool FullRound(int waiting) => Batch is { } size && waiting >= (long)size * ThrottleLimit;

    // The objects named since the last flush (Gather).
    private readonly List<ZabbixReference<TEntity>> _arrived = [];

    /// <summary>
    /// The <c>ProcessRecord</c> of a command that changes the objects it is given and nothing per record: gathers this
    /// record's objects and, with <c>-BatchSize</c>, hands a full round of them to <paramref name="change"/> as soon as it
    /// has arrived, so a long pipeline streams. The command's <c>EndProcessing</c> calls <see cref="Release"/> with the
    /// same <paramref name="change"/>.
    /// </summary>
    /// <param name="change">Resolves, confirms and changes the objects (through <see cref="ZabbixServerCmdlet.ChangeInBatches"/>).</param>
    private protected void Gather(Action<IReadOnlyList<ZabbixReference<TEntity>>> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        try
        {
            if (TryTargets(out List<ZabbixReference<TEntity>> references)) _arrived.AddRange(references);
        }
        finally
        {
            ZabbixPipedRecord.Forget(this, Written);
        }
        if (FullRound(_arrived.Count)) Release(change);
    }

    /// <summary>Hands what <see cref="Gather"/> holds to <paramref name="change"/>, if anything: at a full round, and at the end of the input.</summary>
    /// <param name="change">Resolves, confirms and changes the objects.</param>
    private protected void Release(Action<IReadOnlyList<ZabbixReference<TEntity>>> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (_arrived.Count == 0) return;
        ZabbixReference<TEntity>[] arrived = [.. _arrived];
        _arrived.Clear();
        change(arrived);
    }

    /// <summary>
    /// The usual change: resolves <paramref name="arrived"/> (one <c>.get</c> for the names), confirms each object by name,
    /// and sends the confirmed ones through the SDK's batch runner (<see cref="ZabbixServerCmdlet.ChangeInBatches"/>).
    /// </summary>
    /// <param name="arrived">The objects gathered.</param>
    /// <param name="action">The change, as the prompt says it (<c>Unblock user</c>).</param>
    /// <param name="force">Whether <c>-Force</c> was given.</param>
    /// <param name="change">The SDK call over the confirmed ids, with the batch options.</param>
    /// <returns>The ids changed, in input order.</returns>
    private protected IReadOnlyList<ulong> ConfirmAndChange(IReadOnlyList<ZabbixReference<TEntity>> arrived, string action, bool force,
        Func<IReadOnlyList<ulong>, ZabbixBatchOptions, CancellationToken, Task<ZabbixBatchIds?>> change)
    {
        if (!TryConfirm(arrived, action, force, out IReadOnlyList<ulong> ids)) return [];
        return ChangeInBatches(ids, Batch, ThrottleLimit, Policy, change);
    }
}
