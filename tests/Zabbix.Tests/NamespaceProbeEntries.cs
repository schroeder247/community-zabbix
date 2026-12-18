// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Tests.NamespaceProbes;
using Microsoft.Extensions.DependencyInjection;

namespace Community.Zabbix.Tests;

/// <summary>
/// A root entry point for the namespace rules' negative case: its handler names a task and a result, its options are
/// configured through a lambda, and a record arrives through a channel, all from a layer namespace.
/// </summary>
internal static class NamespaceProbeEntries
{
    public static IServiceCollection AddProbe(this IServiceCollection services, Func<ProbeTask, CancellationToken, ValueTask<ProbeResult?>> handler,
        Action<ProbeOptions> configure, System.Threading.Channels.ChannelWriter<ProbeRecord> records) => services;
}

/// <summary>A root type a caller builds: its constructor and its settable property name layer types; its read-only one doesn't.</summary>
internal sealed class NamespaceProbePage
{
    public NamespaceProbePage(IReadOnlyList<ProbeRow> rows) => Rows = rows;

    public IReadOnlyList<ProbeRow> Rows { get; }

    public IProgress<ProbeProgress>? Progress { get; init; }

    public ProbeSeen? Seen { get; }
}
