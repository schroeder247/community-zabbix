// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.Sockets;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Applies a command's retry words (<see cref="IZabbixRetryParameters"/>) as <c>Invoke-RestMethod</c> applies its
/// <c>-MaximumRetryCount</c> and <c>-RetryIntervalSec</c>: a call is tried once unless a count is given, and then retried that
/// many times at a constant interval, with no backoff and no jitter. The SDK's gates still decide which failures may go again,
/// so a write the server may have taken is never sent twice; the words only narrow them. Polly refuses
/// <c>MaxRetryAttempts = 0</c>, so no retry is the gate narrowed to nothing (docs/adr/0014-connection-resilience.md, section 5).
/// Long-running sessions (agents, proxies) keep the SDK's own pipelines.
/// </summary>
internal static class ZabbixRetryParameters
{
    /// <summary><c>-RetryIntervalSec</c> when omitted: <c>Invoke-RestMethod</c>'s 5 seconds.</summary>
    public const int DefaultIntervalSec = 5;

    /// <summary>The longest <c>-RetryIntervalSec</c>: a day, the longest delay Polly's retry takes.</summary>
    public const int LongestIntervalSec = 86400;

    // The longest total Polly's timeout takes (TimeoutStrategyOptions.Timeout).
    private static readonly TimeSpan s_longestTotal = TimeSpan.FromDays(1);

    /// <summary>
    /// A wire client's resilience for <paramref name="retry"/>: its <see cref="ZabbixResilienceOptions.Request"/> pipeline
    /// tries once, or retries as asked, and has no total of its own: each try keeps the connection's deadline per node, and the
    /// retries asked for are never cut short.
    /// </summary>
    /// <param name="retry">The command's retry words.</param>
    /// <returns>The options, for <see cref="ZabbixWireClientOptions.Resilience"/>.</returns>
    public static ZabbixResilienceOptions Wire(IZabbixRetryParameters retry)
    {
        ArgumentNullException.ThrowIfNull(retry);
        var resilience = new ZabbixResilienceOptions();
        resilience.Request.TotalTimeout = null;
        Apply(resilience.Request.Retry, retry.MaximumRetryCount, retry.RetryIntervalSec);
        return resilience;
    }

    /// <summary>
    /// Applies the retry words to an API client's standard resilience handler: no retry, or <paramref name="count"/> retries
    /// <paramref name="intervalSec"/> apart, the total grown to hold every try at its attempt timeout and the waits between them,
    /// so the retries asked for are not cut short (a server's <c>Retry-After</c> still sets its own wait, as
    /// <c>Invoke-RestMethod</c> honours it).
    /// </summary>
    /// <param name="options">The handler's options, after the connection's timeout was applied.</param>
    /// <param name="count">How many retries; 0 for none.</param>
    /// <param name="intervalSec">How long each retry waits, in seconds.</param>
    public static void Api(HttpStandardResilienceOptions options, int count, int intervalSec)
    {
        ArgumentNullException.ThrowIfNull(options);
        Apply(options.Retry, count, intervalSec);
        if (count > 0) options.TotalRequestTimeout.Timeout = Total(options.AttemptTimeout.Timeout, count, intervalSec);
    }

    /// <summary>
    /// Runs a call that has no SDK pipeline of its own (a proxy's one <c>proxy config</c> or <c>proxy data</c> exchange) with the
    /// retry words: once, or retried as asked after a failed exchange (the network, the peer, a cut handshake, a reply that is not
    /// a frame, the deadline). Both requests may go again after the server may have received them: a configuration is a read, and
    /// the server drops proxy data it already has. The server's refusal, a TLS handshake either end refused and a cancellation
    /// are never retried. Each retry is logged, at Trace, so <c>-Verbose</c> shows it.
    /// </summary>
    /// <typeparam name="T">What the call returns.</typeparam>
    /// <param name="retry">The command's retry words.</param>
    /// <param name="name">The pipeline's name in its log records: the command's.</param>
    /// <param name="time">The clock the waits run on.</param>
    /// <param name="loggers">Where the retries are logged.</param>
    /// <param name="call">One try.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <returns>What the successful try returned.</returns>
    public static async Task<T> RunAsync<T>(IZabbixRetryParameters retry, string name, TimeProvider time, ILoggerFactory loggers, Func<CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(retry);
        ArgumentNullException.ThrowIfNull(call);
        if (retry.MaximumRetryCount == 0) return await call(cancellationToken).ConfigureAwait(false);
        var options = new RetryStrategyOptions
        {
            ShouldHandle = static arguments => ValueTask.FromResult(arguments.Outcome.Exception is { } failure
                && !arguments.Context.CancellationToken.IsCancellationRequested
                && failure is SocketException or IOException or InvalidDataException or TimeoutException),
        };
        Apply(options, retry.MaximumRetryCount, retry.RetryIntervalSec);
        ResiliencePipeline pipeline = new ResiliencePipelineBuilder { Name = name, TimeProvider = time }.ConfigureTelemetry(loggers).AddRetry(options).Build();
        return await pipeline.ExecuteAsync(static async (attempt, token) => await attempt(token).ConfigureAwait(false), call, cancellationToken).ConfigureAwait(false);
    }

    // No retry is the gate narrowed to nothing; a retry is a count and a constant interval, as Invoke-RestMethod waits.
    private static void Apply<T>(RetryStrategyOptions<T> retry, int count, int intervalSec)
    {
        if (count <= 0)
        {
            retry.ShouldHandle = static _ => PredicateResult.False();
            return;
        }
        retry.MaxRetryAttempts = count;
        retry.Delay = TimeSpan.FromSeconds(Math.Clamp(intervalSec, 1, LongestIntervalSec));
        retry.BackoffType = DelayBackoffType.Constant;
        retry.UseJitter = false;
    }

    // Every try at its attempt timeout and every wait between them, at most what Polly's timeout takes.
    private static TimeSpan Total(TimeSpan attempt, int count, int intervalSec)
    {
        double seconds = ((count + 1d) * attempt.TotalSeconds) + (count * (double)Math.Clamp(intervalSec, 1, LongestIntervalSec));
        return seconds >= s_longestTotal.TotalSeconds ? s_longestTotal : TimeSpan.FromSeconds(seconds);
    }
}
