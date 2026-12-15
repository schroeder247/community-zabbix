// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// A call over several objects, split as <see cref="ZabbixBatchOptions"/> says: every generated list call and every
/// query action runs through here, so one rule covers them all.
/// </summary>
internal static class ZabbixBatches
{
    /// <summary>Sends <paramref name="items"/> in batches, at most <see cref="ZabbixBatchOptions.MaxDegreeOfParallelism"/> at once, and gathers what each answered.</summary>
    /// <typeparam name="TItem">What the call takes a list of.</typeparam>
    /// <typeparam name="TAnswer">What the call answers a list of: an id type, or <see cref="ulong"/>.</typeparam>
    /// <param name="method">The API method, for the exception.</param>
    /// <param name="items">The objects, in the order to send them.</param>
    /// <param name="options">The split; <see langword="null"/> or no <see cref="ZabbixBatchOptions.BatchSize"/> sends them in one call, whose failure is thrown as it is.</param>
    /// <param name="send">Sends one batch.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>Every batch's answer, in the order of the batches.</returns>
    /// <exception cref="ZabbixBatchException{TItem}">A batch failed.</exception>
    public static async Task<IReadOnlyList<TAnswer>> RunAsync<TItem, TAnswer>(string method, IReadOnlyList<TItem> items, ZabbixBatchOptions? options,
        Func<IReadOnlyList<TItem>, CancellationToken, Task<IReadOnlyList<TAnswer>>> send, CancellationToken cancellationToken)
    {
        if (options?.BatchSize is not { } size) return await send(items, cancellationToken).ConfigureAwait(false);
        if (size < 1) throw new ArgumentOutOfRangeException(nameof(options), size, "BatchSize must be at least 1; leave it unset to send the objects at once.");
        if (options.MaxDegreeOfParallelism < 1) throw new ArgumentOutOfRangeException(nameof(options), options.MaxDegreeOfParallelism, "MaxDegreeOfParallelism must be at least 1.");
        TItem[][] batches = [.. items.Chunk(size)];
        var answers = new IReadOnlyList<TAnswer>?[batches.Length];
        var failures = new Exception?[batches.Length];
        int failed = 0;
        // A failure stops new batches unless the options continue; a batch in flight finishes, so its outcome is known.
        // The loop's own token is the caller's alone: a stop is a skip, never a cancellation of a call already sent.
        await Parallel.ForEachAsync(Enumerable.Range(0, batches.Length), new ParallelOptions { MaxDegreeOfParallelism = options.MaxDegreeOfParallelism, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                if (!options.ContinueOnError && Volatile.Read(ref failed) > 0) return;
                try
                {
                    answers[index] = await send(batches[index], token).ConfigureAwait(false);
                }
                catch (Exception failure) when (!(failure is OperationCanceledException && token.IsCancellationRequested))
                {
                    failures[index] = failure;
                    Interlocked.Increment(ref failed);
                }
            }).ConfigureAwait(false);
        if (failed == 0) return [.. answers.OfType<IReadOnlyList<TAnswer>>().SelectMany(answer => answer)];
        var succeeded = new List<TItem>();
        var refused = new List<TItem>();
        var notSent = new List<TItem>();
        var answered = new List<ulong>();
        for (int i = 0; i < batches.Length; i++)
        {
            if (answers[i] is { } answer)
            {
                succeeded.AddRange(batches[i]);
                answered.AddRange(answer.Select(Number));
            }
            else if (failures[i] is not null) refused.AddRange(batches[i]);
            else notSent.AddRange(batches[i]);
        }
        throw new ZabbixBatchException<TItem>($"{method} in batches: {succeeded.Count} succeeded, {refused.Count} failed, {notSent.Count} not sent.", method, succeeded, refused, notSent, answered, [.. failures.OfType<Exception>()]);
    }

    private static ulong Number<TAnswer>(TAnswer answer) => answer switch
    {
        IZabbixId id => id.Value,
        ulong value => value,
        _ => 0,
    };
}
