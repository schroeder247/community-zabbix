// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// What a named client's last call met, as its transport records it: an answer from the server (a result or an error object,
/// which the check reads for a refused credential), or a failure to get one. The client's health check reads it, so a busy client is checked by its own traffic and only an
/// idle one is probed. A refusal of the client's credential is kept apart from the last call: it stands until a later call
/// that carries the credential succeeds, so neither time nor a call without a credential, the idle probe's, clears it.
/// </summary>
internal sealed class ZabbixClientActivity
{
    private Outcome? _last;
    private Exception? _credentialRefusal;

    /// <summary>The last call's outcome, or <see langword="null"/> before the first.</summary>
    public Outcome? Last => Volatile.Read(ref _last);

    /// <summary>The last refusal of the client's credential, or <see langword="null"/> when none stands.</summary>
    public Exception? CredentialRefusal => Volatile.Read(ref _credentialRefusal);

    /// <summary>Records that the server answered.</summary>
    /// <param name="timestamp">When, from the client's <see cref="TimeProvider.GetTimestamp"/>.</param>
    /// <param name="credentialed">Whether the call carried the client's credential: a method that needs one.</param>
    /// <param name="refusal">The error object it answered with, or <see langword="null"/> for a result.</param>
    public void Answered(long timestamp, bool credentialed, ZabbixApiException? refusal = null)
    {
        Volatile.Write(ref _last, new Outcome(timestamp, null, refusal));
        if (refusal is not null && RefusesCredential(refusal)) Volatile.Write(ref _credentialRefusal, refusal);
        else if (refusal is null && credentialed) Volatile.Write(ref _credentialRefusal, null);
    }

    /// <summary>Records that a call got no answer, or that its credential gave no token.</summary>
    /// <param name="timestamp">When, from the client's <see cref="TimeProvider.GetTimestamp"/>.</param>
    /// <param name="failure">What the caller was given.</param>
    public void Failed(long timestamp, Exception failure)
    {
        Volatile.Write(ref _last, new Outcome(timestamp, failure, null));
        if (RefusesCredential(failure)) Volatile.Write(ref _credentialRefusal, failure);
    }

    // The key under which a failure's Data says the server did answer the call.
    private const string AnswerKey = "Community.Zabbix.Answer";

    /// <summary>
    /// Marks <paramref name="failure"/> as raised over a reply the server did send: one larger than the client holds, or a
    /// result the model couldn't read. The call fails, yet it says nothing against the server's health.
    /// </summary>
    /// <param name="failure">The failure, raised where the reply was in hand.</param>
    public static void MarkAnswer(Exception failure) => failure.Data[AnswerKey] = true;

    /// <summary>Whether <paramref name="failure"/> was raised over a reply the server did send (<see cref="MarkAnswer"/>).</summary>
    /// <param name="failure">What a call failed with.</param>
    /// <returns><see langword="true"/> when the server answered.</returns>
    public static bool IsAnswer(Exception failure) => failure.Data.Contains(AnswerKey);

    /// <summary>
    /// Whether <paramref name="failure"/> refuses the credential itself: an unknown or expired token, a terminated session, a
    /// refused login, or a login that wants a second factor the API can't give. The application can't use the server with it
    /// until the credential is replaced.
    /// </summary>
    /// <param name="failure">What a call failed with.</param>
    /// <returns><see langword="true"/> for a refusal of the credential.</returns>
    public static bool RefusesCredential(Exception failure) => failure switch
    {
        ZabbixApiException { Kind: ZabbixApiErrorKind.NotAuthorized or ZabbixApiErrorKind.SessionTerminated or ZabbixApiErrorKind.TokenExpired or ZabbixApiErrorKind.LoginFailed } => true,
        ZabbixMfaRequiredException => true,
        _ => false,
    };

    /// <summary>One call's outcome.</summary>
    /// <param name="Timestamp">When it ended.</param>
    /// <param name="Failure">What it failed with, or <see langword="null"/> when the server answered.</param>
    /// <param name="Refusal">The error object the server answered with, or <see langword="null"/>.</param>
    public sealed record Outcome(long Timestamp, Exception? Failure, ZabbixApiException? Refusal);
}
