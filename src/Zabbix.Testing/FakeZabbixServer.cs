// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Community.Zabbix.Listening;

namespace Community.Zabbix.Testing;

/// <summary>
/// Represents a Zabbix server on a loopback port, for an agent or a sender under test: it answers <c>sender data</c>,
/// <c>agent data</c> and <c>active checks</c> as the server's trapper does, and records every value it takes. A component
/// reaches it with the verbs it already has: <c>AddServer(server.EndPoint)</c>.
/// </summary>
/// <remarks>
/// <para>
/// The server listens on a port the system picks, so tests run side by side, and lets in loopback peers only. It answers
/// a frame's values with the trapper's own reply, <c>processed: N; failed: M; total: T; seconds spent: S</c>: a value
/// whose item it can't name fails, as the server fails it. An active agent's <c>agent data</c> names each item by the id
/// <c>active checks</c> gave it, so an active agent's items are the ones <see cref="AddItem"/> added; a host given no item
/// gets no checks.
/// </para>
/// <para>
/// A proxy's side of the server, <c>proxy config</c> and <c>proxy data</c>, isn't answered: a request the server doesn't
/// take is refused.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using var server = new FakeZabbixServer();
/// await server.StartAsync();
/// await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01").AddServer(server.EndPoint).Build();
/// </code>
/// </example>
public sealed class FakeZabbixServer : IAsyncDisposable
{
    private const int NotSupported = 1;                                                 // ITEM_STATE_NOTSUPPORTED

    private static readonly ReadOnlyMemory<byte> s_unsupported = Encoding.UTF8.GetBytes("""{"response":"failed","info":"unsupported request"}""");

    // The clock a value without its own is stamped by, and the trapper's "seconds spent" measured on: the system's, as a
    // server's is. A test moves the agent's clock, not the server's.
    private readonly TimeProvider _time = TimeProvider.System;
    private readonly ZabbixListener _listener;
    private readonly Lock _gate = new();
    private readonly List<(ulong Id, string HostName, ZabbixItemKey Key, TimeSpan Delay)> _items = [];
    private readonly List<ZabbixValue> _received = [];
    private readonly Dictionary<string, long> _lastIds = new(StringComparer.Ordinal);

    /// <summary>Initializes a server that isn't listening yet: <see cref="StartAsync"/> starts it.</summary>
    public FakeZabbixServer()
        => _listener = ZabbixListener.CreateBuilder()
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .OnRequest(HandleAsync)
            .Build();

    /// <summary>Gets where the server listens, for a component's <c>AddServer</c>.</summary>
    /// <value>The loopback address and the port the system picked.</value>
    /// <exception cref="InvalidOperationException">The server hasn't started.</exception>
    public DnsEndPoint EndPoint
        => _listener.LocalEndPoints is [IPEndPoint bound, ..]
            ? new DnsEndPoint(bound.Address.ToString(), bound.Port)
            : throw new InvalidOperationException("The server isn't listening: start it first.");

    /// <summary>Gets every value the server took, from senders and agents alike, in the order it took them.</summary>
    /// <value>A copy, taken when it's read.</value>
    public IReadOnlyList<ZabbixValue> Received
    {
        get
        {
            lock (_gate) return [.. _received];
        }
    }

    /// <summary>Adds an active check: an active agent of <paramref name="hostName"/> that asks for its checks gets this item.</summary>
    /// <param name="hostName">The host, as the agent names itself.</param>
    /// <param name="key">The item's key.</param>
    /// <param name="delay">How often the agent collects it; whole seconds, at least one.</param>
    /// <returns>The server.</returns>
    /// <exception cref="ArgumentException"><paramref name="hostName"/> is empty, or <paramref name="key"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="hostName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> is under a second, or not whole seconds.</exception>
    public FakeZabbixServer AddItem(string hostName, ZabbixItemKey key, TimeSpan delay)
    {
        ArgumentException.ThrowIfNullOrEmpty(hostName);
        if (key.Name.Length == 0) throw new ArgumentException("The key is the default value, which names no item.", nameof(key));
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.FromSeconds(1));
        if (delay.Ticks % TimeSpan.TicksPerSecond != 0) throw new ArgumentOutOfRangeException(nameof(delay), delay, "Zabbix gives an active check's delay in whole seconds.");
        lock (_gate) _items.Add(((ulong)_items.Count + 1, hostName, key, delay));
        return this;
    }

    /// <summary>Starts listening, on a loopback port the system picks.</summary>
    /// <param name="cancellationToken">Stops waiting for the listener to bind.</param>
    /// <returns>A task that completes when the server listens: <see cref="EndPoint"/> then says where.</returns>
    public Task StartAsync(CancellationToken cancellationToken = default) => _listener.StartAsync(cancellationToken);

    /// <summary>Stops listening, and closes every connection.</summary>
    /// <returns>A task that completes when the server has stopped.</returns>
    public ValueTask DisposeAsync() => _listener.DisposeAsync();

    private ValueTask<ReadOnlyMemory<byte>> HandleAsync(ZabbixRequest request, CancellationToken cancellationToken)
    {
        long started = _time.GetTimestamp();
        JsonDocument frame;
        try
        {
            frame = JsonDocument.Parse(request.Payload);
        }
        catch (JsonException)
        {
            return ValueTask.FromResult(s_unsupported);
        }

        using (frame)
        {
            JsonElement root = frame.RootElement;
            string? kind = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("request", out JsonElement named) && named.ValueKind == JsonValueKind.String ? named.GetString() : null;
            ReadOnlyMemory<byte> reply = kind switch
            {
                "sender data" or "agent data" => Take(root, started),
                "active checks" => ActiveChecks(root),
                "active check heartbeat" => ReadOnlyMemory<byte>.Empty,             // a notification: the server sends nothing back
                _ => s_unsupported,
            };
            return ValueTask.FromResult(reply);
        }
    }

    // The trapper's reading of a frame's rows (proxy.c, parse_history_data_row_value): a row names its item by host and key,
    // or an agent's by the id its checks gave it, the host being the frame's; clock and ns default to arrival; state 1 makes
    // the value the reason the item isn't supported; and an agent's row whose id its session already sent is a duplicate.
    private ReadOnlyMemory<byte> Take(JsonElement frame, long started)
    {
        if (!frame.TryGetProperty("data", out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
            return Encoding.UTF8.GetBytes("""{"response":"failed","info":"cannot find tag: data"}""");
        string? frameHost = Text(frame, "host");
        string session = Text(frame, "session") ?? string.Empty;
        DateTimeOffset now = _time.GetUtcNow();
        int processed = 0, failed = 0;
        lock (_gate)
        {
            long last = _lastIds.GetValueOrDefault(session);
            foreach (JsonElement row in rows.EnumerateArray())
            {
                if (Read(row, frameHost, last, now) is not (true, var value)) { failed++; continue; }
                processed++;
                if (value is not null) _received.Add(value);
                if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long valueId))
                    _lastIds[session] = Math.Max(_lastIds.GetValueOrDefault(session), valueId);
            }
        }

        double seconds = _time.GetElapsedTime(started).TotalSeconds;
        return Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $$"""{"response":"success","info":"processed: {{processed}}; failed: {{failed}}; total: {{processed + failed}}; seconds spent: {{seconds:F6}}"}"""));
    }

    // Whether the row is taken, and the value it writes: none for a row that carries no value, which the server processes.
    private (bool Taken, ZabbixValue? Value) Read(JsonElement row, string? frameHost, long lastId, DateTimeOffset now)
    {
        if (row.ValueKind != JsonValueKind.Object) return (false, null);
        if (row.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long valueId) && valueId != 0 && valueId <= lastId) return (false, null);
        string? hostName;
        ZabbixItemKey key;
        if (row.TryGetProperty("itemid", out JsonElement itemId) && Unsigned(itemId) is { } assigned)
        {
            (ulong Id, string HostName, ZabbixItemKey Key, TimeSpan Delay) item = _items.Find(candidate => candidate.Id == assigned);
            if (item.Id == 0 || (frameHost is not null && item.HostName != frameHost)) return (false, null);
            (hostName, key) = (item.HostName, item.Key);
        }
        else
        {
            hostName = Text(row, "host");
            if (string.IsNullOrEmpty(hostName) || !ZabbixItemKey.TryParse(Text(row, "key"), out key)) return (false, null);
        }

        if (Text(row, "value") is not { } text) return (true, null);
        DateTimeOffset time = row.TryGetProperty("clock", out JsonElement clock) && clock.TryGetInt64(out long unix)
            ? DateTimeOffset.FromUnixTimeSeconds(unix).AddTicks((row.TryGetProperty("ns", out JsonElement ns) && ns.TryGetInt64(out long nanoseconds) ? nanoseconds : 0) / 100)
            : now;
        bool supported = !(row.TryGetProperty("state", out JsonElement state) && state.TryGetInt32(out int itemState) && itemState == NotSupported);
        return (true, new ZabbixValue(hostName, key, text, time) { IsSupported = supported });
    }

    // The server's answer to an active agent (zbx_get_active_checks): the host's items, each with the id its values carry;
    // none for a host it was given no item for.
    private ReadOnlyMemory<byte> ActiveChecks(JsonElement frame)
    {
        string? hostName = Text(frame, "host");
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            lock (_gate)
            {
                writer.WriteStartObject();
                writer.WriteString("response", "success");
                writer.WriteStartArray("data");
                foreach ((ulong id, string host, ZabbixItemKey key, TimeSpan delay) in _items)
                {
                    if (host != hostName) continue;
                    writer.WriteStartObject();
                    writer.WriteString("key", key.ToString());
                    writer.WriteNumber("itemid", id);
                    writer.WriteString("delay", string.Create(CultureInfo.InvariantCulture, $"{(long)delay.TotalSeconds}s"));
                    writer.WriteNumber("lastlogsize", 0);
                    writer.WriteNumber("mtime", 0);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteNumber("config_revision", _items.Count);
                writer.WriteEndObject();
            }
        }

        return buffer.ToArray();
    }

    // A member's text as the trapper reads it: a string, or a number's or a literal's own text.
    private static string? Text(JsonElement element, string name)
        => !element.TryGetProperty(name, out JsonElement member) ? null
            : member.ValueKind switch
            {
                JsonValueKind.String => member.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => member.GetRawText(),
                _ => null,
            };

    private static ulong? Unsigned(JsonElement element)
        => element.ValueKind == JsonValueKind.Number && element.TryGetUInt64(out ulong number) ? number
            : element.ValueKind == JsonValueKind.String && ulong.TryParse(element.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out number) ? number
            : null;
}
