// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// A call over several objects, split as <see cref="ZabbixBatchOptions"/> says: every generated list call and every
/// query action runs through here, so one rule covers them all.
/// </summary>
internal static class ZabbixBatches
{
    /// <summary>
    /// Sends <paramref name="items"/> in batches, at most <see cref="ZabbixBatchOptions.MaxDegreeOfParallelism"/> at once,
    /// and gathers what each answered. A call is one transaction, so a batch the server refuses changed nothing; the
    /// <see cref="ZabbixBatchOptions.FailurePolicy"/> says which parts of it to send again, and whether batches not yet
    /// started still run.
    /// </summary>
    /// <typeparam name="TItem">What the call takes a list of.</typeparam>
    /// <typeparam name="TAnswer">What the call answers a list of: an id type, or <see cref="ulong"/>.</typeparam>
    /// <param name="method">The API method, for the exception.</param>
    /// <param name="items">The objects, in the order to send them.</param>
    /// <param name="options">
    /// The split; <see langword="null"/>, or no <see cref="ZabbixBatchOptions.BatchSize"/> with the
    /// <see cref="ZabbixBatchFailurePolicy.Stop"/> policy, sends them in one call, whose failure is thrown as it is.
    /// </param>
    /// <param name="send">Sends one batch.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>Every call's answer, in the order of the objects.</returns>
    /// <exception cref="ZabbixBatchException{TItem}">A batch, or a part the policy sent again, failed.</exception>
    /// <exception cref="ZabbixBatchCanceledException{TItem}">The caller cancelled a run that was split.</exception>
    public static async Task<IReadOnlyList<TAnswer>> RunAsync<TItem, TAnswer>(string method, IReadOnlyList<TItem> items, ZabbixBatchOptions? options,
        Func<IReadOnlyList<TItem>, CancellationToken, Task<IReadOnlyList<TAnswer>>> send, CancellationToken cancellationToken)
    {
        ZabbixBatchFailurePolicy policy = options?.FailurePolicy ?? ZabbixBatchFailurePolicy.Stop;
        if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(options), policy, "FailurePolicy must be Stop, Continue, Bisect or RetryIndividually.");
        if (options is null || (options.BatchSize is null && policy == ZabbixBatchFailurePolicy.Stop) || items.Count == 0)
        {
            if (options?.Progress is not { } progress || items.Count == 0) return await send(items, cancellationToken).ConfigureAwait(false);
            try
            {
                IReadOnlyList<TAnswer> answer = await send(items, cancellationToken).ConfigureAwait(false);
                progress.Record(items.Count, null);
                return answer;
            }
            catch (Exception failure)
            {
                progress.Record(items.Count, failure);
                throw;
            }
        }
        if (options.BatchSize < 1) throw new ArgumentOutOfRangeException(nameof(options), options.BatchSize, "BatchSize must be at least 1; leave it unset to send the objects at once.");
        if (options.MaxDegreeOfParallelism < 1) throw new ArgumentOutOfRangeException(nameof(options), options.MaxDegreeOfParallelism, "MaxDegreeOfParallelism must be at least 1.");
        TItem[][] batches = [.. items.Chunk(options.BatchSize ?? items.Count)];
        var outcomes = new List<Part<TItem, TAnswer>>?[batches.Length];
        int failed = 0;
        int stopped = 0;
        // A failure the policy doesn't go on after stops new batches; a batch in flight finishes, so its outcome is known.
        // The loop's own token is the caller's alone: a stop is a skip, never a cancellation of a call already sent.
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, batches.Length), new ParallelOptions { MaxDegreeOfParallelism = options.MaxDegreeOfParallelism, CancellationToken = cancellationToken },
                async (index, token) =>
                {
                    if (Volatile.Read(ref stopped) > 0) return;
                    // Kept from the start: a cancelled batch still accounts for each of its objects (SendAsync).
                    var parts = new List<Part<TItem, TAnswer>>();
                    outcomes[index] = parts;
                    bool goesOn = await SendAsync(batches[index], policy, send, parts, options.Progress, token).ConfigureAwait(false);
                    if (parts.Exists(part => part.Failure is not null)) Interlocked.Increment(ref failed);
                    if (!goesOn) Interlocked.Increment(ref stopped);
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException canceled) when (cancellationToken.IsCancellationRequested)
        {
            // The batches answered are separate calls the server has carried out: the cancellation names them, as a failed
            // run does, instead of leaving the caller to read the server back. The loop has ended, so no batch still writes.
            Sorted<TItem> came = Sort(batches, outcomes);
            throw new ZabbixBatchCanceledException<TItem>(
                $"{method} in batches was cancelled: {came.Succeeded.Count} succeeded, {came.Failures.Count} failed, {came.Unconfirmed.Count} not confirmed, {came.NotSent.Count} not sent.",
                method, came.Succeeded, came.Failures, came.Unconfirmed, came.NotSent, came.Answered, canceled, cancellationToken);
        }
        if (failed == 0) return [.. outcomes.OfType<List<Part<TItem, TAnswer>>>().SelectMany(parts => parts).SelectMany(part => part.Answer ?? [])];
        Sorted<TItem> run = Sort(batches, outcomes);
        throw new ZabbixBatchException<TItem>($"{method} in batches: {run.Succeeded.Count} succeeded, {run.Failures.Count} failed, {run.NotSent.Count} not sent.", method, run.Succeeded, run.Failures, run.NotSent, run.Answered);
    }

    // What a run's batches came to, in the order of the objects. A batch that never started was not sent; one that
    // started has a part for each of its objects, which says what became of it (Part).
    private static Sorted<TItem> Sort<TItem, TAnswer>(TItem[][] batches, List<Part<TItem, TAnswer>>?[] outcomes)
    {
        var sorted = new Sorted<TItem>([], [], [], [], []);
        for (int i = 0; i < batches.Length; i++)
        {
            if (outcomes[i] is not { } parts)
            {
                sorted.NotSent.AddRange(batches[i]);
                continue;
            }
            foreach (Part<TItem, TAnswer> part in parts)
            {
                if (part.Answer is { } answer)
                {
                    sorted.Succeeded.AddRange(part.Items);
                    sorted.Answered.AddRange(answer.Select(Number));
                }
                else if (part.Failure is { } failure)
                {
                    sorted.Failures.AddRange(part.Items.Select(item => new KeyValuePair<TItem, Exception>(item, failure)));
                }
                else
                {
                    (part.InFlight ? sorted.Unconfirmed : sorted.NotSent).AddRange(part.Items);
                }
            }
        }
        return sorted;
    }

    private sealed record Sorted<TItem>(List<TItem> Succeeded, List<KeyValuePair<TItem, Exception>> Failures, List<TItem> Unconfirmed, List<TItem> NotSent, List<ulong> Answered);

    // One batch, or a part of one the policy sends again: its call and, when the server refuses it, the parts the policy
    // picks, each the same way, in order. False when the policy starts no more batches after a failure in it.
    //
    // Whatever ends it, the parts it added hold each of its objects once, in order, so a run the caller cancels says
    // exactly how far it got: only the call the cancellation interrupted is unconfirmed. A refused call is a transaction
    // that changed nothing, so the objects of a refused batch that weren't sent again in a call of their own are not
    // unconfirmed: the one the refusal is about failed, and the parts whose turn never came were not sent.
    private static async Task<bool> SendAsync<TItem, TAnswer>(TItem[] items, ZabbixBatchFailurePolicy policy,
        Func<IReadOnlyList<TItem>, CancellationToken, Task<IReadOnlyList<TAnswer>>> send, List<Part<TItem, TAnswer>> parts, ZabbixBatchProgress? progress, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            parts.Add(new(items, null, null, InFlight: false));
            cancellationToken.ThrowIfCancellationRequested();
        }
        Exception failure;
        try
        {
            parts.Add(new(items, await send(items, cancellationToken).ConfigureAwait(false), null, InFlight: false));
            progress?.Record(items.Length, null);
            return true;
        }
        catch (Exception refused) when (!(refused is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            failure = refused;
        }
        catch (OperationCanceledException canceledCall)
        {
            progress?.Record(items.Length, canceledCall);
            parts.Add(new(items, null, null, InFlight: true));              // the server may have carried the call out
            throw;
        }
        bool goesOn = policy != ZabbixBatchFailurePolicy.Stop;
        int next = 0;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? canceled = null;
        foreach (Range retry in Retries(policy, items.Length, failure))
        {
            (int start, int length) = retry.GetOffsetAndLength(items.Length);
            if (start > next)
            {
                parts.Add(new(items[next..start], null, failure, InFlight: false));
                progress?.Record(start - next, failure);
            }
            next = start + length;
            if (canceled is not null)
            {
                parts.Add(new(items[start..next], null, null, InFlight: false));
                continue;
            }
            try
            {
                goesOn &= await SendAsync(items[start..next], policy, send, parts, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested)
            {
                canceled = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(stopped);   // the rest is still accounted for
            }
        }
        if (next < items.Length)
        {
            parts.Add(new(items[next..], null, failure, InFlight: false));
            progress?.Record(items.Length - next, failure);
        }
        canceled?.Throw();
        return goesOn;
    }

    // The parts of a refused batch of count objects the policy sends again, in order and apart, each smaller than the
    // batch; an object in none of them fails with the batch's failure.
    private static Range[] Retries(ZabbixBatchFailurePolicy policy, int count, Exception failure)
    {
        if (policy is ZabbixBatchFailurePolicy.Stop or ZabbixBatchFailurePolicy.Continue || count == 1 || !RefusedForContent(failure)) return [];
        if (RefusedIndex(failure, count) is { } index)
        {
            return [.. new[] { new Range(0, index), new Range(index + 1, count) }.Where(part => part.End.Value > part.Start.Value)];
        }
        return policy == ZabbixBatchFailurePolicy.Bisect
            ? [new Range(0, count / 2), new Range(count / 2, count)]
            : [.. Enumerable.Range(0, count).Select(i => new Range(i, i + 1))];
    }

    // A refusal of what the call carried, which a smaller call tells apart; a refusal of the caller (the token, the role, a
    // missing method) or a transport failure would fail every part the same way, and a call the transport lost may have
    // been carried out, so neither is sent again.
    private static bool RefusedForContent(Exception failure) =>
        failure is ZabbixApiException { Kind: ZabbixApiErrorKind.PermissionOrNotFound or ZabbixApiErrorKind.Validation or ZabbixApiErrorKind.Database };

    // The position, from 0, of the object the server's validator named (Invalid parameter "/3/name" is 2) when the call's
    // parameters were the list of objects; null when it named none.
    private static int? RefusedIndex(Exception failure, int count)
    {
        if (failure is not ZabbixApiException { Kind: ZabbixApiErrorKind.Validation, ParameterPath: ['/', .. string path] }) return null;
        int end = path.IndexOf('/', StringComparison.Ordinal);
        string number = end < 0 ? path : path[..end];
        return int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int position) && position >= 1 && position <= count
            ? position - 1
            : null;
    }

    // Some of a batch's objects and what became of them: their call's answer, or the failure of the call that refused them;
    // with neither, the caller's cancellation cut their call (in flight) or came before it was sent.
    private sealed record Part<TItem, TAnswer>(TItem[] Items, IReadOnlyList<TAnswer>? Answer, Exception? Failure, bool InFlight);

    private static ulong Number<TAnswer>(TAnswer answer) => answer switch
    {
        IZabbixId id => id.Value,
        ulong value => value,
        _ => 0,
    };
}
