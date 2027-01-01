// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// A call split into batches had a batch fail: <see cref="Succeeded"/>, <see cref="Failed"/> and <see cref="NotSent"/>
/// are the objects given (ids or requests), in their order.
/// </summary>
/// <typeparam name="TItem">What the call took a list of: an id type, or a request type.</typeparam>
public sealed class ZabbixBatchException<TItem> : ZabbixBatchException
{
    /// <summary>Initializes the exception with no detail.</summary>
    public ZabbixBatchException()
    {
    }

    /// <summary>Initializes the exception with a message.</summary>
    /// <param name="message">The message, which says what the batches sent and how many failed.</param>
    public ZabbixBatchException(string? message) : base(message)
    {
    }

    /// <summary>Initializes the exception with a message and the failure.</summary>
    /// <param name="message">The message, which says what the batches sent and how many failed.</param>
    /// <param name="innerException">The failure of the batch that failed.</param>
    public ZabbixBatchException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>Initializes the exception for a run of <paramref name="method"/> that had a batch fail.</summary>
    /// <param name="message">The message, which says what the batches sent and how many failed.</param>
    /// <param name="method">The API method the batches sent, such as <c>host.delete</c>.</param>
    /// <param name="succeeded">The objects whose calls the server answered.</param>
    /// <param name="failures">Each object that failed, with the failure of the call that carried it; at least one.</param>
    /// <param name="notSent">The objects not sent, because a batch before them failed.</param>
    /// <param name="answered">The ids the server answered for the calls that succeeded.</param>
    public ZabbixBatchException(string message, string method, IReadOnlyList<TItem> succeeded, IReadOnlyList<KeyValuePair<TItem, Exception>> failures, IReadOnlyList<TItem> notSent, IReadOnlyList<ulong> answered)
        : base(message, method, answered, Distinct(failures))
    {
        ArgumentNullException.ThrowIfNull(succeeded);
        ArgumentNullException.ThrowIfNull(notSent);
        (Succeeded, Failures, NotSent) = (succeeded, failures, notSent);
        Failed = [.. failures.Select(failure => failure.Key)];
    }

    /// <summary>Gets the objects whose calls the server answered, in order.</summary>
    public IReadOnlyList<TItem> Succeeded { get; } = [];

    /// <summary>Gets the objects that failed, in order.</summary>
    public IReadOnlyList<TItem> Failed { get; } = [];

    /// <summary>
    /// Gets each object that failed, in order, with the failure of the call that carried it: the objects of one batch
    /// share its failure, and an object the batch was split down to has its own.
    /// </summary>
    public IReadOnlyList<KeyValuePair<TItem, Exception>> Failures { get; } = [];

    /// <summary>Gets the objects that weren't sent, because a batch before them failed, in order.</summary>
    public IReadOnlyList<TItem> NotSent { get; } = [];

    // The failures, each once, in order: AggregateException's InnerExceptions.
    private static List<Exception> Distinct(IReadOnlyList<KeyValuePair<TItem, Exception>> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        return [.. failures.Select(failure => failure.Value).Distinct(ReferenceEqualityComparer.Instance).Cast<Exception>()];
    }
}
