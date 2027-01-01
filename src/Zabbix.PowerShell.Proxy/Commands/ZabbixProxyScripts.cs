// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.PowerShell.Sessions;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// What a proxy session's scriptblocks answer, read the same way for an active and a passive proxy: every object a
/// scriptblock writes is considered, never only the last, and an object of a shape its caller can't take is an error in
/// the session's log (event 14305), never dropped in silence.
/// </summary>
internal static class ZabbixProxyScripts
{
    internal static int ItemCount(ZabbixProxyDataPage page) =>
        (page.History?.Count ?? 0) + (page.Discovery?.Count ?? 0) + (page.Autoregistration?.Count ?? 0)
        + (page.Availability?.Count ?? 0) + (page.Tasks?.Count ?? 0);

    /// <summary>The name a data provider registered without <c>-ProviderName</c> goes by.</summary>
    public const string DefaultProviderName = "Default";

    /// <summary>
    /// A data provider over <paramref name="script"/>: invoked with the configuration held, then
    /// <paramref name="arguments"/>. Everything it writes becomes one page (<see cref="ToPage"/>).
    /// </summary>
    public static ZabbixProxyDataCallback DataProvider(ZabbixScriptRunspace bridge, ZabbixHandlerScript script, IReadOnlyList<object?> arguments, ILogger log, string kind)
        => async (config, cancellationToken) =>
        {
            PSDataCollection<PSObject> output = await bridge.InvokeAsync(script, [config, .. arguments], cancellationToken).ConfigureAwait(false);
            ZabbixProxyDataPage? page = ToPage(output, out IReadOnlyList<string> refused);
            if (refused.Count > 0)
            {
                ZabbixPowerShellLog.HandlerOutputRefused(log, kind, "a data provider wrote " + string.Join(", ", refused)
                    + ": it writes a page (New-ZbxProxyData), history items (New-ZbxProxyHistoryItem), discovery, auto-registration or availability items or task results, or nothing; what it wrote of those was sent");
            }
            return page;
        };

    /// <summary>
    /// One page from everything a provider wrote: each <see cref="ZabbixProxyDataPage"/> merged in, and each bare history,
    /// discovery, auto-registration or availability item or task result (or a list of them) put in its section, in the
    /// order written. <see langword="null"/> when it wrote nothing a page holds.
    /// </summary>
    /// <param name="output">The scriptblock's output.</param>
    /// <param name="refused">The type of each object that is none of those, once each.</param>
    public static ZabbixProxyDataPage? ToPage(IEnumerable<PSObject?> output, out IReadOnlyList<string> refused)
    {
        List<ZabbixProxyHistoryItem> history = [];
        List<ZabbixProxyDiscoveryItem> discovery = [];
        List<ZabbixProxyAutoregistrationItem> autoregistration = [];
        List<ZabbixProxyAvailabilityItem> availability = [];
        List<ZabbixProxyTaskResult> tasks = [];
        List<string> unknown = [];
        void Take(object? value)
        {
            switch (value is PSObject wrapped ? wrapped.BaseObject : value)
            {
                case null:
                    break;
                case ZabbixProxyDataPage page:
                    history.AddRange(page.History ?? []);
                    discovery.AddRange(page.Discovery ?? []);
                    autoregistration.AddRange(page.Autoregistration ?? []);
                    availability.AddRange(page.Availability ?? []);
                    tasks.AddRange(page.Tasks ?? []);
                    break;
                case ZabbixProxyHistoryItem item:
                    history.Add(item);
                    break;
                case ZabbixProxyDiscoveryItem item:
                    discovery.Add(item);
                    break;
                case ZabbixProxyAutoregistrationItem item:
                    autoregistration.Add(item);
                    break;
                case ZabbixProxyAvailabilityItem item:
                    availability.Add(item);
                    break;
                case ZabbixProxyTaskResult item:
                    tasks.Add(item);
                    break;
                // A list written as one object (, $items): its elements, each read the same way.
                case IEnumerable many and not string and not IDictionary:
                    foreach (object? one in many) Take(one);
                    break;
                case { } other:
                    string type = other.GetType().FullName ?? other.GetType().Name;
                    if (!unknown.Contains(type)) unknown.Add(type);
                    break;
            }
        }
        foreach (PSObject? written in output) Take(written);
        refused = unknown;
        var merged = new ZabbixProxyDataPage
        {
            History = history.Count > 0 ? history : null,
            Discovery = discovery.Count > 0 ? discovery : null,
            Autoregistration = autoregistration.Count > 0 ? autoregistration : null,
            Availability = availability.Count > 0 ? availability : null,
            Tasks = tasks.Count > 0 ? tasks : null,
        };
        return merged.IsEmpty ? null : merged;
    }

    /// <summary>
    /// A task handler over <paramref name="script"/>: invoked with the task, then <paramref name="arguments"/>. For a remote
    /// command what it writes, each object on a line of its own as a command's output is, becomes the result's <c>info</c>
    /// (success unless the scriptblock throws, then the failure's message with the failed status). A task with no result in
    /// Zabbix's protocol, such as check-now, runs the scriptblock and reports nothing; its failure is logged.
    /// </summary>
    public static ZabbixProxyTaskCallback TaskHandler(ZabbixScriptRunspace bridge, ZabbixHandlerScript script, IReadOnlyList<object?> arguments, ILogger log, string kind, string session)
        => async (task, cancellationToken) =>
        {
            // Only a remote command has a result in Zabbix's protocol; a check-now task has none (tm_process_check_now).
            bool command = task.Type == ZabbixProxyTaskType.RemoteCommand;
            try
            {
                PSDataCollection<PSObject> output = await bridge.InvokeAsync(script, [task, .. arguments], cancellationToken).ConfigureAwait(false);
                if (!command) return null;
                string?[] lines = [.. output.Where(written => written is not null).Select(written => LanguagePrimitives.ConvertTo<string>(written.BaseObject))];
                string? info = lines.Length == 0 ? null : string.Join('\n', lines);
                return new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, ZabbixProxyTaskResultStatus.Completed, info, task.ParentTaskId ?? 0UL);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                if (command) return new ZabbixProxyTaskResult(ZabbixProxyTaskType.RemoteCommandResult, task.Clock, task.Ttl, ZabbixProxyTaskResultStatus.Failed, failure.Message, task.ParentTaskId ?? 0UL);
                ZabbixPowerShellLog.SessionTickFailed(log, kind, session, failure);
                return null;
            }
        };
}

/// <summary>
/// What the <c>Register-Zbx*Proxy*</c> commands register on a running proxy session, and the <c>Unregister-</c> commands
/// take away: the data providers, each under a name, and the one task handler. The proxy is built once, with a provider
/// and a task handler that answer from here, so a scriptblock registered after the start answers the next exchange.
/// </summary>
internal sealed class ZabbixProxyRegistrations(string sessionKind, string session, string registerTaskCommand)
{
    private readonly Lock _gate = new();
    private readonly List<(string Name, ZabbixProxyDataCallback Provider)> _providers = [];
    private ZabbixProxyTaskCallback? _taskHandler;

    /// <summary>The task handler; <see langword="null"/> when none is registered.</summary>
    public ZabbixProxyTaskCallback? TaskHandler
    {
        get => Volatile.Read(ref _taskHandler);
        set => Volatile.Write(ref _taskHandler, value);
    }

    /// <summary>The names of the registered data providers, in the order they are asked.</summary>
    public IReadOnlyList<string> ProviderNames
    {
        get
        {
            lock (_gate) return [.. _providers.Select(provider => provider.Name)];
        }
    }

    /// <summary>Registers <paramref name="provider"/> under <paramref name="name"/>, in place of the one already under it.</summary>
    public void SetProvider(string name, ZabbixProxyDataCallback provider)
    {
        lock (_gate)
        {
            int at = _providers.FindIndex(held => string.Equals(held.Name, name, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) _providers[at] = (_providers[at].Name, provider);
            else _providers.Add((name, provider));
        }
    }

    /// <summary>Takes the provider under <paramref name="name"/> away; <see langword="false"/> when there is none.</summary>
    public bool RemoveProvider(string name)
    {
        lock (_gate) return _providers.RemoveAll(held => string.Equals(held.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;
    }

    // With no handler registered, a task fails as upstream's does on a proxy that runs no remote commands: the proxy logs
    // it (7018) and reports a remote command back as failed, so the server isn't left waiting for its result.
    public ValueTask<ZabbixProxyTaskResult?> TaskAsync(ZabbixProxyTask task, CancellationToken cancellationToken)
        => TaskHandler is { } handler ? handler(task, cancellationToken)
            : throw new InvalidOperationException($"No task handler is registered on {sessionKind} session '{session}': {registerTaskCommand} runs the server's tasks.");

    // Every registered scriptblock's page, merged as the proxy merges its providers' pages; one that throws is logged and
    // skipped, so it doesn't cost the others theirs.
    public async ValueTask<ZabbixProxyDataPage?> ProvideAsync(ZabbixProxyConfiguration config, Action<Exception> onFailed, CancellationToken cancellationToken)
    {
        IReadOnlyList<ZabbixProxyDataCallback> providers;
        lock (_gate) providers = [.. _providers.Select(provider => provider.Provider)];
        if (providers.Count == 0) return null;
        IReadOnlyList<ZabbixProxyDataPage> pages = await ZabbixProxyDataProviders.AskAsync(providers, config, onFailed, cancellationToken).ConfigureAwait(false);
        return pages.Count == 0 ? null : ZabbixProxyDataProviders.Merge(ZabbixProxyDataPage.Empty, pages);
    }
}
