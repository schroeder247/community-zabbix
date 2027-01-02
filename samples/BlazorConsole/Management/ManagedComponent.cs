// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net.Sockets;
using Community.Zabbix;

namespace BlazorConsole.Management;

/// <summary>
/// One agent or proxy: its settings, and the SDK's object while it runs. The settings are fixed
/// when that object is built, so new settings mean a new one: it's built first, which checks the
/// settings, and only then does the one that runs stop.
/// </summary>
public sealed class ManagedComponent(ComponentFactory factory, ComponentSettings settings)
{
    /// <summary>Gets its settings.</summary>
    public ComponentSettings Settings { get; private set; } = settings;

    /// <summary>
    /// Gets the agent or proxy that runs, or <see langword="null"/> when none does.
    /// </summary>
    public ZabbixComponent? Current { get; private set; }

    /// <summary>Gets why it doesn't run, when it isn't because a person stopped it.</summary>
    public string? Failure { get; private set; }

    /// <summary>Gets what it did.</summary>
    public ComponentActivity Activity { get; } = new();

    /// <summary>Gets the page about it.</summary>
    public string Path => $"/{Settings.Kind}/{Uri.EscapeDataString(Settings.Name)}";

    /// <summary>Gets the SDK's status for each server it reports to, or its only one.</summary>
    public IReadOnlyList<ZabbixComponentStatus> Statuses => Current switch
    {
        ZabbixActiveAgent agent => agent.Statuses,
        ZabbixPushAgent agent => agent.Statuses,
        ZabbixPassiveAgent agent => [agent.Status],
        ZabbixActiveProxy proxy => [proxy.Status],
        ZabbixPassiveProxy proxy => [proxy.Status],
        _ => [],
    };

    /// <summary>Gets the keys it answers, when it's an agent that answers any.</summary>
    public ZabbixItemDictionary? Items => Current switch
    {
        ZabbixActiveAgent agent => agent.Items,
        ZabbixPassiveAgent agent => agent.Items,
        _ => null,
    };

    /// <summary>Gets what the server told it to collect, when it's a proxy.</summary>
    public ZabbixProxyConfiguration? Configuration => Current switch
    {
        ZabbixActiveProxy proxy => proxy.Configuration,
        ZabbixPassiveProxy proxy => proxy.Configuration,
        _ => null,
    };

    /// <summary>Gets the values that wait for the server, when it's a proxy.</summary>
    public ZabbixStore<ZabbixValue>? Store => Current switch
    {
        ZabbixActiveProxy proxy => proxy.Store,
        ZabbixPassiveProxy proxy => proxy.Store,
        _ => null,
    };

    /// <summary>Gets its port, when it opens one.</summary>
    public ZabbixListener? Listener => Current switch
    {
        ZabbixPassiveAgent agent => agent.Listener,
        ZabbixActiveProxy proxy => proxy.Listener,
        ZabbixPassiveProxy proxy => proxy.Listener,
        _ => null,
    };

    /// <summary>Gets a value indicating whether the server asked it to hold its values.</summary>
    public bool IsHeld
        => Current is ZabbixActiveProxy { IsHeld: true } or ZabbixPassiveProxy { IsHeld: true };

    /// <summary>Gets the number of values that wait for a server.</summary>
    public int WaitingCount => Statuses.Sum(status => status.Stored + status.Held);

    /// <summary>Gets the number of values the servers took since it started.</summary>
    public long DeliveredCount => Statuses.Sum(status => status.DeliveredCount);

    /// <summary>
    /// Applies settings: runs with them, or checks them when it's to stay stopped.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>Why they were refused, or <see langword="null"/> when they're in force. After a
    /// refusal what ran before runs again.</returns>
    public async Task<string?> ApplyAsync(ComponentSettings settings)
    {
        if (settings == Settings with { Runs = false })
        {
            await StopAsync(); // nothing to check, so nothing can keep it running
            (Settings, Failure) = (settings, null);
            return null;
        }

        ComponentSettings before = Settings;
        bool wasRunning = Current is not null;
        try
        {
            // What the SDK refuses is found here, while the one that runs still does.
            ZabbixComponent next = factory.Build(settings, Activity);
            await StopAsync(); // it frees the port, which the next one may use
            if (settings.Runs)
                await RunAsync(next);
            else
                await next.DisposeAsync();
            Settings = settings;
            Failure = null;
            return null;
        }
        catch (Exception refused) when (IsRefusal(refused))
        {
            string why = Explain(refused);
            if (Current is not null)
                return why;
            if (wasRunning)
                await RestoreAsync(before); // a port in use shows only at the start
            else if (settings.Runs)
                Failure = why;
            return why;
        }
    }

    /// <summary>
    /// Stops it, if it runs. It sends what it holds first, for as long as its drain timeout.
    /// </summary>
    /// <returns>A task that ends when it has stopped.</returns>
    public async Task StopAsync()
    {
        if (Current is not { } component)
            return;
        Current = null;
        await component.DisposeAsync();
    }

    private async Task RestoreAsync(ComponentSettings before)
    {
        try
        {
            await RunAsync(factory.Build(before, Activity));
        }
        catch (Exception refused) when (IsRefusal(refused))
        {
            Failure = Explain(refused);
        }
    }

    private async Task RunAsync(ZabbixComponent component)
    {
        Activity.Restart();
        try
        {
            await component.StartAsync();
        }
        catch
        {
            await component.DisposeAsync();
            throw;
        }

        Current = component;
    }

    // What a person can put right: an option the SDK refuses, a port another program holds.
    private static bool IsRefusal(Exception failure)
        => failure is InvalidOperationException
            or ArgumentException
            or FormatException
            or IOException
            or SocketException;

    private static string Explain(Exception failure)
        => failure.InnerException is SocketException socket ? socket.Message : failure.Message;
}
