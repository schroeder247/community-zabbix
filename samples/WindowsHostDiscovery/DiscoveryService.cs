// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Options;

namespace WindowsHostDiscovery;

/// <summary>
/// The loop: read the directory every poll, and run a pass when something changed or a full read is
/// due.
/// </summary>
internal sealed partial class DiscoveryService(
    IComputerDirectory directory,
    HostSync hosts,
    IOptions<DiscoveryOptions> options,
    TimeProvider time,
    ILogger<DiscoveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DiscoveryOptions settings = options.Value;
        var known = new KnownComputers();
        bool isBehind = false; // Zabbix hasn't got what was read
        long? lastFullRead = null;
        using var timer = new PeriodicTimer(settings.PollInterval, time);
        do
        {
            try
            {
                bool full = lastFullRead is not { } last
                    || time.GetElapsedTime(last) >= settings.FullReadInterval;
                long started = time.GetTimestamp();
                DirectoryRead read = await directory.ReadAsync(full, stoppingToken);
                known.Apply(read);
                if (read.IsFull)
                {
                    lastFullRead = started;
                    LogRead(logger, known.All.Count);
                }

                isBehind |= read.IsFull || read.Changes.Count > 0;
                if (!isBehind)
                    continue;
                await hosts.RunAsync(known.All.Values, stoppingToken);
                isBehind = false;
            }
            catch (Exception failure) when (!stoppingToken.IsCancellationRequested)
            {
                // The directory or Zabbix is away, or refuses the service. A service outlives that:
                // the next poll tries again.
                LogFailed(logger, settings.PollInterval, failure);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(120, LogLevel.Information, "Read {Count} computer(s)")]
    private static partial void LogRead(ILogger logger, int count);

    [LoggerMessage(121, LogLevel.Error, "This pass failed, and the next one starts in {Interval}")]
    private static partial void LogFailed(ILogger logger, TimeSpan interval, Exception failure);
}
