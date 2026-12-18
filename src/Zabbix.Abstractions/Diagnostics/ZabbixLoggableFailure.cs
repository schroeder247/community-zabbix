// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Diagnostics;

/// <summary>
/// What a log site writes for a failure it was handed (docs/design/decisions.md, "Each layer owns its log and telemetry"). A
/// refusal, bare or inside another failure (any of an <see cref="AggregateException"/>'s among them), carries the peer's
/// words in its message, which echo the request's values ("Refusals and failures are two families"): its message is
/// written as a classified detail (<see cref="ZabbixPeerTextAttribute"/>), and the exception object, which a sink renders
/// whole, not at all. Any other failure is written as the exception it is.
/// </summary>
internal static class ZabbixLoggableFailure
{
    /// <summary>Splits <paramref name="failure"/> into what its log site writes.</summary>
    /// <param name="failure">The failure the log site was handed.</param>
    /// <param name="detail">
    /// The refusal's message, to log as <see cref="ZabbixPeerTextAttribute"/>; empty for any other failure, so the event's text
    /// omits it rather than writing "(null)".
    /// </param>
    /// <returns>The exception to log: <paramref name="failure"/>, or <see langword="null"/> for a refusal.</returns>
    public static Exception? Of(Exception failure, out string detail)
    {
        if (HoldsRefusal(failure))
        {
            detail = failure.Message;
            return null;
        }
        detail = "";
        return failure;
    }

    // Its causes, and every failure of an aggregate (whose InnerException is only the first): an observable instrument's
    // callbacks, for one, fail together.
    private static bool HoldsRefusal(Exception? failure) => failure switch
    {
        null => false,
        ZabbixRefusedException => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(HoldsRefusal),
        _ => HoldsRefusal(failure.InnerException),
    };
}
