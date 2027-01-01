// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Community.Zabbix;

/// <summary>
/// Represents one call of a <see cref="ZabbixBatch"/>, which has its outcome once the batch was sent: what
/// <see cref="ZabbixBatch.Add(Func{ZabbixClient, Task})"/> returns for a call with no result.
/// <see cref="ZabbixBatchCall{TResult}"/> is the call with a result.
/// </summary>
/// <remarks>
/// It isn't a <see cref="Task"/>: a task awaited before its batch is sent would wait for ever, and reading a call before
/// it has its outcome throws instead. A call that fails before anything is sent (an argument, or a method or field the
/// server's version doesn't have) has its outcome without waiting for the batch's reply.
/// </remarks>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public class ZabbixBatchCall
{
    private ExceptionDispatchInfo? _failure;
    private bool _completed;

    private string DebuggerDisplay
        => Completion is null ? "built for mocking"
            : !Volatile.Read(ref _completed) ? "waiting for its batch"
            : _failure is null ? "succeeded" : $"failed: {_failure.SourceException.GetType().Name}";

    /// <summary>Initializes a call for mocking; every member of a call built this way is to be overridden.</summary>
    protected ZabbixBatchCall()
    {
    }

    /// <summary>A call whose outcome is <paramref name="call"/>'s.</summary>
    /// <param name="call">The call, as the lambda given to the batch returned it.</param>
    internal ZabbixBatchCall(Task call)
    {
        Completion = ObserveAsync(call);
    }

    /// <summary>
    /// Ends when the call has its outcome, never with a failure: the batch waits for it before its
    /// <see cref="ZabbixBatch.SendAsync"/> returns. <see langword="null"/> for a call built for mocking.
    /// </summary>
    internal Task? Completion { get; private protected init; }

    /// <summary>Gets whether the call has its outcome: its batch was sent and answered it, or it failed before anything was sent.</summary>
    /// <value><see langword="true"/> once <see cref="Exception"/> can be read.</value>
    public virtual bool IsCompleted => Completion is null ? throw Mocked() : Volatile.Read(ref _completed);

    /// <summary>
    /// Gets what the call failed with: the exception it would have thrown sent on its own, such as the
    /// <see cref="ZabbixApiException"/> of its error object, or <see langword="null"/> when it succeeded.
    /// </summary>
    /// <value>The call's failure, or <see langword="null"/>.</value>
    /// <exception cref="InvalidOperationException">The call has no outcome yet: its batch wasn't sent.</exception>
    public virtual Exception? Exception
    {
        get
        {
            ThrowIfWaiting();
            return _failure?.SourceException;
        }
    }

    /// <summary>Throws the call's failure, as awaiting the call would, after <see cref="ThrowIfWaiting"/>.</summary>
    private protected void ThrowIfFailed() => _failure?.Throw();

    /// <summary>Throws when the call has no outcome yet, so a read never waits on a batch that may never be sent.</summary>
    /// <exception cref="InvalidOperationException">The call was built for mocking, or has no outcome yet.</exception>
    private protected void ThrowIfWaiting()
    {
        if (Completion is null) throw Mocked();
        if (!Volatile.Read(ref _completed)) throw new InvalidOperationException("The call has no outcome yet: send its batch first, with ZabbixBatch.SendAsync.");
    }

    /// <summary>Records the call's outcome: what awaiting it throws, or none.</summary>
    /// <param name="call">The call, ended.</param>
    private protected void Complete(Task call)
    {
        // A faulted call's own exception, as await throws it; a cancelled call's cancellation.
        if (!call.IsCompletedSuccessfully) _failure = ExceptionDispatchInfo.Capture(call.Exception?.InnerException ?? new TaskCanceledException(call));
        Volatile.Write(ref _completed, true);
    }

    private protected static InvalidOperationException Mocked() => new("The call was built for mocking, and this member is not overridden.");

    private async Task ObserveAsync(Task call)
    {
        await call.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Complete(call);
    }
}
