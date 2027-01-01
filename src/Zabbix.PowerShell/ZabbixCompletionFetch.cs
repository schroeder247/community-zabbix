// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.PowerShell.Diagnostics;
using Microsoft.Extensions.Caching.Memory;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The fetch behind every completer that asks the server (<see cref="ZabbixNameCompleter{TEntity}"/>,
/// <see cref="ZabbixItemKeyCompleterAttribute"/>): pairs of a value and what describes it, kept per connection and key in the
/// context's <see cref="IMemoryCache"/> for <see cref="ZabbixCompletion.Lifetime"/>, bounded by
/// <see cref="ZabbixCompletion.Deadline"/> through a <see cref="CancellationTokenSource"/> on the clock, so a slow server
/// costs the user one short pause and the request is cancelled, not abandoned; a failure offers nothing, caches nothing,
/// and is logged (<see cref="ZabbixPowerShellLog.CompletionFailed"/>), surfacing as a warning on the next command.
/// </summary>
internal static class ZabbixCompletionFetch
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The deadline and the pipeline are owned by the fetch and disposed by its continuation when it ends, which may be after this method returns (a completion that gave up at its deadline); the analyzer cannot see the transfer.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs", Justification = "The completer bridge: CompleteArgument is synchronous, so the fetch starts off the calling thread in an execution context of its own (decisions.md, \"Async meets a synchronous contract at three places\").")]
    public static bool TryFetch(ZabbixContext context, ZabbixConnection connection, object key, string what,
        Func<ZabbixClient, CancellationToken, Task<IReadOnlyList<KeyValuePair<string, string>>>> fetchAsync,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IReadOnlyList<KeyValuePair<string, string>>? names)
    {
        var cacheKey = (connection, key);
        if (context.Completions.TryGetValue(cacheKey, out names) && names is not null) return true;
        if (!connection.TryLease())
        {
            names = null;
            return false;
        }

        // The completer contract is synchronous (CompleteArgument returns the results), so the fetch is handed back
        // through the same blocking edge the cmdlets drain (ZabbixPipeline), bounded by the deadline. The fetch does
        // not enter the pipeline: its log lines are nobody's command's, and wait for the next one.
        // On the runspace's clock (ZabbixContext.Time), as every command of the context runs.
        // Owned by the fetch, not by this frame: a completion that gives up at the deadline returns while the fetch is
        // still unwinding its cancelled request, so both are disposed when the fetch ends (below), never under it.
        var deadline = new CancellationTokenSource(ZabbixCompletion.Deadline, context.Time);
        var pipeline = new ZabbixPipeline(verbose: false, debug: false, information: false, warning: false);
        Task fetch = Task.Run(async () =>
        {
            try
            {
                pipeline.Post(new OutputWrite(await fetchAsync(connection.Client, deadline.Token).ConfigureAwait(false)));
            }
            catch (Exception failure) when (Report(connection, what, failure))
            {
                // Reported; no names, nothing cached.
            }
            finally
            {
                connection.Release();
                pipeline.Complete();
            }
        });

        try
        {
            names = Receive(pipeline, deadline.Token);
        }
        finally
        {
            // Whatever ended the wait, the fetch ends with it; it never faults (every failure is reported inside it).
            deadline.Cancel();
            _ = DisposeAfterAsync(fetch, deadline, pipeline);
        }
        if (names is null) return false;
        context.Completions.Set(cacheKey, names, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = ZabbixCompletion.Lifetime, Size = 1 });
        return true;
    }

    // The fetch never faults (every failure is reported inside it), so this awaits its end and nothing else.
    private static async Task DisposeAfterAsync(Task fetch, CancellationTokenSource deadline, ZabbixPipeline pipeline)
    {
        await fetch.ConfigureAwait(false);
        deadline.Dispose();
        pipeline.Dispose();
    }

    private static IReadOnlyList<KeyValuePair<string, string>>? Receive(ZabbixPipeline pipeline, CancellationToken deadline)
    {
        IReadOnlyList<KeyValuePair<string, string>>? names = null;
        try
        {
            foreach (PipelineWrite write in pipeline.Drain(deadline))
            {
                if (write is OutputWrite { Value: IReadOnlyList<KeyValuePair<string, string>> fetched }) names = fetched;
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // Past the deadline: the fetch was cancelled with it; offer nothing now.
        }
        return names;
    }

    private static bool Report(ZabbixConnection connection, string what, Exception failure)
    {
        ZabbixPowerShellLog.CompletionFailed(connection.Log, what, connection.Name, failure);
        return true;
    }
}
