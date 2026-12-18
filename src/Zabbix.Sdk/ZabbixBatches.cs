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
    public static async Task<IReadOnlyList<TAnswer>> RunAsync<TItem, TAnswer>(string method, IReadOnlyList<TItem> items, ZabbixBatchOptions? options,
        Func<IReadOnlyList<TItem>, CancellationToken, Task<IReadOnlyList<TAnswer>>> send, CancellationToken cancellationToken)
    {
        ZabbixBatchFailurePolicy policy = options?.FailurePolicy ?? ZabbixBatchFailurePolicy.Stop;
        if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(options), policy, "FailurePolicy must be Stop, Continue, Bisect or RetryIndividually.");
        if (options is null || (options.BatchSize is null && policy == ZabbixBatchFailurePolicy.Stop) || items.Count == 0)
        {
            return await send(items, cancellationToken).ConfigureAwait(false);
        }
        if (options.BatchSize < 1) throw new ArgumentOutOfRangeException(nameof(options), options.BatchSize, "BatchSize must be at least 1; leave it unset to send the objects at once.");
        if (options.MaxDegreeOfParallelism < 1) throw new ArgumentOutOfRangeException(nameof(options), options.MaxDegreeOfParallelism, "MaxDegreeOfParallelism must be at least 1.");
        TItem[][] batches = [.. items.Chunk(options.BatchSize ?? items.Count)];
        var outcomes = new List<Part<TItem, TAnswer>>?[batches.Length];
        int failed = 0;
        int stopped = 0;
        // A failure the policy doesn't go on after stops new batches; a batch in flight finishes, so its outcome is known.
        // The loop's own token is the caller's alone: a stop is a skip, never a cancellation of a call already sent.
        await Parallel.ForEachAsync(Enumerable.Range(0, batches.Length), new ParallelOptions { MaxDegreeOfParallelism = options.MaxDegreeOfParallelism, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                if (Volatile.Read(ref stopped) > 0) return;
                var parts = new List<Part<TItem, TAnswer>>();
                bool goesOn = await SendAsync(batches[index], policy, send, parts, token).ConfigureAwait(false);
                if (parts.Exists(part => part.Failure is not null)) Interlocked.Increment(ref failed);
                if (!goesOn) Interlocked.Increment(ref stopped);
                outcomes[index] = parts;
            }).ConfigureAwait(false);
        if (failed == 0) return [.. outcomes.OfType<List<Part<TItem, TAnswer>>>().SelectMany(parts => parts).SelectMany(part => part.Answer ?? [])];
        var succeeded = new List<TItem>();
        var failures = new List<KeyValuePair<TItem, Exception>>();
        var notSent = new List<TItem>();
        var answered = new List<ulong>();
        for (int i = 0; i < batches.Length; i++)
        {
            if (outcomes[i] is not { } parts)
            {
                notSent.AddRange(batches[i]);
                continue;
            }
            foreach (Part<TItem, TAnswer> part in parts)
            {
                if (part.Answer is { } answer)
                {
                    succeeded.AddRange(part.Items);
                    answered.AddRange(answer.Select(Number));
                }
                else if (part.Failure is { } failure)
                {
                    failures.AddRange(part.Items.Select(item => new KeyValuePair<TItem, Exception>(item, failure)));
                }
            }
        }
        throw new ZabbixBatchException<TItem>($"{method} in batches: {succeeded.Count} succeeded, {failures.Count} failed, {notSent.Count} not sent.", method, succeeded, failures, notSent, answered);
    }

    // One batch, or a part of one the policy sends again: its call and, when the server refuses it, the parts the policy
    // picks, each the same way, in order. False when the policy starts no more batches after a failure in it.
    private static async Task<bool> SendAsync<TItem, TAnswer>(TItem[] items, ZabbixBatchFailurePolicy policy,
        Func<IReadOnlyList<TItem>, CancellationToken, Task<IReadOnlyList<TAnswer>>> send, List<Part<TItem, TAnswer>> parts, CancellationToken cancellationToken)
    {
        Exception failure;
        try
        {
            parts.Add(new(items, await send(items, cancellationToken).ConfigureAwait(false), null));
            return true;
        }
        catch (Exception refused) when (!(refused is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            failure = refused;
        }
        bool goesOn = policy != ZabbixBatchFailurePolicy.Stop;
        int next = 0;
        foreach (Range retry in Retries(policy, items.Length, failure))
        {
            (int start, int length) = retry.GetOffsetAndLength(items.Length);
            if (start > next) parts.Add(new(items[next..start], null, failure));
            goesOn &= await SendAsync(items[start..(start + length)], policy, send, parts, cancellationToken).ConfigureAwait(false);
            next = start + length;
        }
        if (next < items.Length) parts.Add(new(items[next..], null, failure));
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

    // Some of a batch's objects and what their call came to: the answer, or the failure.
    private sealed record Part<TItem, TAnswer>(TItem[] Items, IReadOnlyList<TAnswer>? Answer, Exception? Failure);

    private static ulong Number<TAnswer>(TAnswer answer) => answer switch
    {
        IZabbixId id => id.Value,
        ulong value => value,
        _ => 0,
    };
}
