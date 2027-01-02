// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;

namespace BlazorConsole.Management;

/// <summary>How an agent or a proxy is doing.</summary>
public enum ComponentHealth
{
    /// <summary>It works.</summary>
    Good,

    /// <summary>It runs, and waits for the server.</summary>
    Waiting,

    /// <summary>It doesn't work, and the text says why.</summary>
    Bad,

    /// <summary>A person stopped it.</summary>
    Stopped,
}

/// <summary>How an agent or a proxy is doing, in a sentence.</summary>
/// <param name="Health">The state.</param>
/// <param name="Text">The sentence.</param>
public sealed record ComponentState(ComponentHealth Health, string Text)
{
    /// <summary>Reads the state from what the SDK reports.</summary>
    /// <param name="component">The agent or proxy.</param>
    /// <returns>The state now.</returns>
    public static ComponentState Of(ManagedComponent component)
    {
        if (component.Current is null)
        {
            return component.Failure is { } why
                ? new(ComponentHealth.Bad, $"Not running. {why}")
                : new(ComponentHealth.Stopped, "Stopped.");
        }

        // An agent with several servers has a status for each: the first that has trouble is the
        // one to show.
        foreach (ZabbixComponentStatus status in component.Statuses)
        {
            string at = component.Statuses.Count > 1 ? $" {status.Name}:" : "";
            if (status.Fault is { } fault)
                return new(ComponentHealth.Bad, $"Has trouble:{at} {fault.Message}");
            if (status.LastRefusal is { } reason)
                return new(ComponentHealth.Bad, $"The server refused it:{at} {reason}");
            if (status.LastRejected is { } rejected && !(status.LastDelivered >= rejected))
            {
                return new(
                    ComponentHealth.Bad,
                    $"The server refused its last values.{at}".TrimEnd(':'));
            }
        }

        return component.Current switch
        {
            ZabbixActiveAgent when component.Statuses.Any(s => s.LastConfigured is null) => new(
                ComponentHealth.Waiting,
                "Waiting for the server's list of items."),
            ZabbixActiveAgent => new(
                ComponentHealth.Good,
                "Running. The server gave it its items."),
            ZabbixPassiveAgent => new(
                ComponentHealth.Good,
                "Running. It answers whoever may poll it."),
            _ when component.Statuses.Any(status => status.Held > 0) => new(
                ComponentHealth.Waiting,
                "The server hasn't taken the newest values yet. They're sent again."),
            ZabbixPushAgent => new(
                ComponentHealth.Good,
                "Running. It sends a value on its schedule."),
            _ when component.IsHeld => new(
                ComponentHealth.Waiting,
                "The server asked it to hold its values for now."),
            _ when component.Configuration is { ConfigurationRevision: 0 } => new(
                ComponentHealth.Waiting,
                "Waiting for the server's configuration. Values are refused until it arrives."),
            _ => new(ComponentHealth.Good, "Running, and configured by the server."),
        };
    }
}
