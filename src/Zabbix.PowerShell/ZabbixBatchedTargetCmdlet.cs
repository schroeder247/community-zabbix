// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The base of the <c>Set-</c> and <c>Remove-</c> commands, which change every object piped to them in calls of
/// <c>-BatchSize</c>, <c>-ThrottleLimit</c> at once, as the SDK's <c>ZabbixBatchOptions</c> splits a call: each batch
/// is one call, a batch the server refuses for what is in it goes again one object a call so each refusal is its own
/// error record, and the outcome, the records and their order are the same whatever <c>-ThrottleLimit</c> is.
/// </summary>
/// <typeparam name="TEntity">The record the command changes.</typeparam>
public abstract class ZabbixBatchedTargetCmdlet<TEntity> : ZabbixTargetCmdlet<TEntity>
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixBatchedTargetCmdlet()
    {
    }

    /// <summary>
    /// Sends the objects in calls of at most this many, as they arrive on the pipeline: a batch goes once
    /// <c>-BatchSize</c> times <c>-ThrottleLimit</c> objects are waiting, and the rest when the input ends. Unset, every
    /// object waits for the end of the input and goes in one call (<c>ZabbixBatchOptions.BatchSize</c> in the SDK).
    /// </summary>
    [Parameter]
    [ValidateRange(1, int.MaxValue)]
    public int BatchSize { get; set; }

    /// <summary>
    /// The most batches in flight at once, as <c>ForEach-Object -Parallel</c> takes it; 1, the default, sends each after
    /// the last one answered. It needs <c>-BatchSize</c> (<c>ZabbixBatchOptions.MaxDegreeOfParallelism</c> in the SDK).
    /// </summary>
    [Parameter]
    [ValidateRange(1, int.MaxValue)]
    public int ThrottleLimit { get; set; } = 1;

    /// <summary>The batch size, or <see langword="null"/> when <c>-BatchSize</c> isn't bound.</summary>
    private protected int? Batch => BatchSize > 0 ? BatchSize : null;

    /// <summary>Whether <paramref name="waiting"/> objects make a flush: <c>-BatchSize</c> is bound and a full round of batches waits.</summary>
    /// <param name="waiting">The objects buffered since the last flush.</param>
    private protected bool FullRound(int waiting) => Batch is { } size && waiting >= (long)size * ThrottleLimit;
}
