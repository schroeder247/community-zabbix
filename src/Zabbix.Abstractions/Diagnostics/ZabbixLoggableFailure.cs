// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Diagnostics;

/// <summary>
/// What a log site writes for a failure it was handed (docs/design/decisions.md, "Each layer owns its log and telemetry"). A
/// refusal, bare or inside another failure, carries the peer's words in its message, which echo the request's values
/// ("Refusals and failures are two families"): its message is written as a classified detail
/// (<see cref="ZabbixPeerTextAttribute"/>), and the exception object, which a sink renders whole, not at all. Any other
/// failure is written as the exception it is.
/// </summary>
internal static class ZabbixLoggableFailure
{
    /// <summary>Splits <paramref name="failure"/> into what its log site writes.</summary>
    /// <param name="failure">The failure the log site was handed.</param>
    /// <param name="detail">The refusal's message, to log as <see cref="ZabbixPeerTextAttribute"/>; <see langword="null"/> for any other failure.</param>
    /// <returns>The exception to log: <paramref name="failure"/>, or <see langword="null"/> for a refusal.</returns>
    public static Exception? Of(Exception failure, out string? detail)
    {
        for (Exception? cause = failure; cause is not null; cause = cause.InnerException)
        {
            if (cause is not ZabbixRefusedException) continue;
            detail = failure.Message;
            return null;
        }
        detail = null;
        return failure;
    }
}
