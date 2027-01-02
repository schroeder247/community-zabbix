// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Runs the tasks the server hands back in its replies (remote commands, check-now) apart from the exchange that brought
/// them, as upstream's task manager does (<c>src/zabbix_proxy/taskmanager/taskmanager_proxy.c</c>): one at a time, in the
/// order they arrived, under the proxy's own stopping token, each result written to the task results store for a later
/// page or <c>proxy tasks</c> pull to upload. Run inline, a command would hold the active proxy's uploads for as long as it
/// runs, and a passive proxy's would be cut off at the server connection's deadline with no result. The queue is bounded
/// by task count and estimated retained bytes; a remote command that does not fit is reported failed instead of retained.
/// </summary>
/// <remarks>Its loop starts with the first reply that carries a task; disposing it cancels the running task and drops the
/// queued ones, as a stopping proxy's task manager does.</remarks>
internal sealed class ZabbixProxyTaskRunner : IAsyncDisposable, IDisposable
{
    // The server puts every new task of the proxy in one reply, with no limit of its own (proxy_tasks.c,
    // zbx_tm_get_remote_tasks), and never sends one again: "Execute now" on a page of items is hundreds of tasks at once.
    // So the count is far above a legitimate reply, and the bytes are what bounds the memory.
    internal const int MaxPendingTasks = 10_000;
    internal const long MaxPendingTaskBytes = 4L * 1024 * 1024;
    internal const string QueueFull = "The proxy task queue is full.";

    private readonly string _proxy;
    private readonly Func<ZabbixProxyTaskCallback?> _handler;
    private readonly ZabbixStore<ZabbixProxyTaskResult> _results;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly Channel<PendingResponse> _queue = Channel.CreateBounded<PendingResponse>(
        new BoundedChannelOptions(MaxPendingTasks) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private readonly HashSet<ZabbixTaskId> _taskIds = [];
    private Task? _loop;
    private bool _disposed;

    public ZabbixProxyTaskRunner(string proxy, Func<ZabbixProxyTaskCallback?> handler, ZabbixStore<ZabbixProxyTaskResult> results, ILogger logger, TimeProvider time)
    {
        _proxy = proxy;
        _handler = handler;
        _results = results;
        _logger = logger;
        _time = time;
    }

    /// <summary>Queues the tasks of <paramref name="response"/> to run after the ones before them; returns at once.</summary>
    /// <param name="response">A reply of the server's that may carry tasks.</param>
    public void Enqueue(ZabbixProxyResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.TaskCount == 0) return;
        lock (_gate)
        {
            if (_disposed)
            {
                // Stopping: the task manager runs no more, and the server waits for these until their time to live.
                ProxyLog.ProxyTasksDroppedAtStop(_logger, _proxy, response.TaskCount);
                return;
            }
            ZabbixProxyTaskCallback? handler = _handler();
            if (handler is null)
            {
                ProxyLog.ProxyTasksIgnored(_logger, _proxy, response.TaskCount);
                return;
            }

            var accepted = new List<ZabbixProxyTask>(Math.Min(response.TaskCount, MaxPendingTasks));
            long bytes = 0;
            int overflow = 0;
            DateTimeOffset now = _time.GetUtcNow();
            foreach (ZabbixProxyTask task in response.Tasks ?? [])
            {
                ZabbixTaskId? id = TaskId(task);
                if (id is { } known && !_taskIds.Add(known)) continue;                     // already queued: sent again because the server could not mark it sent
                if (ZabbixProxyPaging.TryReportExpiredTask(task, _results, _logger, _proxy, now))
                {
                    if (id is { } expired) _taskIds.Remove(expired);
                    continue;
                }
                long retained = RetainedBytes(task);
                if (_pendingTasks >= MaxPendingTasks || retained > MaxPendingTaskBytes - _pendingBytes)
                {
                    if (id is { } refused) _taskIds.Remove(refused);
                    overflow++;
                    ReportOverflow(task);
                    continue;
                }
                accepted.Add(task);
                bytes += retained;
                _pendingTasks++;
                _pendingBytes += retained;
            }
            if (overflow > 0) ProxyLog.ProxyTasksDroppedAtCapacity(_logger, _proxy, overflow, MaxPendingTasks, MaxPendingTaskBytes);
            if (accepted.Count == 0) return;

            // Keep only the accepted tasks: response metadata is irrelevant to execution and is controlled by the peer too.
            var pending = new PendingResponse(new ZabbixProxyResponse(null, null, uploadDisabled: false, version: null, accepted), handler, bytes);
            if (!_queue.Writer.TryWrite(pending))
            {
                Forget(pending);
                ProxyLog.ProxyTasksDroppedAtStop(_logger, _proxy, accepted.Count);
                return;
            }
            if (_pendingTasks == accepted.Count) _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _loop ??= ZabbixProxyPaging.RunAsync("tasks", RunAsync, _logger, _proxy, _stopping.Token);
        }
    }

    /// <summary>Completes when every task queued so far has run and its result is in the store (or the runner stopped).</summary>
    internal Task IdleAsync()
    {
        lock (_gate) return _idle.Task;
    }

    private int _pendingTasks;                                                          // tasks queued or running
    private long _pendingBytes;
    private TaskCompletionSource _idle = Completed();

    private static TaskCompletionSource Completed()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        done.SetResult();
        return done;
    }

    private async Task RunAsync(CancellationToken stopping)
    {
        await Task.Yield();                                                             // off the exchange's thread before the first task
        try
        {
            while (await _queue.Reader.WaitToReadAsync(stopping).ConfigureAwait(false))
            {
                while (_queue.Reader.TryRead(out PendingResponse pending))
                {
                    try
                    {
                        await ZabbixProxyPaging.HandleTasksAsync(pending.Response, pending.Handler, _results, _logger, _proxy, stopping, _time).ConfigureAwait(false);
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            Forget(pending);
                            if (_pendingTasks == 0) _idle.TrySetResult();
                        }
                    }
                }
            }
        }
        finally
        {
            while (_queue.Reader.TryRead(out _)) { }
            lock (_gate)
            {
                _pendingTasks = 0;
                _pendingBytes = 0;
                _taskIds.Clear();
                _idle.TrySetResult();
            }
        }
    }

    private void Forget(in PendingResponse pending)
    {
        _pendingTasks -= pending.Response.TaskCount;
        _pendingBytes -= pending.Bytes;
        foreach (ZabbixProxyTask task in pending.Response.Tasks ?? [])
            if (TaskId(task) is { } id) _taskIds.Remove(id);
    }

    private void ReportOverflow(ZabbixProxyTask task)
    {
        if (task.Type != ZabbixProxyTaskType.RemoteCommand) return;                       // check-now has no result in the protocol
        if (!_results.TryWrite(new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl,
            ZabbixProxyTaskResultStatus.Failed, QueueFull, task.ParentTaskId ?? 0UL)))
            ProxyLog.ProxyTaskResultDropped(_logger, _proxy, task.Type);
    }

    private static ZabbixTaskId? TaskId(ZabbixProxyTask task)
        => task.ParentTaskId is { } id && id.Value != 0 ? id : null;

    // The task object, the channel/list references and every variable-size string it keeps. It need not be exact: every
    // retained field contributes to a finite aggregate budget, with fixed overhead deliberately rounded up.
    private static long RetainedBytes(ZabbixProxyTask task)
        => 256L + TextBytes(task.Command) + TextBytes(task.UserName) + TextBytes(task.Password)
            + TextBytes(task.PublicKey) + TextBytes(task.PrivateKey);

    private static long TextBytes(string? text) => text is null ? 0 : 24L + (2L * text.Length);

    private readonly record struct PendingResponse(ZabbixProxyResponse Response, ZabbixProxyTaskCallback Handler, long Bytes);

    // A proxy's stop: the running task cancelled and the queued ones dropped, as DisposeAsync does, waited for no longer than
    // the stop's token allows. A handler that doesn't return once cancelled is left to finish on its own, so it can't hold
    // the host's stop or the drain after it.
    public async Task StopAsync(CancellationToken cancellationToken)
        => await DisposeAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    /// <summary>
    /// Stops the runner without waiting for it, as a synchronous <c>Dispose</c> of its proxy must: the running task's token
    /// is cancelled and the queued ones are dropped; the loop ends on its own.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _ = _queue.Writer.TryComplete();                                         // false: completed already
            _idle.TrySetResult();                                                      // the queued tasks were dropped
        }
        _stopping.Cancel();                                                             // the loop holds the cancelled token, not the source
        _stopping.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Task? loop;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _ = _queue.Writer.TryComplete();                                         // false: completed already
            loop = _loop;
        }
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (loop is not null) await loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lock (_gate) _idle.TrySetResult();                                              // the queued tasks were dropped
        _stopping.Dispose();
    }
}
