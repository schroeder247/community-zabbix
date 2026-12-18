// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Community.Zabbix;

/// <summary>
/// What one run of a send loop is given beside its source and its destination: the batching it follows, how it retries a
/// batch, the clock it runs on, where it logs, and who is told what became of each batch. It holds services as well as
/// settings, so it's a run's context rather than options a configuration binds: the settings a configuration binds are its
/// <see cref="Send"/>, a <see cref="ZabbixSendOptions"/>, and its <see cref="Resilience"/>.
/// </summary>
public sealed record ZabbixSendLoopContext
{
    /// <summary>Batching, cadence and the drain window.</summary>
    public ZabbixSendOptions Send { get; init; } = new();

    /// <summary>
    /// How the loop offers a batch again: its <see cref="ZabbixResilienceOptions.Upload"/>, the one role the loop reads.
    /// Unless set, a batch is offered until it's delivered, from 0.5 to 30 seconds with exponential backoff and jitter, as an
    /// agent's loop offers it. A batch the retries run out on is dropped and logged (event 3108).
    /// </summary>
    public ZabbixResilienceOptions Resilience { get; init; } = new();

    /// <summary>The clock the flush cadence, the backoff and the drain window run on.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Where the loop logs its failed deliveries and abandoned values; silent by default.</summary>
    public ILogger Logger { get; init; } = NullLogger.Instance;

    /// <summary>Told what became of every batch and every attempt, when set.</summary>
    public IProgress<ZabbixSendProgress>? Progress { get; init; }
}
