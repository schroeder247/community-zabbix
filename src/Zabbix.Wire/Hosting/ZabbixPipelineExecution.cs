// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Polly;
using Polly.Timeout;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Runs an attempt through a component's pipeline: the request's name is the context's operation key, which the gates read
/// and Polly's telemetry tags (<c>operation.key</c>). A caller sees only the exceptions it saw before the pipeline: a
/// strategy's own rejection becomes the standard type of what happened, with Polly's exception inside, as the API client's
/// pipeline turns Polly's timeout into a <see cref="TimeoutException"/> (docs/design/decisions.md, "Refusals and failures
/// are two families").
/// </summary>
internal static class ZabbixPipelineExecution
{
    /// <summary>Runs <paramref name="attempt"/> through <paramref name="pipeline"/> until it succeeds or the pipeline stops retrying.</summary>
    /// <typeparam name="T">What an attempt returns.</typeparam>
    /// <param name="pipeline">The role's pipeline.</param>
    /// <param name="request">The request's name: the operation key; <see langword="null"/> for a caller that sends what it doesn't know, a send loop's destination.</param>
    /// <param name="attempt">One attempt: the node walk, the request, the reply and its parse.</param>
    /// <param name="cancellationToken">The caller's token: a cancellation is never retried.</param>
    /// <param name="replay">
    /// A failure that already happened, before this call (a component's first attempt at start): the pipeline takes it as its
    /// first attempt's outcome, so its first real attempt waits for the first delay instead of asking again at once.
    /// </param>
    /// <param name="observer">Told of each retry, when given.</param>
    /// <param name="leastTotal">
    /// What one attempt may take, when given: the pipeline's total timeout is never shorter (<see cref="ZabbixPipelineFactory.LeastTotal"/>).
    /// </param>
    /// <returns>What the successful attempt returned.</returns>
    /// <exception cref="TimeoutException">A timeout of the pipeline (its total, or an attempt's a caller added) passed.</exception>
    /// <exception cref="IOException">Another strategy a caller added refused to run an attempt, such as an open circuit.</exception>
    public static async ValueTask<T> ExecuteAsync<T>(ResiliencePipeline pipeline, string? request, Func<CancellationToken, ValueTask<T>> attempt, CancellationToken cancellationToken,
        Exception? replay = null, IZabbixRetryObserver? observer = null, TimeSpan? leastTotal = null)
    {
        ResilienceContext context = ResilienceContextPool.Shared.Get(request, cancellationToken);
        if (observer is not null) context.Properties.Set(ZabbixPipelineFactory.Observer, observer);
        if (leastTotal is { } least) context.Properties.Set(ZabbixPipelineFactory.LeastTotal, least);
        try
        {
            return await pipeline.ExecuteAsync(static (context, state) => state.NextAsync(context.CancellationToken), context, new Attempts<T>(attempt, replay)).ConfigureAwait(false);
        }
        catch (TimeoutRejectedException timedOut) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{Named(request)} did not finish within its {timedOut.Timeout.TotalSeconds:F1} s timeout.", timedOut);
        }
        catch (ExecutionRejectedException rejected) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException($"{Named(request)} was not sent: {rejected.Message}", rejected);
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }
    }

    private static string Named(string? request) => request is null ? "The request" : $"The {request} request";

    /// <summary>The attempts of one execution: the replayed failure first, when there is one, then the real ones.</summary>
    private sealed class Attempts<T>(Func<CancellationToken, ValueTask<T>> attempt, Exception? replay)
    {
        private Exception? _replay = replay;

        public ValueTask<T> NextAsync(CancellationToken cancellationToken)
            => Interlocked.Exchange(ref _replay, null) is { } failure ? ValueTask.FromException<T>(failure) : attempt(cancellationToken);
    }
}
