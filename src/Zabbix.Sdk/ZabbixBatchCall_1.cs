// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// Represents one call of a <see cref="ZabbixBatch"/> with a result, which it has once the batch was sent: what
/// <see cref="ZabbixBatch.Add{TResult}(Func{ZabbixClient, Task{TResult}})"/> returns.
/// </summary>
/// <typeparam name="TResult">The call's result, as the client's method returns it: <c>IReadOnlyList&lt;ZabbixHost&gt;</c> for <c>Hosts.ListAsync</c>.</typeparam>
/// <example>
/// <code language="csharp">
/// await using ZabbixBatch batch = zabbix.CreateBatch();
/// ZabbixBatchCall&lt;IReadOnlyList&lt;ZabbixHostGroup&gt;&gt; groups = batch.Add(z =&gt; z.HostGroups
///     .Where(g =&gt; g.Name == "Linux servers")
///     .ToListAsync());
/// await batch.SendAsync();
/// ZabbixHostGroupId groupId = groups.Value[0].GroupId!.Value;
/// </code>
/// </example>
public class ZabbixBatchCall<TResult> : ZabbixBatchCall
{
    private Result? _result;

    /// <summary>Initializes a call for mocking; every member of a call built this way is to be overridden.</summary>
    protected ZabbixBatchCall()
    {
    }

    /// <summary>A call whose outcome is <paramref name="call"/>'s.</summary>
    /// <param name="call">The call, as the lambda given to the batch returned it.</param>
    internal ZabbixBatchCall(Task<TResult> call)
    {
        Completion = ObserveAsync(call);
    }

    /// <summary>
    /// Gets the call's result, or throws what the call would have thrown sent on its own: the
    /// <see cref="ZabbixApiException"/> of its error object, the <see cref="System.Text.Json.JsonException"/> of a result the
    /// model can't read, or the failure of the batch as a whole.
    /// </summary>
    /// <value>The result the server answered, read as the client's method reads it.</value>
    /// <exception cref="InvalidOperationException">The call has no outcome yet: its batch wasn't sent.</exception>
    public virtual TResult Value
    {
        get
        {
            ThrowIfWaiting();
            ThrowIfFailed();
            return (_result ?? throw new InvalidOperationException("The call succeeded without a result.")).Value;
        }
    }

    private async Task ObserveAsync(Task<TResult> call)
    {
        await ((Task)call).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (call.IsCompletedSuccessfully) _result = new Result(await call.ConfigureAwait(false));      // ended: it returns at once
        Complete(call);
    }

    /// <summary>The result a call succeeded with, kept for <see cref="Value"/>.</summary>
    /// <param name="value">The result the call succeeded with.</param>
    private sealed class Result(TResult value)
    {
        public TResult Value { get; } = value;
    }
}
