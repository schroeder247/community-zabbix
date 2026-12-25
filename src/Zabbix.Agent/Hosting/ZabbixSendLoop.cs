// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Reads a source (a store, a watcher, any <see cref="IAsyncEnumerable{T}"/>), cuts it into batches by size or by the
/// flush cadence, and delivers each batch in order, so the source is paced by the wire.
/// </summary>
/// <remarks>
/// <para>A delivery answers a batch with a <see cref="ZabbixSendOutcome"/>. <see cref="ZabbixSendOutcome.Delivered"/> and
/// <see cref="ZabbixSendOutcome.Rejected"/> end a batch; <see cref="ZabbixSendOutcome.Retried"/>,
/// <see cref="ZabbixSendOutcome.Held"/> and a handler that throws keep it and offer it again, each delivery an attempt of the
/// loop's resilience pipeline: the context's <see cref="ZabbixSendLoopContext.Resilience"/>'s
/// <see cref="ZabbixResilienceOptions.Upload"/>, from 0.5 to 5 seconds with exponential backoff and jitter, until delivered
/// (a throw is also logged, at Warning, event 3100). A batch the pipeline stops retrying, because a <c>ShouldHandle</c> or a
/// <c>MaxRetryAttempts</c> said so, is dropped and logged (event 3108). <see cref="ZabbixSendOutcome.Returned"/> and
/// <see cref="ZabbixSendOutcome.Abandoned"/> are what a stopping loop reports, so a delivery that answers with one is the
/// handler's defect, as a throw is. A cancellation the handler throws is the handler's failure (a client's own timeout), not
/// a stop: only the loop's own token stops it.</para>
/// <para>
/// A store is read through its acknowledged face: a batch is leased, and acknowledged once it has its final answer, so a
/// durable store keeps a batch in flight until the destination took it. Any other source is read as a stream.
/// </para>
/// <para>
/// Cancelling the token stops the loop waiting for values, not a delivery. <see cref="ZabbixSendOptions.DrainTimeout"/>
/// then bounds the drain; what is still undelivered is released back to a store, handed back to a source that is a
/// <see cref="ChannelWriter{T}"/> still taking writes, else counted and logged as abandoned (event 3106). Nothing taken is
/// dropped silently.
/// </para>
/// </remarks>
public static class ZabbixSendLoop
{
    /// <summary>Runs until <paramref name="source"/> ends, or until <paramref name="cancellationToken"/> stops it and the drain is over, with the default context.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="source">The values.</param>
    /// <param name="deliver">The destination.</param>
    /// <param name="cancellationToken">Stops waiting for values; the drain follows.</param>
    /// <returns>How many values were delivered or rejected: every value that reached a final answer.</returns>
    public static Task<long> RunAsync<T>(IAsyncEnumerable<T> source, Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixSendOutcome>> deliver, CancellationToken cancellationToken = default)
        => RunAsync(source, deliver, new ZabbixSendLoopContext(), cancellationToken);

    /// <summary>Runs until <paramref name="source"/> ends, or until <paramref name="cancellationToken"/> stops it and the drain is over.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="source">The values.</param>
    /// <param name="deliver">The destination.</param>
    /// <param name="context">Batching and retry, the clock, the logger and the progress the run reports to.</param>
    /// <param name="cancellationToken">Stops waiting for values; the drain follows.</param>
    /// <returns>How many values were delivered or rejected: every value that reached a final answer.</returns>
    /// <remarks>A source that faults ends the run with its exception, rethrown once everything it yielded before the fault has been delivered.</remarks>
    /// <exception cref="ArgumentException">The context's <see cref="ZabbixSendLoopContext.Resilience"/> can't be used: Polly refuses its <c>Upload</c>.</exception>
    public static Task<long> RunAsync<T>(IAsyncEnumerable<T> source, Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixSendOutcome>> deliver, ZabbixSendLoopContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(deliver);
        ArgumentNullException.ThrowIfNull(context);
        return RunAsync(source, ZabbixDelivery.Of(deliver), context, cancellationToken);
    }

    // The stream form for a destination of the SDK's own, whose answer also counts what the server did not take.
    internal static Task<long> RunAsync<T>(IAsyncEnumerable<T> source, Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixDelivery>> deliver, ZabbixSendLoopContext context, CancellationToken cancellationToken)
    {
        ZabbixSendOptions send = context.Send;
        var run = new Run<T>(deliver, PipelineOf(context), operationKey: null, context.Time, context.Logger, context.Progress);
        return RunAsync(new Batcher<T>(source, send.BatchSize, send.FlushInterval, context.Time, run), run, send.DrainTimeout, keeps: false, context.Time, cancellationToken, CancellationToken.None);
    }

    /// <summary>Runs over <paramref name="store"/>'s acknowledged face with the default context.</summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="store">The store.</param>
    /// <param name="deliver">The destination.</param>
    /// <param name="cancellationToken">Stops waiting for values; the drain follows.</param>
    /// <returns>How many values were delivered or rejected: every value that reached a final answer.</returns>
    public static Task<long> RunAsync<T>(ZabbixStore<T> store, Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixSendOutcome>> deliver, CancellationToken cancellationToken = default)
        => RunAsync(store, deliver, new ZabbixSendLoopContext(), cancellationToken);

    /// <summary>
    /// Runs over <paramref name="store"/>'s acknowledged face until the store is complete and empty, or until
    /// <paramref name="cancellationToken"/> stops it and the drain is over. Each batch is leased and acknowledged once it is
    /// delivered or rejected; a batch the drain window closes on is released back to the store, so a durable store leases
    /// it again, with the same sequences, in the next process.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="store">The store.</param>
    /// <param name="deliver">The destination.</param>
    /// <param name="context">Batching and retry, the clock, the logger and the progress the run reports to.</param>
    /// <param name="cancellationToken">Stops waiting for values; the drain follows.</param>
    /// <returns>How many values were delivered or rejected: every value that reached a final answer.</returns>
    /// <remarks>A lease wait that faults (the store completed with an error, a backend that cannot load) ends the run with its exception, once what was leased before it has been delivered.</remarks>
    /// <exception cref="ArgumentException">The context's <see cref="ZabbixSendLoopContext.Resilience"/> can't be used: Polly refuses its <c>Upload</c>.</exception>
    public static Task<long> RunAsync<T>(ZabbixStore<T> store, Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixSendOutcome>> deliver, ZabbixSendLoopContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(deliver);
        return RunAsync(store, ZabbixDelivery.Of(deliver), context, PipelineOf(context), operationKey: null, cancellationToken, CancellationToken.None);
    }

    /// <summary>
    /// The store form a host stops with, on the host's own pipeline: <paramref name="pipeline"/> is the component's
    /// <see cref="ZabbixConnectionRole.Upload"/> for this destination, and <paramref name="abandoning"/> closes the drain window
    /// at once (a disposal, or a host that gave up waiting).
    /// </summary>
    internal static Task<long> RunAsync<T>(ZabbixStore<T> store, Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixDelivery>> deliver, ZabbixSendLoopContext context, ResiliencePipeline pipeline,
        string? operationKey, CancellationToken cancellationToken, CancellationToken abandoning)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(deliver);
        ArgumentNullException.ThrowIfNull(context);
        ZabbixSendOptions send = context.Send;
        var run = new Run<T>(deliver, pipeline, operationKey, context.Time, context.Logger, context.Progress);
        return RunAsync(new LeaseBatcher<T>(store, send.BatchSize, send.FlushInterval, context.Time, run), run, send.DrainTimeout, keeps: store.IsDurable, context.Time, cancellationToken, abandoning);
    }

    // A loop run on its own builds its pipeline from its context, as a component builds its Upload; a setting Polly refuses is
    // the caller's argument.
    internal static ResiliencePipeline PipelineOf(ZabbixSendLoopContext context)
    {
        if (context.Resilience?.Upload is not { } upload)
            throw new ArgumentException("The context's Resilience must have an Upload: the loop retries a batch on it.", nameof(context));
        try
        {
            return ZabbixPipelineFactory.Build(upload, Gate, context.Time, "ZabbixSendLoop.Upload");
        }
        catch (ValidationException refused)
        {
            throw new ArgumentException($"The context's Resilience.Upload cannot be used: {ZabbixPipelineFactory.Refusal(upload) ?? refused.Message}", nameof(context), refused);
        }
    }

    /// <summary>
    /// What the Upload pipeline may retry, before a caller's <c>ShouldHandle</c> is asked: a delivery that answered
    /// <see cref="ZabbixSendOutcome.Retried"/> or <see cref="ZabbixSendOutcome.Held"/>, a failure of the exchange or a
    /// server's refusal for as long as it lasts, as upstream's sender retries, and a cancellation the handler raised itself
    /// (an <see cref="HttpClient"/>'s timeout). Any other throw is the handler's own defect (a value it cannot serialise, a
    /// bug): retrying it forever would send nothing else, so it is retried a few times and the batch is then rejected. The
    /// loop's own stop ends the attempts.
    /// </summary>
    internal static bool Gate(in RetryPredicateArguments<object> arguments) => arguments.Outcome.Exception switch
    {
        null => arguments.Outcome.Result is ZabbixSendOutcome.Retried or ZabbixSendOutcome.Held,
        OperationCanceledException when arguments.Context.CancellationToken.IsCancellationRequested => false,
        OperationCanceledException => true,
        { } failure when IsTransient(failure) => true,
        _ => arguments.AttemptNumber + 1 < MaxDefectAttempts,
    };

    private static async Task<long> RunAsync<T>(IBatches<T> batches, Run<T> run, TimeSpan window, bool keeps, TimeProvider time, CancellationToken cancellationToken, CancellationToken abandoning)
    {
        // Deliveries run on their own token: the stop does not interrupt one, it starts the drain window; abandoning closes it.
        using var delivering = new CancellationTokenSource(Timeout.InfiniteTimeSpan, time);
        // A source that keeps what isn't delivered for the next process (a durable store) waits in the window only for a
        // destination that answers: from a failure on, the stop is over. What a hybrid store has in memory is on disk only
        // after it, and a container's engine may kill the process before the window ends.
        if (keeps) run.Failed = () => { if (cancellationToken.IsCancellationRequested) delivering.Cancel(); };
        using CancellationTokenRegistration stop = cancellationToken.Register(() => delivering.CancelAfter(keeps && run.IsFailing ? TimeSpan.Zero : window));
        using CancellationTokenRegistration abandon = abandoning.Register(delivering.Cancel);

        long taken = 0;
        List<T>? inFlight = null;
        await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable disposing = batches.ConfigureAwait(false);
        try
        {
            while ((inFlight = await batches.NextAsync(cancellationToken).ConfigureAwait(false)) is not null)
            {
                taken += await run.DeliverAsync(inFlight, delivering.Token).ConfigureAwait(false);
                batches.Settled();
                inFlight = null;
            }
            batches.ThrowIfFaulted();
            return taken;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || delivering.IsCancellationRequested)
        {
            // Stopped (or abandoned before the stop): the drain below.
        }

        try
        {
            if (inFlight is not null)
            {
                taken += await run.DeliverAsync(inFlight, delivering.Token).ConfigureAwait(false);
                batches.Settled();
                inFlight = null;
            }
            while ((inFlight = await batches.NextReadyAsync(delivering.Token).ConfigureAwait(false)) is not null)
            {
                taken += await run.DeliverAsync(inFlight, delivering.Token).ConfigureAwait(false);
                batches.Settled();
                inFlight = null;
            }
        }
        catch (OperationCanceledException) when (delivering.IsCancellationRequested)
        {
            // The window closed.
        }
        if (inFlight is { Count: > 0 }) batches.Unsettled(inFlight);
        batches.ThrowIfFaulted();
        return taken;
    }

    /// <summary>What the loop reads batches from: a stream, or a store's acknowledged face.</summary>
    internal interface IBatches<T> : IAsyncDisposable
    {
        /// <summary>The next batch: full, or partial when the flush cadence ticks, or the rest at the end; <see langword="null"/> when nothing is left.</summary>
        ValueTask<List<T>?> NextAsync(CancellationToken cancellationToken);

        /// <summary>After a stop: the next batch of what is ready without waiting; <see langword="null"/> when nothing is.</summary>
        ValueTask<List<T>?> NextReadyAsync(CancellationToken window);

        /// <summary>The batch handed out last has its final answer.</summary>
        void Settled();

        /// <summary>The drain window closed on <paramref name="batch"/>, the batch handed out last.</summary>
        void Unsettled(List<T> batch);

        /// <summary>Rethrows the source's fault, once what it yielded before the fault has been handed out.</summary>
        void ThrowIfFaulted();
    }

    /// <summary>How many times a batch is tried when its handler throws something other than an exchange failure.</summary>
    internal const int MaxDefectAttempts = 3;

    /// <summary>
    /// A failure that is the destination's, not the handler's: worth retrying for as long as it lasts. A strategy an
    /// <c>AddResilience</c> added that refuses an attempt (an open circuit) is the destination's too.
    /// </summary>
    internal static bool IsTransient(Exception failure)
        => Protocol.ZabbixFrames.IsExchangeFailure(failure) || failure is ZabbixTrapperRefusedException or ZabbixServerRefusedException or System.Text.Json.JsonException or ExecutionRejectedException;

    // A failure the loop keeps a batch for: the destination's, or a cancellation the handler raised itself (a client's own
    // timeout), never the loop's own stop.
    private static bool IsKept(Exception failure, CancellationToken stopping)
        => IsTransient(failure) || (failure is OperationCanceledException && !stopping.IsCancellationRequested);

    /// <summary>One run's deliveries through its pipeline, and their reporting: what the loop does with a batch.</summary>
    internal sealed class Run<T> : IZabbixRetryObserver
    {
        private readonly Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixDelivery>> _deliver;
        private readonly ResiliencePipeline _pipeline;
        private readonly string? _operationKey;
        private readonly TimeProvider _time;
        private readonly ILogger _logger;
        private readonly IProgress<ZabbixSendProgress>? _progress;

        // DeliverAsync runs one batch at a time (RunAsync never starts the next before this one has a final answer), so
        // plain fields carry the batch's count and its attempts between DeliverAsync and OnRetry: the pipeline the
        // container shares calls this run's OnRetry through the execution's context.
        // The same for what the last attempt's answer counted as failed: the pipeline carries the verdict alone, which is
        // what its ShouldHandle reads.
        private int _batchSize;
        private int _failed;
        private int _attempts;
        private bool _heldLogged;
        private volatile bool _failing;

        /// <summary>Whether the last attempt wasn't taken, and the batch is to be tried again.</summary>
        public bool IsFailing => _failing;

        /// <summary>Called after an attempt that wasn't taken, before the wait for the next one.</summary>
        public Action? Failed { get; set; }

        public Run(Func<IReadOnlyList<T>, CancellationToken, ValueTask<ZabbixDelivery>> deliver, ResiliencePipeline pipeline, string? operationKey, TimeProvider time, ILogger logger, IProgress<ZabbixSendProgress>? progress)
        {
            _deliver = deliver;
            _pipeline = pipeline;
            _operationKey = operationKey;
            _time = time;
            _logger = logger;
            _progress = progress;
        }

        // A delivery answers with one of the four verdicts; Returned and Abandoned are what a stopping loop reports, never a
        // destination's answer, so a handler that gives one has a defect, as one that throws does.
        private static ZabbixSendOutcome Verdict(ZabbixSendOutcome outcome)
            => outcome is ZabbixSendOutcome.Delivered or ZabbixSendOutcome.Rejected or ZabbixSendOutcome.Retried or ZabbixSendOutcome.Held
                ? outcome
                : throw new InvalidOperationException($"A delivery answers Delivered, Rejected, Retried or Held; {outcome} is what a stopping send loop reports.");

        /// <returns>The batch's size, once it has a final answer.</returns>
        /// <exception cref="OperationCanceledException">The delivery token was cancelled: the batch has no answer.</exception>
        public async Task<int> DeliverAsync(List<T> batch, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();                        // the window closed: no new attempt
            _batchSize = batch.Count;
            _failed = 0;
            _attempts = 1;
            _heldLogged = false;
            ZabbixSendOutcome outcome;
            try
            {
                outcome = await ZabbixPipelineExecution.ExecuteAsync(_pipeline, _operationKey,
                    async token =>
                    {
                        ZabbixDelivery delivery = await _deliver(batch, token).ConfigureAwait(false);
                        _failed = delivery.Failed;
                        return Verdict(delivery.Outcome);
                    }, cancellationToken, observer: this).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;                                                                // the window closed: the batch has no answer
            }
            catch (Exception failure) when (IsKept(failure, cancellationToken))
            {
                // The pipeline stopped retrying a failure it would keep the batch for: a caller's ShouldHandle or
                // MaxRetryAttempts said so. Nothing keeps the batch from then on, so it is dropped, and said so. But a
                // window that closed is why it stopped, whatever the last attempt said: then the batch has no answer.
                cancellationToken.ThrowIfCancellationRequested();
                AgentLog.DeliveryGivenUp(_logger, batch.Count, _attempts, failure);
                Report(ZabbixSendOutcome.Rejected, batch.Count);
                return batch.Count;
            }
            catch (Exception defect) when (!(defect is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                AgentLog.DeliveryDefect(_logger, batch.Count, _attempts, defect);
                outcome = ZabbixSendOutcome.Rejected;
            }
            _failing = false;
            switch (outcome)
            {
                case ZabbixSendOutcome.Rejected:
                    AgentLog.DeliveryRejected(_logger, batch.Count);
                    Report(ZabbixSendOutcome.Rejected, batch.Count);
                    break;
                case ZabbixSendOutcome.Retried or ZabbixSendOutcome.Held:
                    cancellationToken.ThrowIfCancellationRequested();                 // as above: the window closed on the attempt
                    AgentLog.DeliveryGivenUp(_logger, batch.Count, _attempts, null);
                    Report(ZabbixSendOutcome.Rejected, batch.Count);
                    break;
                default:
                    _progress?.Report(new ZabbixSendProgress(ZabbixSendOutcome.Delivered, batch.Count, _time.GetUtcNow()) { FailedCount = Math.Clamp(_failed, 0, batch.Count) });
                    break;
            }
            return batch.Count;
        }

        /// <summary>The window closed on <paramref name="count"/> values a store took back: they stay in it, undelivered.</summary>
        public void Returned(int count)
        {
            AgentLog.DeliveryReturned(_logger, count);
            Report(ZabbixSendOutcome.Returned, count);
        }

        /// <summary>A late fault of a source's reader, released after the stop: logged, since nobody awaits it.</summary>
        public void ReleaseFaulted(Exception failure) => AgentLog.SourceReleaseFaulted(_logger, failure);

        /// <summary>The window closed on <paramref name="batch"/>: back to the source if it takes writes, else lost and counted.</summary>
        public void GiveBack(IAsyncEnumerable<T> source, List<T> batch)
        {
            int returned = 0;
            if (source is ChannelWriter<T> writer)
            {
                foreach (T item in batch)
                {
                    if (!writer.TryWrite(item)) break;
                    returned++;
                }
            }
            if (returned > 0) Returned(returned);
            if (batch.Count > returned) Abandoned(batch.Count - returned);
        }

        /// <summary>The window closed on <paramref name="count"/> values nothing will deliver: lost, and counted.</summary>
        public void Abandoned(int count)
        {
            AgentLog.DeliveryAbandoned(_logger, count);
            Report(ZabbixSendOutcome.Abandoned, count);
        }

        /// <inheritdoc/>
        public void OnRetry(in OnRetryArguments<object> arguments)
        {
            int count = _batchSize;
            _attempts = arguments.AttemptNumber + 2;
            if (arguments.Outcome.Exception is { } failure)
            {
                AgentLog.DeliveryFaulted(_logger, count, arguments.AttemptNumber + 1, failure);
                Report(ZabbixSendOutcome.Retried, count);
            }
            else if (arguments.Outcome.Result is ZabbixSendOutcome.Held)
            {
                if (!_heldLogged)
                {
                    AgentLog.DeliveryHeld(_logger, count);                          // once per batch: a pause, not a failure
                    _heldLogged = true;
                }
                Report(ZabbixSendOutcome.Held, count);
            }
            else
            {
                AgentLog.DeliveryRetrying(_logger, count, arguments.AttemptNumber + 1, arguments.RetryDelay.TotalSeconds);
                Report(ZabbixSendOutcome.Retried, count);
            }
            _failing = true;
            Failed?.Invoke();
        }

        private void Report(ZabbixSendOutcome outcome, int count) => _progress?.Report(new ZabbixSendProgress(outcome, count, _time.GetUtcNow()));
    }

    /// <summary>
    /// Batches by count or by cadence over one owned enumerator: the pending <c>MoveNextAsync</c> and the pending tick are
    /// both kept across calls, so nothing is re-issued. At stop the pending call is cancelled and awaited for the drain
    /// window, and a value it yields in that window is taken; the enumerator is disposed only once that call has
    /// completed, never under it (when it outlives the window, the disposal is a continuation of the call). A source that
    /// ignores the cancellation keeps its read past the window, and a value it yields then is not taken by this loop: it
    /// stays the source's. A source fault ends the stream after what came before it.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    internal sealed class Batcher<T> : IBatches<T>
    {
        // The enumerator is owned, not hidden behind await foreach: an async iterator (a channel's ReadAllAsync, any
        // yield source) throws NotSupportedException from DisposeAsync while a MoveNextAsync is pending, and the loop
        // races MoveNextAsync against the flush tick. Chunk is count-only and System.Linq.AsyncEnumerable has no
        // time-bounded buffer, so nothing in the BCL batches by cadence.
        // Not pooled: a handler is free to keep the IReadOnlyList<T> a delivery was given — reusing the backing List<T> once "delivered" would silently
        // rewrite it under a caller still holding it. One `new List<T>(size)` per flush is the batch's own, forever.
        private readonly CancellationTokenSource _reading = new();
        private readonly IAsyncEnumerable<T> _source;
        private readonly Run<T>? _run;
        private readonly IAsyncEnumerator<T> _items;
        private readonly PeriodicTimer _timer;
        private readonly int _size;
        private List<T> _batch;
        private Task<bool>? _move;
        private Task<bool>? _tick;
        private bool _ended;
        private ExceptionDispatchInfo? _fault;

        public Batcher(IAsyncEnumerable<T> source, int size, TimeSpan interval, TimeProvider time, Run<T>? run = null)
        {
            _source = source;
            _run = run;
            _items = source.GetAsyncEnumerator(_reading.Token);
            _timer = new PeriodicTimer(interval, time);
            _size = size;
            _batch = new List<T>(size);
        }

        /// <inheritdoc/>
        public void Settled()
        {
            // A stream's value left the source as it was read: nothing to tell it.
        }

        /// <inheritdoc/>
        public void Unsettled(List<T> batch) => _run?.GiveBack(_source, batch);

        /// <summary>Whether a <c>MoveNextAsync</c> is pending: the loop is waiting for the source (an observable for tests).</summary>
        public bool IsWaiting => _move is { IsCompleted: false };

        /// <summary>
        /// The next batch: full, or partial when the flush cadence ticks, or the rest when the source ends;
        /// <see langword="null"/> when nothing is left. Cancelling stops the wait and keeps the pending read for the drain.
        /// </summary>
        public async ValueTask<List<T>?> NextAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (!_ended)
            {
                if (_move is null)
                {
                    // The fast path: an item already there costs no task and no race with the clock.
                    ValueTask<bool> moving = _items.MoveNextAsync();
                    if (!moving.IsCompleted)
                    {
                        _move = moving.AsTask();
                        continue;
                    }
                    if (moving.IsCompletedSuccessfully) Take(await moving.ConfigureAwait(false));   // completed: no task, no suspension per value
                    else await AcceptAsync(moving.AsTask()).ConfigureAwait(false);
                }
                else
                {
                    _tick ??= _timer.WaitForNextTickAsync(CancellationToken.None).AsTask();
                    Task done = await Task.WhenAny(_move, _tick).WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (done == _tick)
                    {
                        Task<bool> tick = _tick;
                        _tick = null;
                        if (_batch.Count > 0 || !await tick.ConfigureAwait(false)) return Flush();   // a disposed timer ends the wait
                        continue;
                    }
                    Task<bool> move = _move;
                    _move = null;
                    await AcceptAsync(move).ConfigureAwait(false);
                }
                if (_batch.Count >= _size) return Flush();
            }
            return Flush();
        }

        /// <summary>
        /// After a stop: the next batch of what is already taken or ready without waiting, up to the batch size;
        /// <see langword="null"/> when nothing is. A pending read is cancelled and its outcome observed (for at most
        /// <paramref name="window"/>). A read that had already been answered when it was cancelled yields its value (a
        /// channel's wake-up is on its way when the stop comes), and what the source then hands out without waiting is
        /// taken too (the store's last values); the first read after that which would wait ends the reading.
        /// </summary>
        public async ValueTask<List<T>?> NextReadyAsync(CancellationToken window)
        {
            while (!_ended && _batch.Count < _size)
            {
                if (_move is null)
                {
                    ValueTask<bool> moving = _items.MoveNextAsync();
                    if (moving.IsCompletedSuccessfully)
                    {
                        Take(await moving.ConfigureAwait(false));
                        continue;
                    }
                    if (moving.IsCompleted)
                    {
                        await AcceptAsync(moving.AsTask()).ConfigureAwait(false);
                        continue;
                    }
                    _move = moving.AsTask();
                }
                if (_reading.IsCancellationRequested && !_move.IsCompleted)
                {
                    _ended = true;                                                  // the reading was cancelled and this read would wait: it stays the source's
                    break;
                }
                if (!_move.IsCompleted) await _reading.CancelAsync().ConfigureAwait(false);   // nothing is ready: stop reading
                // The read's own outcome (a value, the end, the cancellation the loop asked for, a fault) is AcceptAsync's.
                await ((Task)_move).WaitAsync(window).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (!_move.IsCompleted)
                {
                    _ended = true;                                                  // the window closed: the source ignores cancellation and keeps its read
                    break;
                }
                Task<bool> move = _move;
                _move = null;
                await AcceptAsync(move).ConfigureAwait(false);
            }
            return Flush();
        }

        /// <summary>Rethrows the source's fault, once what it yielded before the fault has been handed out.</summary>
        public void ThrowIfFaulted()
        {
            if (_batch.Count == 0) _fault?.Throw();
        }

        public async ValueTask DisposeAsync()
        {
            _timer.Dispose();
            if (_move is { IsCompleted: false } pending)
            {
                // A read the source never finished: cancel it, and release the enumerator and the token source once it
                // does, never under it. The stop already gave the read its drain window (NextReadyAsync), so a second
                // bound here would only lengthen the stop; a source that ignores cancellation finishes in its own time.
                await _reading.CancelAsync().ConfigureAwait(false);
                Released = ReleaseAfterAsync(pending);
                return;
            }
            await ReleaseAsync().ConfigureAwait(false);
        }

        /// <summary>When the enumerator and the token source were released (an observable for tests).</summary>
        public Task Released { get; private set; } = Task.CompletedTask;

        private async Task ReleaseAfterAsync(Task<bool> pending)
        {
            await ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);   // its outcome is no longer this loop's
            try
            {
                await ReleaseAsync().ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                _run?.ReleaseFaulted(failure);                                       // nobody awaits this release: logged here
            }
        }

        private async ValueTask ReleaseAsync()
        {
            try
            {
                await _items.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _reading.Dispose();
            }
        }

        /// <summary>A <c>MoveNextAsync</c> that completed: a value, or the end.</summary>
        private void Take(bool moved)
        {
            if (moved) _batch.Add(_items.Current);
            else _ended = true;
        }

        /// <summary>Takes the outcome of one <c>MoveNextAsync</c>: a value, the end, or a fault that ends the stream.</summary>
        private async Task AcceptAsync(Task<bool> move)
        {
            try
            {
                Take(await move.ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (_reading.IsCancellationRequested)
            {
                _ended = true;                                                      // the read the loop cancelled
            }
            catch (Exception failure) when (!(failure is OperationCanceledException && _reading.IsCancellationRequested))
            {
                _fault = ExceptionDispatchInfo.Capture(failure);                    // rethrown after what came before it
                _ended = true;
            }
        }

        private List<T>? Flush()
        {
            if (_batch.Count == 0) return null;
            List<T> batch = _batch;
            _batch = new List<T>(_size);
            return batch;
        }
    }
    /// <summary>
    /// Batches a store's acknowledged face by count or by cadence: records are leased, the batch handed out is acknowledged
    /// up to its last sequence once it has its final answer, and released back to the store when the drain window closes on
    /// it. A pending lease wait removes nothing, so cancelling one loses nothing. After the stop, what is ready is leased
    /// without waiting; a completed store is waited on for the rest (a durable store's last commits) within the window.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    private sealed class LeaseBatcher<T> : IBatches<T>
    {
        private readonly ZabbixStore<T> _store;
        private readonly Run<T> _run;
        private readonly CancellationTokenSource _reading = new();
        private readonly PeriodicTimer _timer;
        private readonly int _size;
        private List<T> _batch;
        private long _first;
        private long _last;
        private long _outFirst;
        private long _outLast;
        private Task<bool>? _wait;
        private Task<bool>? _tick;
        private bool _ended;
        private ExceptionDispatchInfo? _fault;

        public LeaseBatcher(ZabbixStore<T> store, int size, TimeSpan interval, TimeProvider time, Run<T> run)
        {
            _store = store;
            _run = run;
            _timer = new PeriodicTimer(interval, time);
            _size = size;
            _batch = new List<T>(size);
        }

        public async ValueTask<List<T>?> NextAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (!_ended)
            {
                if (_wait is null)
                {
                    LeaseReady();
                    if (_batch.Count >= _size) return Flush();
                    ValueTask<bool> waiting = _store.WaitToLeaseAsync(_reading.Token);
                    if (waiting.IsCompletedSuccessfully)
                    {
                        if (!await waiting.ConfigureAwait(false)) _ended = true;    // complete, and every record leased
                        continue;
                    }
                    _wait = waiting.AsTask();
                    if (_wait.IsCompleted) continue;                                // faulted at once: taken below
                }
                if (!_wait.IsCompleted)
                {
                    _tick ??= _timer.WaitForNextTickAsync(CancellationToken.None).AsTask();
                    Task done = await Task.WhenAny(_wait, _tick).WaitAsync(cancellationToken).ConfigureAwait(false);
                    if (done == _tick)
                    {
                        Task<bool> tick = _tick;
                        _tick = null;
                        if (_batch.Count > 0 || !await tick.ConfigureAwait(false)) return Flush();   // a disposed timer ends the wait
                        continue;
                    }
                }
                Task<bool> wait = _wait;
                _wait = null;
                await AcceptAsync(wait).ConfigureAwait(false);
            }
            return Flush();
        }

        public async ValueTask<List<T>?> NextReadyAsync(CancellationToken window)
        {
            if (_wait is { IsCompleted: false })
            {
                await _reading.CancelAsync().ConfigureAwait(false);                 // a lease wait holds nothing: let it go
                _wait = null;
            }
            while (!_ended && _batch.Count < _size)
            {
                LeaseReady();
                if (_batch.Count >= _size || !_store.IsCompleted) break;           // an open store keeps what is not ready
                try
                {
                    if (!await _store.WaitToLeaseAsync(window).ConfigureAwait(false)) _ended = true;
                }
                catch (OperationCanceledException) when (window.IsCancellationRequested)
                {
                    break;                                                          // the window closed: the rest stays in the store
                }
                catch (Exception failure) when (!(failure is OperationCanceledException && window.IsCancellationRequested))
                {
                    _fault = ExceptionDispatchInfo.Capture(failure);
                    _ended = true;
                }
            }
            return Flush();
        }

        public void Settled() => _store.Acknowledge(_outLast);

        public void Unsettled(List<T> batch)
        {
            // Released either way, so a later reader of the store leases it again. A durable store keeps it for the next
            // process, and an open store for its next reader; a completed in-memory store is read by nobody again and goes
            // with its disposal, so there it is counted lost, with everything still waiting behind it.
            _store.Release(_outFirst - 1);
            if (_store.IsDurable || !_store.IsCompleted) _run.Returned(batch.Count);
            else _run.Abandoned(_store.Count);
        }

        public void ThrowIfFaulted()
        {
            if (_batch.Count == 0) _fault?.Throw();
        }

        public async ValueTask DisposeAsync()
        {
            _timer.Dispose();
            await _reading.CancelAsync().ConfigureAwait(false);
            if (_wait is { } pending) await ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);   // a store's wait ends on its token
            if (_batch.Count > 0) _store.Release(_first - 1);                       // leased, never handed out: the store has them again
            _reading.Dispose();
        }

        private void LeaseReady()
        {
            while (_batch.Count < _size && _store.TryLease(out ZabbixStoreEntry<T> entry))
            {
                if (_batch.Count == 0) _first = entry.Sequence;
                _last = entry.Sequence;
                _batch.Add(entry.Record);
            }
        }

        private async Task AcceptAsync(Task<bool> wait)
        {
            try
            {
                if (!await wait.ConfigureAwait(false)) _ended = true;
            }
            catch (OperationCanceledException) when (_reading.IsCancellationRequested)
            {
                _ended = true;                                                      // the wait the loop cancelled
            }
            catch (Exception failure) when (!(failure is OperationCanceledException && _reading.IsCancellationRequested))
            {
                _fault = ExceptionDispatchInfo.Capture(failure);                    // rethrown after what was leased before it
                _ended = true;
            }
        }

        private List<T>? Flush()
        {
            if (_batch.Count == 0) return null;
            List<T> batch = _batch;
            _outFirst = _first;
            _outLast = _last;
            _batch = new List<T>(_size);
            return batch;
        }
    }
}
