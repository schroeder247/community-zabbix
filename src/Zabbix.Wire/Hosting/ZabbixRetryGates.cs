// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Security.Authentication;
using System.Text.Json;
using Community.Zabbix.Protocol;
using Polly;
using Polly.Retry;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Decides whether a pipeline may retry an outcome before the caller's <c>ShouldHandle</c> is asked: the two are joined with
/// "and", so a caller narrows the gate and never widens it (docs/adr/0014-connection-resilience.md, section 4).
/// </summary>
/// <param name="arguments">The outcome, its attempt and its context, whose operation key is the request's name.</param>
/// <returns>Whether the outcome may be retried.</returns>
internal delegate bool ZabbixRetryGate(in RetryPredicateArguments<object> arguments);

/// <summary>One role a component's registration gives a pipeline, and the gate that pipeline retries by.</summary>
/// <param name="Role">The role.</param>
/// <param name="Gate">What the role may retry.</param>
internal readonly record struct ZabbixPipelineRole(ZabbixConnectionRole Role, ZabbixRetryGate Gate);

/// <summary>
/// The gates the wire knows: a call's (<see cref="ZabbixConnectionRole.Request"/>) and a configuration's
/// (<see cref="ZabbixConnectionRole.Config"/>). An upload's is its loop's, which knows the loop's answers. No gate retries a
/// cancellation of the caller's token, which is the pipeline's context's.
/// </summary>
internal static class ZabbixRetryGates
{
    /// <summary>
    /// The wire client's: a request no node received, and one the server may have received only when the table says it may
    /// go again (<see cref="ZabbixRequestTable"/>). Never the server's refusal, a failure that is the client's own, or a TLS
    /// handshake either end refused (an <see cref="AuthenticationException"/>: a certificate, a pin or a pre-shared key that
    /// doesn't match, which the next attempt would meet again). A handshake the peer cut is an <see cref="IOException"/>, and
    /// goes again as any request no node received does.
    /// </summary>
    public static bool Request(in RetryPredicateArguments<object> arguments)
        => arguments.Outcome.Exception is { } failure
           && !arguments.Context.CancellationToken.IsCancellationRequested
           && IsFailure(failure)
           && failure is not AuthenticationException
           && (ZabbixUnsent.IsUnsent(failure) || ZabbixRequestTable.MayRepeat(arguments.Context.OperationKey));

    /// <summary>
    /// A configuration's, a read: a failed exchange, a reply that isn't the protocol's, or the server's refusal (a host or a
    /// proxy it doesn't know), as upstream's agent backs off a failed refresh.
    /// </summary>
    public static bool Config(in RetryPredicateArguments<object> arguments)
        => arguments.Outcome.Exception is { } failure
           && !arguments.Context.CancellationToken.IsCancellationRequested
           && (IsFailure(failure) || failure is ZabbixRefusedException or JsonException or OperationCanceledException);

    /// <summary>
    /// Whether <paramref name="failure"/> is the exchange's own failure (<see cref="ZabbixFrames.IsExchangeFailure"/>), or a
    /// strategy's refusal to run an attempt (Polly's <see cref="ExecutionRejectedException"/>: an attempt's timeout, an open
    /// circuit) that a caller's <c>AddResilience</c> added.
    /// </summary>
    /// <param name="failure">What an attempt threw.</param>
    /// <returns>Whether it's a failure a retry can help.</returns>
    public static bool IsFailure(Exception failure) => ZabbixFrames.IsExchangeFailure(failure) || failure is ExecutionRejectedException;
}
