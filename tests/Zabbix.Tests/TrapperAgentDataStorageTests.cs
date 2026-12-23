// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading.Channels;
using Community.Zabbix.Listening;
using Community.Zabbix.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Community.Zabbix.Tests;

/// <summary>
/// What a trapper answers an agent whose values it could not store. An agent reads only <c>response</c> and drops what it
/// sent on <c>success</c>, so a value with no room, or one the backend failed on, has to be answered <c>failed</c>, and the
/// agent's session has to stay behind it, or the copy the agent sends again is dropped as a duplicate.
/// <c>sender data</c> keeps the server's answer: <c>zabbix_sender</c> reads the failed count out of a <c>success</c>.
/// </summary>
public sealed class TrapperAgentDataStorageTests
{
    private const string Token = "0123456789abcdef0123456789abcdef";

    private static readonly byte[] FourById = Frame(Token, 1, 2, 3, 4);

    private static byte[] Frame(string session, params int[] ids)
        => System.Text.Encoding.UTF8.GetBytes($$"""{"request":"agent data","session":"{{session}}","host":"web01","version":"7.0.0","data":[{{string.Join(',', ids.Select(id => $$"""{"id":{{id}},"itemid":{{100 + id}},"value":"{{id}}","clock":1700000000,"ns":{{id}}}"""))}}]}""");

    /// <summary>One host, <c>web01</c>, whose item <c>100 + n</c> is the key <c>k{n}</c>, and one session per token.</summary>
    private sealed class Items : IZabbixAgentItems
    {
        private readonly Dictionary<string, ZabbixAgentSession> _sessions = [];

        public ZabbixAgentSession Of(string token) => Session(1, token)!;

        public bool TryGetHost(string host, out ulong hostId)
        {
            hostId = 1;
            return host == "web01";
        }

        public bool TryGetItem(ulong itemId, [NotNullWhen(true)] out string? host, out ZabbixItemKey key)
        {
            host = "web01";
            key = ZabbixItemKey.Parse($"k{itemId - 100}");
            return true;
        }

        public ZabbixAgentSession? Session(ulong hostId, string session)
        {
            if (!_sessions.TryGetValue(session, out ZabbixAgentSession? held)) _sessions[session] = held = new ZabbixAgentSession();
            return held;
        }

        public ReadOnlyMemory<byte> Redirect(string host) => default;

        public void LogRead(ulong itemId, ZabbixLogDetails log, ZabbixClock clock, bool alone) { }
    }

    private static (string Response, string Info) Read(ReadOnlyMemory<byte> reply)
    {
        using JsonDocument answer = JsonDocument.Parse(reply);
        return (answer.RootElement.GetProperty("response").GetString()!, answer.RootElement.GetProperty("info").GetString()!);
    }

    private static List<string> Drain(ZabbixStore<ZabbixValue> store)
    {
        var keys = new List<string>();
        while (store.TryLease(out ZabbixStoreEntry<ZabbixValue> entry))
        {
            keys.Add(entry.Record.Key.ToString());
            store.Acknowledge(entry.Sequence);
        }
        return keys;
    }

    [Theory]
    [InlineData(BoundedChannelFullMode.Wait)]
    [InlineData(BoundedChannelFullMode.DropWrite)]
    public async Task Agent_data_a_full_store_did_not_keep_is_answered_failed_and_is_taken_when_the_agent_sends_it_again(BoundedChannelFullMode mode)
    {
        await using var store = new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { MaxItems = 2, FullMode = mode });
        var items = new Items();
        var trapper = new ZabbixTrapper(store, items, loggers: null, time: null, meters: null);

        (string response, string info) = Read(await trapper.Handler(new ZabbixRequest(FourById, null), TestContext.Current.CancellationToken));

        Assert.Equal("failed", response);                                                     // "success" has the agent drop values 3 and 4, which no one holds
        Assert.StartsWith("processed: 2; failed: 2; total: 4;", info, StringComparison.Ordinal);
        Assert.Equal(2, items.Of(Token).LastId);                                              // only over what was stored: 3 and 4 are not duplicates when they come again
        Assert.Equal(["k1", "k2"], Drain(store));

        (string again, string counted) = Read(await trapper.Handler(new ZabbixRequest(FourById, null), TestContext.Current.CancellationToken));

        Assert.Equal("success", again);
        Assert.StartsWith("processed: 2; failed: 2; total: 4;", counted, StringComparison.Ordinal);   // 1 and 2 are duplicates now
        Assert.Equal(4, items.Of(Token).LastId);
        Assert.Equal(["k3", "k4"], Drain(store));                                             // each value stored once
    }

    [Fact]
    public async Task Agent_data_a_faulting_backend_did_not_commit_is_answered_failed_and_leaves_the_session_where_it_was()
    {
        var logs = new FakeLogCollector();
        using var loggers = new SingleLoggerFactory(new FakeLogger(logs));
        await using var store = new ListBackedStore<ZabbixValue> { FailAppends = true };
        var items = new Items();
        var trapper = new ZabbixTrapper(store, items, loggers, time: null, meters: null);

        (string response, _) = Read(await trapper.Handler(new ZabbixRequest(FourById, null), TestContext.Current.CancellationToken));

        Assert.Equal("failed", response);
        Assert.Equal(0, items.Of(Token).LastId);
        Assert.Contains(logs.GetSnapshot(), record => record.Id.Id == 6102);                  // the fault itself
        Assert.Contains(logs.GetSnapshot(), record => record.Id.Id == 6104 && record.Level == LogLevel.Warning);

        store.FailAppends = false;                                                            // the database is back: the agent's next send is taken whole
        (string again, string counted) = Read(await trapper.Handler(new ZabbixRequest(FourById, null), TestContext.Current.CancellationToken));

        Assert.Equal("success", again);
        Assert.StartsWith("processed: 4; failed: 0;", counted, StringComparison.Ordinal);
        Assert.Equal(4, items.Of(Token).LastId);
        Assert.Equal(4, store.Rows.Count);
    }

    [Fact]
    public async Task Agent_data_a_rule_refused_is_final_so_the_frame_is_still_answered_success()
    {
        // Sending a value again does not change a rule: answered failed, the agent would re-send it for ever.
        await using var store = new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { Admit = value => value.Key.ToString() != "k2" });
        var items = new Items();
        var trapper = new ZabbixTrapper(store, items, loggers: null, time: null, meters: null);

        (string response, string info) = Read(await trapper.Handler(new ZabbixRequest(FourById, null), TestContext.Current.CancellationToken));

        Assert.Equal("success", response);
        Assert.StartsWith("processed: 3; failed: 1;", info, StringComparison.Ordinal);
        Assert.Equal(4, items.Of(Token).LastId);
        Assert.Equal(["k1", "k3", "k4"], Drain(store));
    }

    [Fact]
    public async Task Agent_data_by_host_and_key_that_a_full_writer_did_not_take_is_answered_failed()
    {
        // An agent before 4.4, or any agent over a trapper that holds no configuration: no session to move, same answer.
        Channel<ZabbixValue> edge = Channel.CreateBounded<ZabbixValue>(1);
        var trapper = new ZabbixTrapper(edge.Writer);
        byte[] frame = """{"request":"agent data","data":[{"host":"web01","key":"a","value":"1"},{"host":"web01","key":"b","value":"2"}]}"""u8.ToArray();

        (string response, string info) = Read(await trapper.Handler(new ZabbixRequest(frame, null), TestContext.Current.CancellationToken));

        Assert.Equal("failed", response);
        Assert.StartsWith("processed: 1; failed: 1;", info, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(BoundedChannelFullMode.Wait)]
    [InlineData(BoundedChannelFullMode.DropWrite)]
    public async Task Sender_data_a_full_store_did_not_keep_is_still_answered_success_with_the_failed_count(BoundedChannelFullMode mode)
    {
        // zabbix_sender reads "failed: N" out of a success and exits 2; a failed response is a different error to it.
        await using var store = new ZabbixMemoryStore<ZabbixValue>(new ZabbixStorePolicy<ZabbixValue> { MaxItems = 1, FullMode = mode });
        var trapper = new ZabbixTrapper(store);
        byte[] frame = """{"request":"sender data","data":[{"host":"web01","key":"a","value":"1"},{"host":"web01","key":"b","value":"2"},{"host":"web01","key":"c","value":"3"}]}"""u8.ToArray();

        (string response, string info) = Read(await trapper.Handler(new ZabbixRequest(frame, null), TestContext.Current.CancellationToken));

        Assert.Equal("success", response);
        Assert.StartsWith("processed: 1; failed: 2; total: 3;", info, StringComparison.Ordinal);
    }

    /// <summary>A durable writer whose every write but the first waits for <see cref="Release"/> and then throws, each on a thread of its own.</summary>
    private sealed class FaultingTogether : ChannelWriter<ZabbixValue>, IZabbixDurableWriter<ZabbixValue>
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _writes;

        public int Waiting;

        public void Release() => _release.SetResult();

        public override bool TryWrite(ZabbixValue item) => false;

        public override ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public async ValueTask<ZabbixDurableWrite> TryWriteDurablyAsync(ZabbixValue item, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _writes) == 1) return ZabbixDurableWrite.Kept;
            Interlocked.Increment(ref Waiting);
            await _release.Task.ConfigureAwait(false);
            await Task.Yield();
            throw new IOException("No space left on device");
        }
    }

    [Fact]
    public async Task Writes_of_one_frame_that_fault_at_once_are_each_counted_in_the_fault_log()
    {
        const int rows = 5_000;
        var logs = new FakeLogCollector();
        using var loggers = new SingleLoggerFactory(new FakeLogger(logs));
        var writer = new FaultingTogether();
        var trapper = new ZabbixTrapper(writer, loggers, time: null, meters: null);
        byte[] frame = System.Text.Encoding.UTF8.GetBytes($$"""{"request":"sender data","data":[{{string.Join(',', Enumerable.Range(0, rows).Select(i => $$"""{"host":"web01","key":"k{{i}}","value":"1"}"""))}}]}""");

        ValueTask<ReadOnlyMemory<byte>> handling = trapper.Handler(new ZabbixRequest(frame, null), TestContext.Current.CancellationToken);
        using (var failsafe = new CancellationTokenSource(TimeSpan.FromSeconds(30), TimeProvider.System))
        {
            while (Volatile.Read(ref writer.Waiting) != rows - 1)
            {
                failsafe.Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
        }
        writer.Release();
        (string response, string info) = Read(await handling);

        Assert.Equal("success", response);
        Assert.StartsWith($"processed: 1; failed: {rows - 1};", info, StringComparison.Ordinal);
        FakeLogRecord faulted = Assert.Single(logs.GetSnapshot(), record => record.Id.Id == 6102);
        Assert.Equal((rows - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), faulted.GetStructuredStateValue("Failed"));
    }
}
