// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Retry;

namespace Community.Zabbix;

/// <summary>
/// The API client's retry gate, joined with "and" to the <c>Retry.ShouldHandle</c> a caller gives
/// <c>ConfigureResilience</c>, so a caller narrows it and never widens it (docs/adr/0014-connection-resilience.md, section 4).
/// Every JSON-RPC call is a POST, so the HTTP verb can't say what is safe to send twice; the method can. A read is retried on
/// a transient HTTP outcome or a transient API error delivered with HTTP 200 (<see cref="ZabbixApiException.IsTransient"/>:
/// -32603, the frontend could not start); an application error (-32500, "Database error occurred." included) is the method's
/// own answer and never retried. A write that may have reached the server is never repeated, and one that never left, a
/// name resolution, connection or TLS failure (<see cref="HttpRequestError"/>), is retried as a read is.
/// </summary>
internal static class ZabbixApiRetryGate
{
    /// <summary>A caller's <c>ShouldHandle</c> until it sets its own: every outcome, so the gate alone decides.</summary>
    public static Func<RetryPredicateArguments<HttpResponseMessage>, ValueTask<bool>> EveryOutcome { get; } = static _ => PredicateResult.True();

    /// <summary>The gate in front of <paramref name="narrowing"/>, the caller's <c>ShouldHandle</c>, which is asked only for an outcome the gate retries.</summary>
    /// <param name="narrowing">The caller's predicate, or <see cref="EveryOutcome"/>.</param>
    /// <returns>The joined predicate.</returns>
    public static Func<RetryPredicateArguments<HttpResponseMessage>, ValueTask<bool>> Join(Func<RetryPredicateArguments<HttpResponseMessage>, ValueTask<bool>>? narrowing)
    {
        Func<RetryPredicateArguments<HttpResponseMessage>, ValueTask<bool>> caller = narrowing ?? EveryOutcome;
        return arguments => Allows(arguments) ? caller(arguments) : PredicateResult.False();
    }

    /// <summary>Whether the gate retries the outcome.</summary>
    /// <param name="arguments">The outcome and its context, whose request carries its method (<see cref="ZabbixHttp.Method"/>).</param>
    /// <returns>Whether the outcome may be retried.</returns>
    public static bool Allows(in RetryPredicateArguments<HttpResponseMessage> arguments)
    {
        if (arguments.Context.CancellationToken.IsCancellationRequested) return false;
        if (IsUnsent(arguments.Outcome.Exception)) return true;
        HttpRequestMessage? request = arguments.Context.GetRequestMessage();
        if (request is null || !request.Options.TryGetValue(ZabbixHttp.Method, out ZabbixApiMethod method) || !ZabbixApiMethods.IsIdempotent(method))
            return false;
        // The caller's own cancellation returned above, so the predicate's form without the token (the other is experimental) says the same.
        return HttpClientResiliencePredicates.IsTransient(arguments.Outcome)
               || (arguments.Outcome.Result is { } response && ZabbixTransientReply.IsTransient(response));
    }

    /// <summary>
    /// Whether the request never left: the name didn't resolve, the connection or its TLS handshake failed. Each happens
    /// before a byte of the request is written, so the server can't have it.
    /// </summary>
    /// <param name="failure">What the attempt threw, if anything.</param>
    /// <returns>Whether the request is known unsent.</returns>
    public static bool IsUnsent(Exception? failure)
        => failure is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError };
}
