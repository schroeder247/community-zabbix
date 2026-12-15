// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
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
    /// <param name="succeeded">The objects whose batches the server answered.</param>
    /// <param name="failed">The objects whose batches failed.</param>
    /// <param name="notSent">The objects not sent, because a batch before them failed.</param>
    /// <param name="answered">The ids the server answered for the batches that succeeded.</param>
    /// <param name="innerExceptions">Each failed batch's failure, in order; at least one.</param>
    public ZabbixBatchException(string message, string method, IReadOnlyList<TItem> succeeded, IReadOnlyList<TItem> failed, IReadOnlyList<TItem> notSent, IReadOnlyList<ulong> answered, IReadOnlyList<Exception> innerExceptions)
        : base(message, method, answered, innerExceptions)
    {
        ArgumentNullException.ThrowIfNull(succeeded);
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(notSent);
        (Succeeded, Failed, NotSent) = (succeeded, failed, notSent);
    }

    /// <summary>Gets the objects whose batches the server answered, in order.</summary>
    public IReadOnlyList<TItem> Succeeded { get; } = [];

    /// <summary>Gets the objects whose batches failed, in order.</summary>
    public IReadOnlyList<TItem> Failed { get; } = [];

    /// <summary>Gets the objects that weren't sent, because a batch before them failed, in order.</summary>
    public IReadOnlyList<TItem> NotSent { get; } = [];
}
