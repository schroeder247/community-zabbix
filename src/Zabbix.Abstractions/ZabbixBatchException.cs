// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix;

/// <summary>
/// A call split into batches (<see cref="ZabbixBatchOptions.BatchSize"/>) had a batch fail. The batches answered stay
/// done; the <see cref="ZabbixBatchOptions.FailurePolicy"/> said whether the later ones ran, and which parts of the failed
/// one were sent again.
/// </summary>
/// <remarks>
/// <para>Each failure, a <see cref="ZabbixApiException"/> when the server refused a batch or a transport failure when it
/// couldn't be asked, is in <see cref="AggregateException.InnerExceptions"/>, once, in the order of the objects.
/// <see cref="ZabbixBatchException{TItem}"/> names the objects themselves: catch it with the item type (an id type
/// such as <c>ZabbixHostId</c> for a delete or a query's action, the request type for a create or an update).</para>
/// <para>A run the caller cancels throws <see cref="ZabbixBatchCanceledException{TItem}"/>, an
/// <see cref="OperationCanceledException"/> that names what the batches before the cancellation came to.</para>
/// </remarks>
public abstract class ZabbixBatchException : AggregateException, IZabbixErrorTyped
{
    /// <summary>Initializes the exception with no detail.</summary>
    protected ZabbixBatchException()
    {
    }

    /// <summary>Initializes the exception with a message.</summary>
    /// <param name="message">The message, which says what the batches sent and how many failed.</param>
    protected ZabbixBatchException(string? message) : base(message)
    {
    }

    /// <summary>Initializes the exception with a message and the failure.</summary>
    /// <param name="message">The message, which says what the batches sent and how many failed.</param>
    /// <param name="innerException">The failure of the batch that failed.</param>
    protected ZabbixBatchException(string? message, Exception? innerException) : base(message, innerException ?? new InvalidOperationException(message))
    {
    }

    /// <summary>Initializes the exception for a run of <paramref name="method"/>.</summary>
    /// <param name="message">The message, which says what the batches sent and how many failed.</param>
    /// <param name="method">The API method the batches sent, such as <c>host.delete</c>.</param>
    /// <param name="answered">The ids the server answered for the batches that succeeded, in order.</param>
    /// <param name="innerExceptions">Each failed batch's failure, in order; at least one.</param>
    private protected ZabbixBatchException(string message, string method, IReadOnlyList<ulong> answered, IReadOnlyList<Exception> innerExceptions)
        : base(message, innerExceptions)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(answered);
        Method = method;
        Answered = answered;
    }

    /// <summary>Gets the API method the batches sent, such as <c>host.delete</c>.</summary>
    public string? Method { get; }

    /// <summary>Gets the ids the server answered for the batches that succeeded, in order: the objects created, changed or deleted.</summary>
    public IReadOnlyList<ulong> Answered { get; } = [];

    /// <summary>The OpenTelemetry <c>error.type</c> of a run of batches: <c>batch_failed</c>.</summary>
    string IZabbixErrorTyped.ErrorType => "batch_failed";
}
