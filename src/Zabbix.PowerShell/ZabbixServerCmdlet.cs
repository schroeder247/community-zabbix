// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of a command that talks to a connected server: the current server of the runspace's context, or
/// the one named (or given) by <c>-Connection</c>. It keeps no state of its own; each call holds a lease on the
/// connection so a reconnect in this or another runspace cannot dispose it mid-call.
/// </summary>
public abstract class ZabbixServerCmdlet : ZabbixCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixServerCmdlet()
    {
    }

    private ZabbixConnection? _connection;

    /// <summary>
    /// The server to talk to: a connection name from <c>Get-ZbxContext</c>, or the connection object. The current server when
    /// omitted. A <c>$null</c> given (a <c>Connect-ZbxServer -PassThru</c> that failed, a misspelt variable) is refused, never
    /// taken as the current server: a command meant for one server must not reach another.
    /// </summary>
    [Parameter]
    [ValidateNotNull]
    [ZabbixConnectionTransformation]
    [ZabbixConnectionCompleter]
    public ZabbixConnection? Connection { get; set; }

    /// <summary>Whether <c>-Include</c> names <paramref name="name"/>, in any case (its <c>ValidateSet</c> ignores case too).</summary>
    /// <param name="include">The names given.</param>
    /// <param name="name">The related objects' name.</param>
    private protected static bool Includes(string[]? include, string name) => include?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;

    private ZabbixPage? _page;

    /// <summary>The engine's <c>-First</c>/<c>-Skip</c> over what a hand-written read writes; only a command declared with <c>SupportsPaging</c> uses it.</summary>
    private protected ZabbixPage Paging => _page ??= new(PagingParameters);

    /// <summary>
    /// Writes a read's answer through <see cref="Paging"/>: its total first with <c>-IncludeTotalCount</c>, then what
    /// <c>-Skip</c> and <c>-First</c> let through.
    /// </summary>
    /// <typeparam name="T">The element.</typeparam>
    /// <param name="found">The read's answer.</param>
    private protected void WritePaged<T>(IReadOnlyList<T> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (PagingParameters.IncludeTotalCount.IsPresent) WriteObject(PagingParameters.NewTotalCount((ulong)found.Count, 1.0));
        foreach (T item in found)
        {
            if (Paging.Exhausted) return;
            if (Paging.Admit()) WriteObject(item);
        }
    }

    // The names looked up so far, kept for the command: the next page's items are mostly this page's.
    private ZabbixRowNames? _rowNames;

    /// <summary>
    /// Puts on each of <paramref name="rows"/> the names its view shows of the objects it holds only the ids of
    /// (<see cref="ZabbixRowNames"/>). Call inside an operation.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="rows">The records read.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <returns><paramref name="rows"/>.</returns>
    private protected async Task<IReadOnlyList<T>> NamedAsync<T>(IReadOnlyList<T> rows, CancellationToken cancellationToken)
    {
        await (_rowNames ??= new ZabbixRowNames(ZabbixClient)).NameAsync(rows, cancellationToken).ConfigureAwait(false);
        return rows;
    }

    /// <summary>The connection this command talks to; a terminating error when the session is not connected.</summary>
    private protected ZabbixConnection Connected => _connection ??= Connection ?? ZabbixContext.Current ?? NotConnected();

    /// <summary>
    /// The SDK root of <see cref="Connected"/>. Named after its type (as <see cref="ZabbixCmdlet.ZabbixContext"/> is), so a
    /// command can keep a <c>-Server</c> parameter (a trapper's address) without hiding it.
    /// </summary>
    private protected ZabbixClient ZabbixClient => Connected.Client;

    /// <summary>
    /// Whether this command needs a connection before it runs. A command that can do its work without the API (a
    /// sender given its trapper) answers <see langword="false"/> for that invocation; it then runs on the connection
    /// only when one exists.
    /// </summary>
    private protected virtual bool NeedsConnection => true;

    /// <summary>The connection this command would talk to, or <see langword="null"/> when the runspace has none.</summary>
    private protected ZabbixConnection? ConnectedOrNull => _connection ?? Connection ?? ZabbixContext.Current;

    /// <inheritdoc/>
    private protected override ZabbixConnection? RunConnection => NeedsConnection ? Connected : ConnectedOrNull;

    /// <summary>
    /// Requires a connection before anything else runs — including a derived <c>New-</c>/<c>Set-</c>/<c>Remove-</c>
    /// cmdlet's own <see cref="Cmdlet.ShouldProcess(string, string)"/>/<see cref="Cmdlet.ShouldContinue(string, string, ref bool, ref bool)"/>
    /// prompts in <see cref="ZabbixCmdlet.ShouldChange"/>. Without this, a write cmdlet with no ambient connection would
    /// prompt first and only discover it has nothing to talk to afterward — in a host with no interactive console
    /// (a CI runner, a non-interactive Pester suite) <see cref="Cmdlet.ShouldContinue(string, string, ref bool, ref bool)"/>
    /// itself throws a bare <see cref="NullReferenceException"/> from
    /// <c>Microsoft.PowerShell.ConsoleHostUserInterface.PromptForChoice</c> before the connection is ever checked.
    /// Checking here, in <see cref="Cmdlet.BeginProcessing"/>, means every derived cmdlet gets the same
    /// <c>ZabbixNotConnected</c> terminating error <see cref="Connected"/> already gives <c>Get-ZbxHost</c>, before
    /// any prompt or null-reference has a chance to happen.
    /// </summary>
    protected override void BeginProcessing()
    {
        base.BeginProcessing();
        if (NeedsConnection) _ = Connected;
    }

    /// <summary>
    /// The shape this command reads <typeparamref name="TEntity"/> by: how a name or a piped object becomes an id, and how
    /// the objects are read back. The entity's registered one (<see cref="ZabbixEntities"/>); a command whose objects have a
    /// second id space answers that space's shape for them while it acts there (a generated <c>Set-ZbxUserMacro
    /// -Global</c>: a global macro is the same record, read with <c>globalmacro</c> and identified by
    /// <c>globalmacroid</c>).
    /// </summary>
    /// <typeparam name="TEntity">The read model record.</typeparam>
    private protected virtual ZabbixEntityShape<TEntity> ShapeOf<TEntity>() => ZabbixEntities.Of<TEntity>();

    /// <summary>
    /// Resolves references to ids in one <c>.get</c> for all the names among them. A name that matches nothing is written
    /// as a non-terminating <c>ObjectNotFound</c> error and left out; a name that matches more than one object (item names
    /// repeat across hosts) is written as <c>ZabbixReferenceAmbiguous</c> and left out — a name never picks one of
    /// several objects to change, so the wrong object is never changed or deleted. Call it inside an operation.
    /// </summary>
    /// <typeparam name="TEntity">The object referred to.</typeparam>
    /// <param name="references">The references.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    private protected async Task<IReadOnlyList<ulong>> ResolveAsync<TEntity>(IReadOnlyList<ZabbixReference<TEntity>> references, CancellationToken cancellationToken)
        => [.. (await ResolveTargetsAsync(references, cancellationToken).ConfigureAwait(false)).Select(target => target.Id)];

    /// <summary>
    /// <see cref="ResolveAsync{TEntity}"/>, each id with the text a confirmation names its object by (one
    /// <c>ShouldProcess</c> per resolved object, never "3 host(s)" before resolution): the API object, its name when the
    /// reference carries one (given by name, or piped from a <c>Get-</c>), and its id — <c>host 'web-01' (10084)</c>.
    /// Call it inside an operation; confirm on the pipeline thread after it returns.
    /// </summary>
    /// <typeparam name="TEntity">The object referred to.</typeparam>
    /// <param name="references">The references.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    internal async Task<IReadOnlyList<(ulong Id, string Target)>> ResolveTargetsAsync<TEntity>(IReadOnlyList<ZabbixReference<TEntity>> references, CancellationToken cancellationToken)
    {
        (IReadOnlyList<(ulong Id, string Target)> resolved, IReadOnlyList<ErrorRecord> failures) = await ResolveCoreAsync(references, cancellationToken).ConfigureAwait(false);
        foreach (ErrorRecord failure in failures) ZabbixPipeline.Current?.Post(new ErrorWrite(failure));
        return resolved;
    }

    /// <summary>
    /// Resolves the references a request field carries (<c>Set-ZbxHost -Template</c>, <c>-Group</c>): all of them, or
    /// the change does not happen. Unlike the objects a command acts on — where one name that matches nothing leaves
    /// that object out and the rest go ahead — a field sent with the part that resolved REPLACES the field with less than
    /// was asked (<c>-Template 'typo'</c> would unlink every template). Call it inside an operation.
    /// </summary>
    /// <typeparam name="TEntity">The object referred to.</typeparam>
    /// <param name="references">The field's references.</param>
    /// <param name="parameter">The parameter that carries them, for the error.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <exception cref="ZabbixParameterException">A reference matched nothing, or more than one object.</exception>
    private protected async Task<IReadOnlyList<ulong>> ResolveFieldAsync<TEntity>(IReadOnlyList<ZabbixReference<TEntity>> references, string parameter, CancellationToken cancellationToken)
    {
        (IReadOnlyList<(ulong Id, string Target)> resolved, IReadOnlyList<ErrorRecord> failures) = await ResolveCoreAsync(references, cancellationToken).ConfigureAwait(false);
        if (failures.Count > 0)
        {
            throw new ZabbixParameterException(failures[0].FullyQualifiedErrorId, parameter,
                $"-{parameter}: {string.Join("; ", failures.Select(failure => failure.Exception.Message))}; nothing was changed");
        }
        return [.. resolved.Select(target => target.Id)];
    }

    /// <summary>
    /// The objects of <paramref name="targets"/> the user lets <paramref name="action"/> change: one
    /// <see cref="ZabbixCmdlet.ShouldProcessUnlessForced"/> per object, named by its target text, so <c>-WhatIf</c> lists
    /// each object and <c>-Confirm</c> asks for each (Yes to All answers the rest). The change itself is one call for the
    /// confirmed ones. A change that warrants no second question takes only this: <c>ConfirmImpact</c>
    /// decides whether it prompts by default, and a host that cannot prompt runs it as PowerShell's own cmdlets do.
    /// </summary>
    /// <param name="targets">The resolved objects (<see cref="ResolveTargetsAsync{TEntity}"/>).</param>
    /// <param name="action">The change, as the prompt says it.</param>
    /// <param name="force">Whether <c>-Force</c> was given.</param>
    internal IReadOnlyList<ulong> Confirmed(IEnumerable<(ulong Id, string Target)> targets, string action, bool force)
        => [.. targets.DistinctBy(target => target.Id).Where(target => ShouldProcessUnlessForced(target.Target, action, force)).Select(target => target.Id)];

    /// <summary>
    /// The shape of every command that changes a set of objects in one call: resolves <paramref name="references"/>
    /// (<see cref="ResolveTargetsAsync{TEntity}"/>, one <c>.get</c> for the names), then confirms each resolved object by
    /// name (<see cref="Confirmed"/>), so <c>-WhatIf</c> lists every object and never "3 user(s)". Runs on the pipeline
    /// thread; <see langword="false"/> when nothing is left to change (none given, none resolved, none confirmed, or the
    /// resolution failed and wrote its error).
    /// </summary>
    /// <typeparam name="TEntity">The object changed.</typeparam>
    /// <param name="references">The references gathered from the pipeline.</param>
    /// <param name="action">The change, as the prompt says it (<c>Unblock user</c>).</param>
    /// <param name="force">Whether <c>-Force</c> was given.</param>
    /// <param name="confirmed">The confirmed ids.</param>
    internal bool TryConfirm<TEntity>(IReadOnlyList<ZabbixReference<TEntity>> references, string action, bool force, out IReadOnlyList<ulong> confirmed)
    {
        confirmed = [];
        if (references.Count == 0) return false;
        if (!TryRun(cancellationToken => ResolveTargetsAsync(references, cancellationToken), out IReadOnlyList<(ulong Id, string Target)>? targets, references.ToArray())) return false;
        confirmed = Confirmed(targets, action, force);
        return confirmed.Count > 0;
    }

    /// <summary>
    /// Changes <paramref name="ids"/> through the SDK's batch runner, the same calls the C# client makes: at most
    /// <paramref name="batchSize"/> objects a call (every one in one call when unset), <paramref name="throttleLimit"/>
    /// calls at once, and the <see cref="ZabbixBatchOptions.FailurePolicy"/> given, else from the error preference. With
    /// <c>-ErrorAction Stop</c> (<see cref="ZabbixBatchFailurePolicy.Stop"/>) the first refused batch stops the run, and
    /// nothing in it changed (a call is one transaction); otherwise (<see cref="ZabbixBatchFailurePolicy.Bisect"/>) the
    /// SDK splits a batch the server refuses for what is in it down to the objects it refuses, and the rest change. Each failure is one error record that names the objects its call carried (Learn
    /// RC06: handle each record as independently as possible). Runs on the pipeline thread.
    /// </summary>
    /// <param name="ids">The confirmed objects.</param>
    /// <param name="batchSize">The most objects a call; <see langword="null"/> for one call of every object.</param>
    /// <param name="throttleLimit">The most calls in flight at once.</param>
    /// <param name="failurePolicy">The policy <c>-FailurePolicy</c> names; <see langword="null"/> to take it from the error preference.</param>
    /// <param name="change">The SDK call, over the ids it is given, with the options to run it under: what it came to, as <see cref="ZabbixServerCmdlet.ZabbixBatchIds.OfAsync"/> reads it.</param>
    /// <returns>The ids changed, in input order.</returns>
    private protected IReadOnlyList<ulong> ChangeInBatches(IReadOnlyList<ulong> ids, int? batchSize, int throttleLimit, ZabbixBatchFailurePolicy? failurePolicy,
        Func<IReadOnlyList<ulong>, ZabbixBatchOptions, CancellationToken, Task<ZabbixBatchIds?>> change)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(change);
        if (ids.Count == 0) return [];
        // A run the Stop policy ended sends nothing more, in this call or in a later round of the same pipeline: the
        // objects are each named as not sent, as the SDK names the batches it did not start.
        if (BatchStopped)
        {
            WriteNotSent(ids);
            return [];
        }
        ZabbixBatchOptions options = BatchOptions(batchSize, throttleLimit, failurePolicy);
        if (!TryRun(cancellationToken => change(ids, options, cancellationToken), out ZabbixBatchIds? outcome, ids.ToArray()))
        {
            BatchStopped = options.FailurePolicy == ZabbixBatchFailurePolicy.Stop;
            return [];
        }
        if (outcome is null) return ids;
        // One record per failed call, naming the objects it carried, in input order.
        foreach (IGrouping<Exception, ulong> refused in outcome.Failures.GroupBy(pair => pair.Value, pair => pair.Key, ReferenceEqualityComparer.Instance as IEqualityComparer<Exception>))
        {
            ulong[] targets = [.. refused];
            WriteError(ZabbixErrors.From(refused.Key, targets.Length == 1 ? targets[0] : targets));
        }
        if (options.FailurePolicy == ZabbixBatchFailurePolicy.Stop && outcome.Failures.Count > 0) BatchStopped = true;
        if (outcome.NotSent.Count > 0) WriteNotSent(outcome.NotSent);
        return outcome.Succeeded;
    }

    /// <summary>
    /// The SDK's batch options for a command's <c>-BatchSize</c>, <c>-ThrottleLimit</c> and <c>-FailurePolicy</c>: the
    /// policy given, else from the error preference (<c>Stop</c> under <c>-ErrorAction Stop</c>, else <c>Bisect</c>).
    /// </summary>
    /// <param name="batchSize">The most objects a call; <see langword="null"/> for one call of every object.</param>
    /// <param name="throttleLimit">The most calls in flight at once.</param>
    /// <param name="failurePolicy">The policy <c>-FailurePolicy</c> names; <see langword="null"/> to take it from the error preference.</param>
    private protected ZabbixBatchOptions BatchOptions(int? batchSize, int throttleLimit, ZabbixBatchFailurePolicy? failurePolicy)
        => new() { BatchSize = batchSize, MaxDegreeOfParallelism = Math.Max(1, throttleLimit), FailurePolicy = failurePolicy ?? (StopsOnError() ? ZabbixBatchFailurePolicy.Stop : ZabbixBatchFailurePolicy.Bisect) };

    // The dynamic parameters this invocation was given (DynamicParameters), read back by name.
    private RuntimeDefinedParameterDictionary? _dynamic;

    /// <summary>
    /// The dynamic parameters the parameters already bound add (<see cref="IDynamicParameters.GetDynamicParameters"/> of
    /// a derived command): a parameter that only means something beside another one exists only then, as the cmdlet
    /// guidelines describe (<c>-ThrottleLimit</c> beside <c>-BatchSize</c>, <c>-Clear</c> beside <c>-UnlinkTemplate</c>).
    /// The engine calls it before any pipeline input, so a trigger is a command-line parameter, never a piped one.
    /// </summary>
    /// <returns>The parameters, or <see langword="null"/> when there are none.</returns>
    private protected object? DynamicParameters()
    {
        var dynamic = new RuntimeDefinedParameterDictionary();
        AddDynamicParameters(dynamic);
        _dynamic = dynamic;
        return dynamic.Count == 0 ? null : dynamic;
    }

    /// <summary>Adds the dynamic parameters the parameters already bound call for. The base adds none.</summary>
    /// <param name="dynamic">The parameters to add to.</param>
    private protected virtual void AddDynamicParameters(RuntimeDefinedParameterDictionary dynamic)
    {
    }

    /// <summary>A dynamic parameter of <paramref name="type"/>, in every parameter set, with <paramref name="attributes"/>.</summary>
    /// <param name="name">The parameter's name.</param>
    /// <param name="type">Its type.</param>
    /// <param name="attributes">Its validation attributes, after <see cref="ParameterAttribute"/>.</param>
    private protected static RuntimeDefinedParameter DynamicParameter(string name, Type type, params Attribute[] attributes)
        => new(name, type, [new ParameterAttribute(), .. attributes]);

    /// <summary>The value a dynamic parameter was given; <see langword="null"/> when it was not added or not given.</summary>
    /// <param name="name">The parameter's name.</param>
    private protected object? DynamicValue(string name)
        => _dynamic is not null && _dynamic.TryGetValue(name, out RuntimeDefinedParameter? parameter) && parameter.IsSet ? parameter.Value : null;

    /// <summary>
    /// Whether a batch the server refused under <see cref="ZabbixBatchFailurePolicy.Stop"/> ended this command's run:
    /// <see cref="ChangeInBatches"/> then sends nothing more, and names each object it is given as not sent.
    /// </summary>
    private protected bool BatchStopped { get; set; }

    /// <summary>
    /// Writes the one error record that names the objects a run ended by <see cref="ZabbixBatchFailurePolicy.Stop"/> did not
    /// send (<c>ZabbixBatchNotSent</c>, <see cref="ErrorCategory.OperationStopped"/>): nothing was asked of the server for
    /// them, so a script can send exactly those again.
    /// </summary>
    /// <param name="ids">The objects not sent.</param>
    private protected void WriteNotSent(IReadOnlyList<ulong> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0) return;
        WriteNotSent(string.Join(", ", ids), ids.Count, ids.Count == 1 ? ids[0] : ids.ToArray());
    }

    /// <summary>The <c>ZabbixBatchNotSent</c> record for objects not yet created, named as the confirmation named them (<c>host 'web-01'</c>).</summary>
    /// <param name="targets">The objects not sent.</param>
    private protected void WriteNotSent(IReadOnlyList<string> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Count == 0) return;
        WriteNotSent(string.Join(", ", targets), targets.Count, targets.Count == 1 ? targets[0] : targets.ToArray());
    }

    private void WriteNotSent(string named, int count, object target)
    {
        var stopped = new InvalidOperationException(
            $"{count} object(s) not sent ({named}): an earlier batch was refused and the failure policy is Stop");
        WriteError(new ErrorRecord(stopped, "ZabbixBatchNotSent", ErrorCategory.OperationStopped, target));
    }

    /// <summary>
    /// What a run of the SDK's batches that had a failure came to, by object id: the objects changed, and each that failed with
    /// the failure of the call that carried it. Read from <see cref="ZabbixBatchException{TItem}"/>, whose items are an id type
    /// or a request.
    /// </summary>
    /// <param name="Succeeded">The ids changed, in input order.</param>
    /// <param name="Failures">Each id that failed, with its call's failure, in input order.</param>
    /// <param name="NotSent">The ids of the batches a <see cref="ZabbixBatchFailurePolicy.Stop"/> run did not start, in input order.</param>
    private protected sealed record ZabbixBatchIds(IReadOnlyList<ulong> Succeeded, IReadOnlyList<KeyValuePair<ulong, Exception>> Failures, IReadOnlyList<ulong> NotSent)
    {
        /// <summary>Runs <paramref name="call"/>; <see langword="null"/> when every object changed, else what its batch exception says.</summary>
        /// <typeparam name="TItem">What the SDK call took a list of.</typeparam>
        /// <param name="call">The SDK call.</param>
        /// <param name="idOf">The id of one of its objects.</param>
        /// <returns>The outcome, or <see langword="null"/>.</returns>
        public static async Task<ZabbixBatchIds?> OfAsync<TItem>(Task call, Func<TItem, ulong> idOf)
        {
            ArgumentNullException.ThrowIfNull(call);
            ArgumentNullException.ThrowIfNull(idOf);
            try
            {
                await call.ConfigureAwait(false);
                return null;
            }
            catch (ZabbixBatchException<TItem> failure)
            {
                return new([.. failure.Succeeded.Select(idOf)], [.. failure.Failures.Select(pair => new KeyValuePair<ulong, Exception>(idOf(pair.Key), pair.Value))], [.. failure.NotSent.Select(idOf)]);
            }
        }
    }

    // Whether the error preference is Stop (the parameter, else $ErrorActionPreference): the run stops at the first
    // refused batch, as the record it writes then stops the command; anything else goes on to the next object.
    private bool StopsOnError()
    {
        object? preference = MyInvocation.BoundParameters.TryGetValue("ErrorAction", out object? bound) ? bound : GetVariableValue("ErrorActionPreference");
        if (preference is PSObject wrapped) preference = wrapped.BaseObject;
        return preference switch
        {
            ActionPreference action => action == ActionPreference.Stop,
            string text => string.Equals(text, nameof(ActionPreference.Stop), StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    /// <summary>
    /// Writes the error of a <c>New-</c> whose call after <c>.create</c> answered failed (the read-back, or what the
    /// command adds to it): the objects exist, so the record names them, its target their ids and its message saying they
    /// were created, and keeps the failure's own id and category. An exception filter inside the operation: it answers
    /// <see langword="false"/> for a stop, which stays a stop.
    /// </summary>
    /// <param name="failure">What failed after the create.</param>
    /// <param name="target">The created object as the confirmation named it (<c>host 'web-01'</c>).</param>
    /// <param name="ids">The ids <c>.create</c> answered.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    private protected static bool CreatedThenFailed(Exception failure, string target, IReadOnlyList<ulong> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(ids);
        if (failure is OperationCanceledException && cancellationToken.IsCancellationRequested) return false;
        ErrorRecord record = ZabbixErrors.From(failure, ids.Count == 1 ? ids[0] : ids.ToArray());
        record.ErrorDetails = new ErrorDetails($"{target} was created ({string.Join(", ", ids)}), but the command failed after that: {failure.Message}");
        ZabbixPipeline.Current?.Post(new ErrorWrite(record));
        return true;
    }

    private async Task<(IReadOnlyList<(ulong Id, string Target)> Resolved, IReadOnlyList<ErrorRecord> Failures)> ResolveCoreAsync<TEntity>(IReadOnlyList<ZabbixReference<TEntity>> references, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(references);
        var failures = new List<ErrorRecord>();
        // A name is matched exactly, as Zabbix stores it (the shape selects it with filter, as a Get- -Name and the SDK's
        // tree do): 'web01' does not name WEB01, and two objects of one name are two matches, so the name is ambiguous,
        // never one of them picked.
        string[] names = [.. references.Where(reference => reference.Id is null).Select(reference => reference.Name!).Distinct(StringComparer.Ordinal)];
        Dictionary<string, List<ulong>> found = new(StringComparer.Ordinal);
        ZabbixEntityShape<TEntity> shape = ShapeOf<TEntity>();
        if (names.Length > 0)
        {
            foreach (TEntity entity in await shape.SelectByNameAsync(ZabbixClient, names, cancellationToken).ConfigureAwait(false))
            {
                if (shape.NameOf(entity) is { } name && shape.IdOf(entity) is { } id)
                {
                    if (!found.TryGetValue(name, out List<ulong>? ids)) found[name] = ids = [];
                    if (!ids.Contains(id)) ids.Add(id);
                }
            }
        }

        var resolved = new List<(ulong Id, string Target)>(references.Count);
        string Target(ulong id, string? name) => name is null ? $"{shape.Api} {id}" : $"{shape.Api} '{name}' ({id})";
        foreach (ZabbixReference<TEntity> reference in references)
        {
            if (reference.Id is { } id)
            {
                resolved.Add((id, Target(id, reference.Name)));
            }
            else if (found.TryGetValue(reference.Name!, out List<ulong>? ids) && ids.Count == 1)
            {
                resolved.Add((ids[0], Target(ids[0], reference.Name)));
            }
            else if (ids is { Count: > 1 })
            {
                // The type ResolveFieldAsync throws for the same refusal, so ZabbixReferenceAmbiguous is one exception.
                var ambiguous = new ZabbixParameterException("ZabbixReferenceAmbiguous",
                    $"{ids.Count} {shape.Noun} objects on {Connected.Name} are named '{reference.Name}' ({string.Join(", ", ids)}): give the id or the object", innerException: null);
                failures.Add(new ErrorRecord(ambiguous, "ZabbixReferenceAmbiguous", ErrorCategory.InvalidArgument, reference.Name));
            }
            else
            {
                var missing = new ItemNotFoundException($"no {shape.Noun} is named '{reference.Name}' on {Connected.Name}");
                failures.Add(new ErrorRecord(missing, "ZabbixReferenceNotFound", ErrorCategory.ObjectNotFound, reference.Name));
            }
        }
        return (resolved, failures);
    }

    /// <summary>
    /// The server's trapper, as an ordered list of nodes (one HA cluster, tried in turn on failover):
    /// <paramref name="given"/>, else the connection's (<c>Connect-ZbxServer -Trapper</c>), else the active HA node's
    /// address and port from <c>hanode.get</c> — the frontend's own rule (<c>ZBase.php</c>: <c>$ZBX_SERVER</c>, else
    /// the node whose status is active). Never the API's host with a guessed port. Call it inside an operation.
    /// </summary>
    /// <param name="given">The command's <c>-Server</c>, if any.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <returns>The nodes to try, in order; never empty.</returns>
    /// <exception cref="InvalidOperationException">No trapper is known and the API names no active node.</exception>
    private protected async Task<IReadOnlyList<DnsEndPoint>> ResolveTrapperAsync(IReadOnlyList<DnsEndPoint>? given, CancellationToken cancellationToken)
    {
        if (given is { Count: > 0 }) return given;
        if (Connected.Trapper is { Count: > 0 } configured) return configured;
        if (await ZabbixClient.GetTrapperNodesAsync(cancellationToken).ConfigureAwait(false) is { Count: > 0 } nodes) return nodes;
        throw new InvalidOperationException(
            $"The trapper of {Connected.Name} is not known and hanode.get names no active node: pass -Server host:port, or Connect-ZbxServer -Trapper host:port.");
    }

    private ZabbixConnection NotConnected()
    {
        // With servers still connected (the current one was disconnected), none becomes current by itself: a command meant
        // for one server must not reach another. The message names them.
        string connected = string.Join(", ", ZabbixContext.Servers.Keys.Order(StringComparer.OrdinalIgnoreCase));
        ThrowTerminatingError(new ErrorRecord(
            new InvalidOperationException(connected.Length == 0
                ? "not connected to a Zabbix server: run Connect-ZbxServer first, or pass -Connection"
                : $"no server is current: run Set-ZbxContext with one of the connected servers ({connected}), or pass -Connection"),
            "ZabbixNotConnected", ErrorCategory.ConnectionError, null));
        return null!;
    }
}
