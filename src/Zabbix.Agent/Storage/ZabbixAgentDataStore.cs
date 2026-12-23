// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.Metrics;
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Logging;

namespace Community.Zabbix.Storage;

/// <summary>
/// The durable store of an active agent's values, in segment files as <see cref="ZabbixFileStore"/>'s are: one for each
/// destination, in a directory of its own named after it. An active agent's record names its item by the id its server gave
/// it, which a <see cref="ZabbixValue"/> doesn't have, so the two stores share their files' format and not their record.
/// </summary>
internal sealed class ZabbixAgentDataStore : ZabbixPersistentStore<ZabbixAgentDataItem>
{
    private readonly ZabbixSegmentLog<ZabbixAgentDataItem, ZabbixAgentDataSegment> _files;

    public ZabbixAgentDataStore(string directory, ZabbixStorePolicy<ZabbixAgentDataItem> policy, ILoggerFactory? loggers, TimeProvider? time, IMeterFactory? meters)
        : base(policy, loggers, time, meters)
    {
        // Apart from a file store of the same name, a push agent's or a proxy's, which may share the directory.
        Location = ZabbixStoreNames.LocationOf(directory, Name) + "_active";
        _files = new ZabbixSegmentLog<ZabbixAgentDataItem, ZabbixAgentDataSegment>(Location, Name, Logger, ZabbixFileStore.DefaultSegmentSize);
    }

    /// <summary>The directory that holds this store's files.</summary>
    public string Location { get; }

    /// <inheritdoc/>
    protected override ValueTask<int> OpenAsync(CancellationToken cancellationToken) => _files.OpenAsync(cancellationToken);

    /// <inheritdoc/>
    internal override ValueTask OpenAtStartAsync(CancellationToken cancellationToken) => OpenedAsync(cancellationToken);

    /// <inheritdoc/>
    protected override ValueTask<IReadOnlyList<long>> AppendAsync(IReadOnlyList<ZabbixStoreEntry<ZabbixAgentDataItem>> records, CancellationToken cancellationToken)
        => _files.AppendAsync(records, cancellationToken);

    /// <inheritdoc/>
    protected override ValueTask<IReadOnlyList<ZabbixStoreEntry<ZabbixAgentDataItem>>> LoadAfterAsync(long sequence, int count, CancellationToken cancellationToken)
        => _files.LoadAfterAsync(sequence, count, cancellationToken);

    /// <inheritdoc/>
    protected override ValueTask<int> RemoveAsync(long first, long last, CancellationToken cancellationToken) => _files.RemoveAsync(first, last, cancellationToken);

    /// <inheritdoc/>
    protected override async ValueTask DisposeAsyncCore()
    {
        await base.DisposeAsyncCore().ConfigureAwait(false);
        _files.Close();
    }
}
