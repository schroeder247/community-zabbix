// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The base of the commands that change several objects and are not told which by <c>-Name</c>, <c>-Id</c> or a piped
/// object of their own kind: the <c>New-</c> commands, and the relationship commands (<c>Add-ZbxHostGroupMember</c>,
/// <c>Add-ZbxTag</c>, <c>Confirm-ZbxProblem</c>…). They take the same <c>-BatchSize</c>, <c>-ThrottleLimit</c> and
/// <c>-FailurePolicy</c> as <see cref="ZabbixBatchedTargetCmdlet{TEntity}"/>, with the same meaning, and change through the
/// SDK's batch runner.
/// </summary>
public abstract class ZabbixBatchedCmdlet : ZabbixServerCmdlet, IDynamicParameters
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixBatchedCmdlet()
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

    /// <summary>
    /// Changes <paramref name="ids"/> through the SDK's batch runner with this command's <c>-BatchSize</c>,
    /// <c>-ThrottleLimit</c> and <c>-FailurePolicy</c> (<see cref="ZabbixServerCmdlet.ChangeInBatches"/>).
    /// </summary>
    /// <param name="ids">The confirmed objects.</param>
    /// <param name="change">The SDK call over the ids, with the batch options.</param>
    /// <returns>The ids changed, in input order.</returns>
    private protected IReadOnlyList<ulong> ChangeInBatches(IReadOnlyList<ulong> ids, Func<IReadOnlyList<ulong>, ZabbixBatchOptions, CancellationToken, Task<ZabbixBatchIds?>> change)
        => ChangeInBatches(ids, Batch, ThrottleLimit, Policy, change);
}
