// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix.Hosting;

/// <summary>
/// What one run of a send loop is given beside its source and its destination: the batching and retry it follows, the
/// clock it runs on, where it logs, and who is told what became of each batch. It holds services as well as settings, so
/// it's a run's context rather than options a configuration binds: the settings a configuration binds are its
/// <see cref="Send"/>, a <see cref="ZabbixSendOptions"/>.
/// </summary>
public sealed record ZabbixSendLoopContext
{
    /// <summary>Batching, cadence, retry and the drain window.</summary>
    public ZabbixSendOptions Send { get; init; } = new();

    /// <summary>The clock the flush cadence, the backoff and the drain window run on.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Where the loop logs its failed deliveries and abandoned values; silent by default.</summary>
    public ILogger Logger { get; init; } = NullLogger.Instance;

    /// <summary>Told what became of every batch and every attempt, when set.</summary>
    public IProgress<ZabbixSendProgress>? Progress { get; init; }
}
