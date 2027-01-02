// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Globalization;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Community.Zabbix;

namespace WindowsServices;

/// <summary>
/// The services as low-level discovery rows, and one service's state, from Windows' service control
/// manager.
/// </summary>
/// <param name="restartable">The services this agent may restart, which their rows mark.</param>
[SupportedOSPlatform("windows")]
internal sealed class ServiceItems(IReadOnlyCollection<string> restartable) : ZabbixItemProvider
{
    // ERROR_SERVICE_DOES_NOT_EXIST: OpenService found no service of that name.
    private const int ServiceDoesNotExist = 1060;

    /// <inheritdoc/>
    public override IReadOnlyList<ZabbixItemDefinition> Items { get; } =
    [
        new(
            "win.service.discovery",
            "Every service as a row: {#SERVICE.NAME}, {#SERVICE.DISPLAYNAME}, {#SERVICE.STARTTYPE}, and {#SERVICE.RESTARTABLE}, 1 when this agent may restart it."),
        new(
            "win.service.state",
            "A service's state as Windows numbers it: 1 stopped, 2 starting, 3 stopping, 4 running, 5 continuing, 6 pausing, 7 paused.")
        {
            TestKey = "win.service.state[EventLog]"
        },
    ];

    /// <inheritdoc/>
    public override ValueTask<ZabbixAgentAnswer> GetValueAsync(
        ZabbixItemKey key,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(key.Name == "win.service.discovery" ? Discover(key) : State(key));

    private ZabbixAgentAnswer Discover(ZabbixItemKey key)
    {
        if (key.Parameters.Count != 0)
            return ZabbixAgentAnswer.NotSupported(key, "The key takes no parameters.");
        ServiceController[] services = ServiceController.GetServices();
        try
        {
            ZabbixDiscovery rows = ZabbixDiscovery.Create(services, service =>
            [
                ("{#SERVICE.NAME}", service.ServiceName),
                ("{#SERVICE.DISPLAYNAME}", service.DisplayName),
                ("{#SERVICE.STARTTYPE}", StartType(service)),
                ("{#SERVICE.RESTARTABLE}", restartable.Contains(
                    service.ServiceName,
                    StringComparer.OrdinalIgnoreCase)
                    ? "1"
                    : "0"),
            ]);
            return ZabbixAgentAnswer.Supported(key, rows.ToString());
        }
        finally
        {
            foreach (ServiceController service in services)
                service.Dispose();
        }
    }

    private static ZabbixAgentAnswer State(ZabbixItemKey key)
    {
        if (key.Parameters.Count != 1 || key[0].Length == 0)
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                "The key takes a service's name: win.service.state[Spooler].");
        }
        using var service = new ServiceController(key[0]);
        try
        {
            return ZabbixAgentAnswer.Supported(
                key,
                ((int)service.Status).ToString(CultureInfo.InvariantCulture));
        }
        catch (InvalidOperationException missing)
            when (missing.InnerException is Win32Exception { NativeErrorCode: ServiceDoesNotExist })
        {
            return ZabbixAgentAnswer.NotSupported(key, $"No service is named {key[0]}.");
        }
        catch (Exception refused) when (IsRefused(refused))
        {
            return ZabbixAgentAnswer.NotSupported(
                key,
                $"Windows doesn't let this agent's account read {key[0]}'s state: {(refused.InnerException ?? refused).Message}");
        }
    }

    // A service whose configuration this account may not read has no start type to show.
    private static string StartType(ServiceController service)
    {
        try
        {
            return service.StartType.ToString();
        }
        catch (Exception refused) when (IsRefused(refused))
        {
            return string.Empty;
        }
    }

    // What the service control manager's refusal looks like: its own error, or a service the
    // account may not open, which ServiceController throws as an InvalidOperationException over
    // that error ("Cannot open 'McmSvc' service on computer '.'", over "Access is denied").
    private static bool IsRefused(Exception failure)
        => failure is Win32Exception
            or InvalidOperationException { InnerException: Win32Exception };
}
