// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Net.Sockets;

namespace Community.Zabbix.DotNet;

/// <summary>What a registry asks of a process through its port: its facts and name, and whether it still runs. The real probe, or a test's.</summary>
internal interface IZabbixDotNetProbe
{
    /// <summary>The process's facts and its <c>OTEL_SERVICE_NAME</c>, each command within its deadline.</summary>
    /// <param name="endpoint">The port.</param>
    /// <param name="cancellationToken">The registry's stop.</param>
    /// <returns>What the process said.</returns>
    /// <exception cref="ZabbixDotNetIpcException">The runtime answered an error, or broke the protocol.</exception>
    /// <exception cref="IOException">The connection failed.</exception>
    /// <exception cref="SocketException">The socket refused the connection.</exception>
    /// <exception cref="TimeoutException">The process didn't answer within the deadline.</exception>
    Task<ZabbixDotNetProbeResult> ProbeAsync(ZabbixDotNetEndpoint endpoint, CancellationToken cancellationToken);

    /// <summary>Whether the runtime instance <paramref name="cookie"/> still answers at <paramref name="endpoint"/>.</summary>
    /// <param name="endpoint">The port.</param>
    /// <param name="cookie">The runtime instance's cookie, from its first probe.</param>
    /// <param name="cancellationToken">The registry's stop.</param>
    /// <returns>Whether it runs, exited, or can't be told.</returns>
    Task<ZabbixDotNetLiveness> CheckAsync(ZabbixDotNetEndpoint endpoint, Guid cookie, CancellationToken cancellationToken);
}

/// <summary>Whether a runtime still answers at its port.</summary>
internal enum ZabbixDotNetLiveness
{
    /// <summary>It answered, with the same runtime instance.</summary>
    Alive,

    /// <summary>Its port refused the connection, is gone, or another runtime instance answered: the process exited.</summary>
    Exited,

    /// <summary>It didn't answer within the deadline: it may be busy.</summary>
    Unknown,
}

/// <summary>What a probe learned of a process.</summary>
/// <param name="Info">The process's facts.</param>
/// <param name="ServiceName">Its <c>OTEL_SERVICE_NAME</c>.</param>
/// <param name="EnvironmentFailure">Why its environment couldn't be read, when it couldn't: the name then comes from elsewhere.</param>
internal sealed record ZabbixDotNetProbeResult(ZabbixDotNetProcessInfo Info, ZabbixDotNetServiceName ServiceName, Exception? EnvironmentFailure);

/// <summary>
/// The probe over a process's own port (<see cref="ZabbixDotNetIpcClient"/>): each command gets its own deadline on the
/// agent's clock, so a process that accepts and never answers costs a probe that deadline and no more.
/// </summary>
/// <param name="time">The agent's clock.</param>
/// <param name="deadline">How long one command may take: one second in the agent.</param>
internal sealed class ZabbixDotNetIpcProbe(TimeProvider time, TimeSpan deadline) : IZabbixDotNetProbe
{
    /// <inheritdoc/>
    public async Task<ZabbixDotNetProbeResult> ProbeAsync(ZabbixDotNetEndpoint endpoint, CancellationToken cancellationToken)
    {
        ZabbixDotNetProcessInfo info = await WithinAsync(token => ZabbixDotNetIpcClient.ProcessInfoAsync(endpoint, time, token), cancellationToken).ConfigureAwait(false);
        try
        {
            ZabbixDotNetServiceName name = await WithinAsync(token => ZabbixDotNetIpcClient.ServiceNameAsync(endpoint, time, token), cancellationToken).ConfigureAwait(false);
            return new ZabbixDotNetProbeResult(info, name, EnvironmentFailure: null);
        }
        catch (Exception unread) when (unread is IOException or SocketException or TimeoutException)
        {
            // The facts are enough to name the application; the environment is only the preferred name.
            return new ZabbixDotNetProbeResult(info, default, unread);
        }
    }

    /// <inheritdoc/>
    public async Task<ZabbixDotNetLiveness> CheckAsync(ZabbixDotNetEndpoint endpoint, Guid cookie, CancellationToken cancellationToken)
    {
        // A pipe that is gone can't refuse: a client waits for it to appear. The process table answers instead, and its start
        // tells a reused process id from the first.
        if (endpoint.IsPipe) return PipeOwnerRuns(endpoint) ? await AnswersAsync(endpoint, cookie, cancellationToken).ConfigureAwait(false) : ZabbixDotNetLiveness.Exited;
        return await AnswersAsync(endpoint, cookie, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ZabbixDotNetLiveness> AnswersAsync(ZabbixDotNetEndpoint endpoint, Guid cookie, CancellationToken cancellationToken)
    {
        try
        {
            ZabbixDotNetProcessInfo info = await WithinAsync(token => ZabbixDotNetIpcClient.ProcessInfoAsync(endpoint, time, token), cancellationToken).ConfigureAwait(false);
            return info.RuntimeCookie == cookie ? ZabbixDotNetLiveness.Alive : ZabbixDotNetLiveness.Exited;
        }
        catch (SocketException)
        {
            return ZabbixDotNetLiveness.Exited;                                          // refused, or the socket's file is gone
        }
        catch (Exception unclear) when (unclear is IOException or TimeoutException)
        {
            return endpoint.IsPipe || unclear is TimeoutException ? ZabbixDotNetLiveness.Unknown : ZabbixDotNetLiveness.Exited;
        }
    }

    private static bool PipeOwnerRuns(ZabbixDotNetEndpoint endpoint)
    {
        try
        {
            using Process? process = ZabbixDotNetProcesses.Find(endpoint.ProcessId);
            if (process is null) return false;                                           // no such process
            return endpoint.Created is not { } created || new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero) == created;
        }
        catch (Exception unreadable) when (unreadable is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return true;                                                                 // it runs, and its start isn't ours to read
        }
    }

    // One command within the deadline; the deadline's expiry is a TimeoutException, the caller's stop a cancellation.
    private async Task<T> WithinAsync<T>(Func<CancellationToken, Task<T>> command, CancellationToken cancellationToken)
    {
        using var expiry = new CancellationTokenSource(deadline, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, expiry.Token);
        try
        {
            return await command(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException late) when (expiry.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The diagnostics port didn't answer within the probe's deadline.", late);
        }
    }
}
