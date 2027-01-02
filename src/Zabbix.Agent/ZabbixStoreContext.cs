// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix;

/// <summary>
/// Represents what a push agent or a proxy gives the callback that builds its store: <c>UseStore</c>'s and
/// <c>UseHybridStore</c>'s. A store's own constructor takes the last four in this order. A component makes one for
/// each store it builds, and a test of a callback makes its own.
/// </summary>
/// <example>
/// <code language="csharp">
/// ZabbixPushAgent.CreateBuilder("web-01")
///     .UseStore(context =&gt; new ZabbixMemoryStore&lt;ZabbixValue&gt;(
///         context.Policy,
///         context.LoggerFactory,
///         context.TimeProvider,
///         context.MeterFactory));
/// </code>
/// </example>
public sealed class ZabbixStoreContext
{
    /// <summary>Gets the component's container, for a service the store needs.</summary>
    public required IServiceProvider Services { get; init; }

    /// <summary>Gets the store's policy: its name, and the component's cap, full mode and buffer limits.</summary>
    public required ZabbixStorePolicy<ZabbixValue> Policy { get; init; }

    /// <summary>Gets the component's logging.</summary>
    public required ILoggerFactory LoggerFactory { get; init; }

    /// <summary>Gets the component's clock.</summary>
    public required TimeProvider TimeProvider { get; init; }

    /// <summary>Gets the component's meters; <see langword="null"/> when it was given none.</summary>
    public IMeterFactory? MeterFactory { get; init; }
}
