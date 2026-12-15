// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of every <c>Remove-Zbx&lt;Entity&gt;</c> cmdlet: the objects named by <c>-Name</c>, <c>-Id</c> or the
/// pipeline (<see cref="ZabbixTargetCmdlet{TEntity}"/>), resolved in one <c>.get</c>, confirmed per object with
/// <see cref="Cmdlet.ShouldProcess(string, string)"/> alone (the generated <c>[Cmdlet]</c> attribute carries
/// <c>ConfirmImpact.High</c>, so this prompts by default; no second
/// <see cref="Cmdlet.ShouldContinue(string, string, ref bool, ref bool)"/> is layered on an ordinary delete), deleted through
/// the SDK's batch runner under the stop token (its <c>FailurePolicy</c>, <c>Bisect</c> unless <c>-ErrorAction Stop</c>,
/// splits a batch the server refuses down to the bad objects), so the rest go and each failure is an error record. The derived class declares <c>-Name</c> and <c>-Id</c> (their
/// attributes are keyed on the entity) and the one call.
/// </summary>
/// <typeparam name="TEntity">The object removed.</typeparam>
public abstract class ZabbixRemoveCmdlet<TEntity> : ZabbixBatchedTargetCmdlet<TEntity>
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixRemoveCmdlet()
    {
    }

    private readonly List<ZabbixReference<TEntity>> _references = [];

    /// <summary>
    /// Removes without the confirmation prompt (ConfirmImpact High), so a script or a host that cannot prompt can delete;
    /// <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.
    /// </summary>
    /// <remarks>
    /// Skips the <see cref="Cmdlet.ShouldProcess(string, string)"/> prompt, as Learn's RD05 guideline describes for
    /// <c>Force</c> (<see cref="ZabbixCmdlet.ShouldProcessUnlessForced"/>).
    /// </remarks>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override string Doing => "remove";

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        try
        {
            if (TryTargets(out List<ZabbixReference<TEntity>> references)) _references.AddRange(references);
        }
        finally
        {
            ZabbixPipedRecord.Forget(this, Written);
        }
        // With -BatchSize, a full round of batches goes as soon as it has arrived, so a long pipeline streams.
        if (FullRound(_references.Count)) Flush();
    }

    /// <inheritdoc/>
    protected override void EndProcessing() => Flush();

    // Removes what has arrived since the last flush.
    private void Flush()
    {
        if (_references.Count == 0) return;
        ZabbixReference<TEntity>[] arrived = [.. _references];
        _references.Clear();
        // Resolved first, then confirmed per object by name (host 'web-01' (10084)), so -WhatIf lists what would go.
        if (!TryRun(cancellationToken => ResolveTargetsAsync(arrived, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? targets, arrived)) return;
        string api = ZabbixEntities.Of<TEntity>().Api;
        // A *.delete is one transaction: one id that does not exist (or cannot be deleted) refuses the whole batch
        // (measured on 7.0.31, 7.4.15 and 8.0.0: "No permissions to referred object or it does not exist!", nothing
        // deleted), and the SDK's runner splits it down to that id unless -ErrorAction Stop.
        ChangeInBatches(Confirmed(targets, $"Remove {api}", Force), Batch, ThrottleLimit, Policy, (ids, options, cancellationToken) => DeleteAsync(ZabbixClient, ids, options, cancellationToken));
    }

    /// <summary>
    /// The SDK call, <c>client.&lt;Entities&gt;.DeleteAsync(ids, options, cancellationToken)</c>, read by
    /// <see cref="ZabbixServerCmdlet.ZabbixBatchIds.OfAsync"/>: <see langword="null"/> when every object went.
    /// </summary>
    /// <param name="client">The server.</param>
    /// <param name="ids">The confirmed ids.</param>
    /// <param name="options">The batches to send them in.</param>
    /// <param name="cancellationToken">The stop token.</param>
    private protected abstract Task<ZabbixBatchIds?> DeleteAsync(ZabbixClient client, IReadOnlyList<ulong> ids, ZabbixBatchOptions options, CancellationToken cancellationToken);
}
