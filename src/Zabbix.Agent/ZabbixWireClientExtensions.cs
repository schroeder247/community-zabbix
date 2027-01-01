// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.Sockets;
using System.Security.Authentication;
using Community.Zabbix.Hosting;

namespace Community.Zabbix;

/// <summary>Sends the values of a store or a stream through a <see cref="ZabbixWireClient"/>, batched, retried and acknowledged by the send loop.</summary>
public static class ZabbixWireClientExtensions
{
    /// <summary>Drains a stream of values into the server or proxy with the default batching, retry and clock, silently.</summary>
    /// <param name="wire">The client.</param>
    /// <param name="source">The values — a store, a watcher, any stream.</param>
    /// <param name="cancellationToken">Stops reading; the batch in flight gets the drain window.</param>
    /// <returns>How many values were taken off the stream.</returns>
    public static Task<long> DrainAsync(this ZabbixWireClient wire, IAsyncEnumerable<ZabbixValue> source, CancellationToken cancellationToken = default)
        => wire.DrainAsync(source, new ZabbixSendLoopContext(), cancellationToken);

    /// <summary>Drains a store into the server or proxy through its acknowledged face with the default batching, retry and clock, silently.</summary>
    /// <param name="wire">The client.</param>
    /// <param name="store">The store.</param>
    /// <param name="cancellationToken">Stops leasing; the batch in flight gets the drain window.</param>
    /// <returns>How many values reached a final answer.</returns>
    public static Task<long> DrainAsync(this ZabbixWireClient wire, ZabbixStore<ZabbixValue> store, CancellationToken cancellationToken = default)
        => wire.DrainAsync(store, new ZabbixSendLoopContext(), cancellationToken);

    /// <summary>
    /// Drains a stream of values into the server or proxy: batched by size or cadence, each batch retried until acknowledged,
    /// one at a time in order. Runs until the stream ends (a completed, emptied store) or the token stops it.
    /// </summary>
    /// <param name="wire">The client.</param>
    /// <param name="source">The values — a store, a watcher, any stream.</param>
    /// <param name="context">Batching and retry, the clock, the logger and the progress the drain reports to.</param>
    /// <param name="cancellationToken">Stops reading; the batch in flight gets the drain window.</param>
    /// <returns>How many values were taken off the stream.</returns>
    /// <exception cref="ArgumentException">The context's <see cref="ZabbixSendLoopContext.Resilience"/> can't be used: Polly refuses its <c>Upload</c>.</exception>
    public static Task<long> DrainAsync(this ZabbixWireClient wire, IAsyncEnumerable<ZabbixValue> source, ZabbixSendLoopContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wire);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(context);
        return ZabbixSendLoop.RunAsync(source, wire.Sender.DeliverAsync, context, cancellationToken);
    }

    /// <summary>
    /// Drains a store into the server or proxy through its acknowledged face: each batch is leased, delivered and acknowledged once
    /// the server answered, so a durable store keeps a batch in flight until the server took it and a restart loses
    /// nothing. Runs until the store is complete and empty, or the token stops it.
    /// </summary>
    /// <param name="wire">The client.</param>
    /// <param name="store">The store.</param>
    /// <param name="context">Batching and retry, the clock, the logger and the progress the drain reports to.</param>
    /// <param name="cancellationToken">Stops leasing; the batch in flight gets the drain window, and is released back to the store if it is not delivered in it.</param>
    /// <returns>How many values reached a final answer.</returns>
    /// <exception cref="ArgumentException">The context's <see cref="ZabbixSendLoopContext.Resilience"/> can't be used: Polly refuses its <c>Upload</c>.</exception>
    public static Task<long> DrainAsync(this ZabbixWireClient wire, ZabbixStore<ZabbixValue> store, ZabbixSendLoopContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wire);
        ArgumentNullException.ThrowIfNull(context);
        return ZabbixSendLoop.RunAsync(store, wire.Sender.DeliverAsync, context, ZabbixSendLoop.PipelineOf(context), operationKey: null, cancellationToken, CancellationToken.None);
    }

    /// <summary>
    /// The client as a destination for a send loop: a counted success is <see cref="ZabbixSendOutcome.Delivered"/> (a value
    /// the server refused inside it is a permanent, per-value fact it reported, which <see cref="DrainAsync(ZabbixWireClient, ZabbixStore{ZabbixValue}, ZabbixSendLoopContext, CancellationToken)"/>
    /// reports as <see cref="ZabbixSendProgress.FailedCount"/>); a refusal is
    /// <see cref="ZabbixSendOutcome.Rejected"/>, since sending the same frame again gets the same answer, except a server
    /// that paused data collection (<see cref="ZabbixTrapperRefusedException.IsPaused"/>: it took nothing), which is a retry; an
    /// exchange that failed (a redirect that could not be followed among them) is <see cref="ZabbixSendOutcome.Retried"/>, so
    /// the batch is kept — nothing is ever delivered by mistake. The batch goes as one frame whatever
    /// <see cref="ZabbixWireClientOptions.BatchSize"/> says (the loop's <see cref="ZabbixSendOptions.BatchSize"/> sized it), so one
    /// answer covers all of it and a retry never sends again what an earlier frame delivered.
    /// </summary>
    /// <param name="wire">The client.</param>
    /// <param name="batch">The batch.</param>
    /// <param name="cancellationToken">Stops the exchange: the batch is then neither delivered nor rejected.</param>
    /// <returns>What became of the batch.</returns>
    public static ValueTask<ZabbixSendOutcome> DeliverAsync(this ZabbixWireClient wire, IReadOnlyList<ZabbixValue> batch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wire);
        ArgumentNullException.ThrowIfNull(batch);
        return Outcome(wire.Sender.DeliverAsync(batch, cancellationToken));

        static async ValueTask<ZabbixSendOutcome> Outcome(ValueTask<ZabbixDelivery> delivery) => (await delivery.ConfigureAwait(false)).Outcome;
    }

    // The send loop in a push agent, which holds what sends rather than a client.
    // The trapper acknowledges the frame as a whole and counts inside it the values it did not take (an unknown host or
    // item): the count goes with the verdict, so the status counts as delivered only what the server took.
    internal static async ValueTask<ZabbixDelivery> DeliverAsync(this ZabbixSender sender, IReadOnlyList<ZabbixValue> batch, CancellationToken cancellationToken)
    {
        try
        {
            ZabbixSenderResponse response = await sender.SendFrameAsync(batch, cancellationToken).ConfigureAwait(false);   // the loop's batch is one frame
            return new(ZabbixSendOutcome.Delivered, response.Failed);
        }
        catch (ZabbixTrapperRefusedException paused) when (paused.IsPaused)
        {
            return new(ZabbixSendOutcome.Retried);                                               // nothing was taken: held, sent again
        }
        catch (ZabbixTrapperRefusedException)
        {
            return new(ZabbixSendOutcome.Rejected);                                            // the sender logged it (1007)
        }
        // Spelled out (not ZabbixFrames.IsExchangeFailure(failure)) so the filter is a type test that analyzer CA1031 (no catch-all)
        // reads as narrowing, not a method call it cannot see through; keep this set equal to IsExchangeFailure's (a test pins it).
        catch (Exception failure) when (failure is SocketException or IOException or AuthenticationException or InvalidDataException or TimeoutException)
        {
            return new(ZabbixSendOutcome.Retried);                                               // the sender logged it (1003, 1008)
        }
    }
}
