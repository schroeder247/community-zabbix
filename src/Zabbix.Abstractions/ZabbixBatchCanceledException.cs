// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Diagnostics;

namespace Community.Zabbix;

/// <summary>
/// The exception that is thrown when the caller cancels a call split into batches
/// (<see cref="ZabbixBatchOptions.BatchSize"/>) after the run began. Each batch is a call of its own, so the batches
/// answered before the cancellation stay done; <see cref="ZabbixBatchCanceledException{TItem}"/> names the objects
/// themselves.
/// </summary>
/// <remarks>
/// It is an <see cref="OperationCanceledException"/> whose <see cref="OperationCanceledException.CancellationToken"/> is
/// the caller's, so a <c>catch (OperationCanceledException)</c> still sees the cancellation; it adds what the run came to,
/// as <see cref="TaskCanceledException"/> adds its task. A call that sends everything at once throws the plain
/// <see cref="OperationCanceledException"/>, as every cancelled call does.
/// </remarks>
public abstract class ZabbixBatchCanceledException : OperationCanceledException, IZabbixErrorTyped
{
    /// <summary>Initializes the exception with no detail.</summary>
    protected ZabbixBatchCanceledException()
    {
    }

    /// <summary>Initializes the exception with a message.</summary>
    /// <param name="message">The message, which says what the batches sent before the cancellation.</param>
    protected ZabbixBatchCanceledException(string? message) : base(message)
    {
    }

    /// <summary>Initializes the exception with a message and the cancellation a batch threw.</summary>
    /// <param name="message">The message, which says what the batches sent before the cancellation.</param>
    /// <param name="innerException">The cancellation a batch threw.</param>
    protected ZabbixBatchCanceledException(string? message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>Initializes the exception for a run of <paramref name="method"/>.</summary>
    /// <param name="message">The message, which says what the batches sent before the cancellation.</param>
    /// <param name="method">The API method the batches sent, such as <c>host.delete</c>.</param>
    /// <param name="answered">The ids the server answered for the batches that succeeded, in order.</param>
    /// <param name="innerException">The cancellation a batch threw.</param>
    /// <param name="cancellationToken">The caller's token, which was cancelled.</param>
    private protected ZabbixBatchCanceledException(string message, string method, IReadOnlyList<ulong> answered, Exception? innerException, CancellationToken cancellationToken)
        : base(message, innerException, cancellationToken)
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

    /// <summary>The OpenTelemetry <c>error.type</c>: the cancellation's own, as an unadorned cancellation reports it.</summary>
    string IZabbixErrorTyped.ErrorType => InnerException is { } inner ? ZabbixErrorType.Of(inner) : "System.OperationCanceledException";
}
