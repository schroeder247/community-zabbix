// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.ServiceProcess;

namespace WindowsServices;

/// <summary>
/// Restarts a Windows service through the service control manager, with no shell and no process. It
/// refuses a service that running services depend on, stops the service without stopping them, and
/// starts it again, all within the budget. It never kills a process.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ServiceRestarter : IServiceRestarter
{
    /// <inheritdoc/>
    /// <remarks>
    /// ServiceController waits by blocking, so a restart runs on a pool thread of its own, never
    /// the check's.
    /// </remarks>
    public Task<string> RestartAsync(string service, TimeSpan budget)
        => Task.Run(() => Restart(service, budget));

    private static string Restart(string name, TimeSpan budget)
    {
        try
        {
            return RestartOrThrow(name, budget);
        }
        catch (Win32Exception failure)
        {
            throw new InvalidOperationException(
                $"{name} was not restarted: {failure.Message}",
                failure);
        }
        catch (InvalidOperationException failure)
            when (failure.InnerException is Win32Exception reason)
        {
            // ServiceController says what it couldn't do, and Windows says why.
            throw new InvalidOperationException(
                $"{name} was not restarted: {failure.Message} {reason.Message}",
                failure);
        }
    }

    private static string RestartOrThrow(string name, TimeSpan budget)
    {
        long started = Stopwatch.GetTimestamp();
        using var service = new ServiceController(name);
        ServiceControllerStatus status = service.Status;
        if (status == ServiceControllerStatus.Running)
        {
            // Stop(stopDependentServices: false) fails on them too; asking first says which they
            // are.
            string[] dependents = RunningDependents(service);
            if (dependents.Length > 0)
            {
                throw new InvalidOperationException(
                    $"{name} was not restarted: {string.Join(", ", dependents)} depend on it and are running.");
            }
            service.Stop(stopDependentServices: false);
            Wait(
                service,
                ServiceControllerStatus.Stopped,
                budget,
                Stopwatch.GetElapsedTime(started));
        }
        else if (status != ServiceControllerStatus.Stopped)
        {
            throw new InvalidOperationException(
                $"{name} was not restarted: it is {status}, and a restart starts from running or stopped.");
        }

        service.Start();
        Wait(service, ServiceControllerStatus.Running, budget, Stopwatch.GetElapsedTime(started));
        return status == ServiceControllerStatus.Running
            ? $"{name} restarted."
            : $"{name} was stopped, and started.";
    }

    private static void Wait(
        ServiceController service,
        ServiceControllerStatus status,
        TimeSpan budget,
        TimeSpan spent)
    {
        TimeSpan left = budget - spent;
        try
        {
            service.WaitForStatus(status, left > TimeSpan.Zero ? left : TimeSpan.Zero);
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            service.Refresh();
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"{service.ServiceName} was not {status} within the restart's {budget.TotalSeconds:0} s: it is {service.Status}."));
        }
    }

    private static string[] RunningDependents(ServiceController service)
    {
        ServiceController[] dependents = service.DependentServices;
        try
        {
            return
            [
                .. dependents
                    .Where(dependent => dependent.Status != ServiceControllerStatus.Stopped)
                    .Select(dependent => dependent.ServiceName)
            ];
        }
        finally
        {
            foreach (ServiceController dependent in dependents)
                dependent.Dispose();
        }
    }
}
