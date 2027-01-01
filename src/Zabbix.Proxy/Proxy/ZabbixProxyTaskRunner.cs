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
/// runs, and a passive proxy's would be cut off at the server connection's deadline with no result.
/// </summary>
/// <remarks>Its loop starts with the first reply that carries a task; disposing it cancels the running task and drops the
/// queued ones, as a stopping proxy's task manager does.</remarks>
internal sealed class ZabbixProxyTaskRunner : IAsyncDisposable, IDisposable
{
    private readonly string _proxy;
    private readonly Func<ZabbixProxyTaskCallback?> _handler;
    private readonly ZabbixStore<ZabbixProxyTaskResult> _results;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly Channel<ZabbixProxyResponse> _queue = Channel.CreateUnbounded<ZabbixProxyResponse>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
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
            if (_disposed || !_queue.Writer.TryWrite(response))
            {
                // Stopping: the task manager runs no more, and the server waits for these until their time to live.
                ProxyLog.ProxyTasksDroppedAtStop(_logger, _proxy, response.TaskCount);
                return;
            }
            if (_pending++ == 0) _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _loop ??= ZabbixProxyPaging.RunAsync("tasks", RunAsync, _logger, _proxy, _stopping.Token);
        }
    }

    /// <summary>Completes when every task queued so far has run and its result is in the store (or the runner stopped).</summary>
    internal Task IdleAsync()
    {
        lock (_gate) return _idle.Task;
    }

    private int _pending;                                                               // replies queued or running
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
        while (await _queue.Reader.WaitToReadAsync(stopping).ConfigureAwait(false))
        {
            while (_queue.Reader.TryRead(out ZabbixProxyResponse? response))
            {
                try
                {
                    await ZabbixProxyPaging.HandleTasksAsync(response, _handler(), _results, _logger, _proxy, stopping, _time).ConfigureAwait(false);
                }
                finally
                {
                    lock (_gate)
                    {
                        if (--_pending == 0) _idle.TrySetResult();
                    }
                }
            }
        }
    }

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
