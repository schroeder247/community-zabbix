// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;

namespace Community.Zabbix.Diagnostics;

/// <summary>
/// The API plane's <c>error.type</c>: the transport's words for what its resilience pipeline refused to send, and for a reply
/// that doesn't answer its request (<c>invalid_response</c>, where the framed wire says <c>invalid_frame</c>). Read on the
/// pipeline's own exception, or on the standard one the transport surfaces it as, with the pipeline's inside, so the tree,
/// which sees only what the transport surfaced, reports what the transport did for the same failure.
/// </summary>
internal static class ZabbixApiErrorType
{
    /// <summary>The <c>error.type</c> for <paramref name="failure"/> on the API plane.</summary>
    /// <param name="failure">The exception.</param>
    /// <returns>A low-cardinality name.</returns>
    public static string Of(Exception failure) => failure switch
    {
        TimeoutRejectedException or TimeoutException { InnerException: TimeoutRejectedException } => "timeout",
        BrokenCircuitException or HttpRequestException { InnerException: BrokenCircuitException } => "circuit_open",
        RateLimiterRejectedException or HttpRequestException { InnerException: RateLimiterRejectedException } => "rate_limited",
        InvalidDataException => "invalid_response",
        _ => ZabbixErrorType.Of(failure),
    };
}
