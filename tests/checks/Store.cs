// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Community.Zabbix.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

// Disposable working directory. The first lease is intentionally left unacknowledged.
var db = $"review-{Guid.NewGuid():N}.db";
ZabbixEntityFrameworkStore<ZabbixValue> Open() =>
    new(o => o.UseSqlite($"Data Source={db}"), new ZabbixStorePolicy<ZabbixValue> { Name = "edge-01" });

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
async Task<long> WriteAndLeaseAsync(string value, string expected)
{
    await using var store = Open();
    await store.WriteAsync(new ZabbixValue("h", "review", value, DateTimeOffset.UnixEpoch), deadline.Token);
    if (!await store.WaitToLeaseAsync(deadline.Token) || !store.TryLease(out var first))
        throw new InvalidOperationException("No lease available");
    if (first.Record.Value != expected)
        throw new InvalidOperationException($"Expected {expected}, got {first.Record.Value} at {first.Sequence}");
    return first.Sequence;
}

try
{
    long first = await WriteAndLeaseAsync("42", "42");
    long replay = await WriteAndLeaseAsync("43", "42");
    if (first != replay) throw new InvalidOperationException("Lease sequence changed on reopen");
    Console.WriteLine("SQLite lease replay passed");
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}
