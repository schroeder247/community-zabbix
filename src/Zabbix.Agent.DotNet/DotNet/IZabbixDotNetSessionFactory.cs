// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix.DotNet;

/// <summary>
/// Starts an application's session: the EventPipe session over its port, or a test's fake. The registry's session loop sees
/// only this, so the tests drive the lifecycle without a process.
/// </summary>
internal interface IZabbixDotNetSessionFactory
{
    /// <summary>Starts a session on <paramref name="endpoint"/> as <paramref name="plan"/> says, handing each event to <paramref name="sink"/> on the session's thread.</summary>
    /// <param name="endpoint">The application's port.</param>
    /// <param name="plan">What the session enables.</param>
    /// <param name="sink">Where its events go, one at a time.</param>
    /// <param name="cancellationToken">The registry's stop.</param>
    /// <returns>The running session.</returns>
    Task<IZabbixDotNetSession> StartAsync(ZabbixDotNetEndpoint endpoint, ZabbixDotNetSessionPlan plan, Action<ZabbixDotNetEvent> sink, CancellationToken cancellationToken);
}

/// <summary>One running session.</summary>
internal interface IZabbixDotNetSession : IAsyncDisposable
{
    /// <summary>Completes when the session's stream ends: the process exited, the runtime ended it, or the agent stopped it; faults with what broke it.</summary>
    Task Completion { get; }

    /// <summary>How many events the session's buffer in the application dropped.</summary>
    int EventsLost { get; }

    /// <summary>
    /// Stops the session in the application, so its metrics reference count falls and its aggregation stops, within a
    /// deadline; a process that's gone has nothing to stop.
    /// </summary>
    /// <returns>A task that completes when the session has stopped, or was given up on.</returns>
    Task StopAsync();
}
