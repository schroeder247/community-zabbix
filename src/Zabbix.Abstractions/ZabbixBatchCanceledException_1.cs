// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// The exception that is thrown when the caller cancels a call split into batches after the run began:
/// <see cref="Succeeded"/>, <see cref="Failed"/>, <see cref="Unconfirmed"/> and <see cref="NotSent"/> are the objects given
/// (ids or requests), in their order. Sending <see cref="Unconfirmed"/> and <see cref="NotSent"/> again, once the
/// unconfirmed ones are checked, finishes the run.
/// </summary>
/// <typeparam name="TItem">What the call took a list of: an id type, or a request type.</typeparam>
public sealed class ZabbixBatchCanceledException<TItem> : ZabbixBatchCanceledException
{
    /// <summary>Initializes the exception with no detail.</summary>
    public ZabbixBatchCanceledException()
    {
    }

    /// <summary>Initializes the exception with a message.</summary>
    /// <param name="message">The message, which says what the batches sent before the cancellation.</param>
    public ZabbixBatchCanceledException(string? message) : base(message)
    {
    }

    /// <summary>Initializes the exception with a message and the cancellation a batch threw.</summary>
    /// <param name="message">The message, which says what the batches sent before the cancellation.</param>
    /// <param name="innerException">The cancellation a batch threw.</param>
    public ZabbixBatchCanceledException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>Initializes the exception for a run of <paramref name="method"/> that the caller cancelled.</summary>
    /// <param name="message">The message, which says what the batches sent before the cancellation.</param>
    /// <param name="method">The API method the batches sent, such as <c>host.delete</c>.</param>
    /// <param name="succeeded">The objects whose calls the server answered.</param>
    /// <param name="failures">Each object that failed before the cancellation, with the failure of the call that carried it.</param>
    /// <param name="unconfirmed">The objects of the calls the cancellation interrupted.</param>
    /// <param name="notSent">The objects of the batches that hadn't started.</param>
    /// <param name="answered">The ids the server answered for the calls that succeeded.</param>
    /// <param name="innerException">The cancellation a batch threw.</param>
    /// <param name="cancellationToken">The caller's token, which was cancelled.</param>
    public ZabbixBatchCanceledException(string message, string method, IReadOnlyList<TItem> succeeded, IReadOnlyList<KeyValuePair<TItem, Exception>> failures,
        IReadOnlyList<TItem> unconfirmed, IReadOnlyList<TItem> notSent, IReadOnlyList<ulong> answered, Exception? innerException, CancellationToken cancellationToken)
        : base(message, method, answered, innerException, cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(succeeded);
        ArgumentNullException.ThrowIfNull(failures);
        ArgumentNullException.ThrowIfNull(unconfirmed);
        ArgumentNullException.ThrowIfNull(notSent);
        (Succeeded, Failures, Unconfirmed, NotSent) = (succeeded, failures, unconfirmed, notSent);
        Failed = [.. failures.Select(failure => failure.Key)];
    }

    /// <summary>Gets the objects whose calls the server answered before the cancellation, in order.</summary>
    public IReadOnlyList<TItem> Succeeded { get; } = [];

    /// <summary>Gets the objects whose calls failed before the cancellation, in order.</summary>
    public IReadOnlyList<TItem> Failed { get; } = [];

    /// <summary>Gets each object that failed before the cancellation, in order, with the failure of the call that carried it.</summary>
    public IReadOnlyList<KeyValuePair<TItem, Exception>> Failures { get; } = [];

    /// <summary>
    /// Gets the objects of the batches the cancellation interrupted, in order: a call cancelled after it was sent may have
    /// been carried out without an answer, so read these back before sending them again.
    /// </summary>
    public IReadOnlyList<TItem> Unconfirmed { get; } = [];

    /// <summary>Gets the objects of the batches that hadn't started when the run was cancelled, in order: the server never saw them.</summary>
    public IReadOnlyList<TItem> NotSent { get; } = [];
}
