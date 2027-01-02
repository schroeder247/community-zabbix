// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Community.Zabbix.Testing;

/// <summary>
/// Represents a Zabbix server on a loopback port, for an agent or a sender under test: it answers <c>sender data</c>,
/// <c>agent data</c> and <c>active checks</c> as the server's trapper does, and records every value it takes. A component
/// reaches it with the verbs it already has: <c>AddServerActive(server.EndPoint)</c>.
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
/// <para>
/// The server is thread-safe: a test may add items, refuse hosts and read <see cref="Received"/> while agents send to it.
/// </para>
/// <para>
/// Dispose it with <c>await using</c>, which closes its connections and releases the port.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// await using var server = new FakeZabbixServer();
/// await server.StartAsync();
/// await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01")
///     .AddServerActive(server.EndPoint)
///     .Build();
/// </code>
/// </example>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public sealed class FakeZabbixServer : IAsyncDisposable
{
    private string DebuggerDisplay
    {
        get
        {
            lock (_gate) return $"FakeZabbixServer: {_items.Count} items, {_received.Count} values";
        }
    }

    private const int NotSupported = 1;                                                 // ITEM_STATE_NOTSUPPORTED

    private static readonly ReadOnlyMemory<byte> s_unsupported = """{"response":"failed","info":"unsupported request"}"""u8.ToArray();
    private static readonly ReadOnlyMemory<byte> s_noData = """{"response":"failed","info":"cannot find tag: data"}"""u8.ToArray();

    // The clock a value without its own is stamped by, and the trapper's "seconds spent" measured on: the system's, as a
    // server's is, unless the test gives one.
    private readonly TimeProvider _time;
    private readonly ZabbixListener _listener;
    private readonly Lock _gate = new();
    private readonly List<(ulong Id, string HostName, ZabbixItemKey Key, TimeSpan Delay)> _items = [];
    private readonly List<ZabbixValue> _received = [];
    private readonly Dictionary<string, long> _lastIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal);

    /// <summary>Initializes a server on the system's clock that isn't listening yet: <see cref="StartAsync"/> starts it.</summary>
    public FakeZabbixServer()
    {
        _time = TimeProvider.System;
        _listener = Listener();
    }

    /// <summary>
    /// Initializes a server on <paramref name="timeProvider"/>, which isn't listening yet: a value that carries no clock is
    /// stamped by it, and the trapper's "seconds spent" is measured on it. A test that moves an agent's clock can move the
    /// server's with it.
    /// </summary>
    /// <param name="timeProvider">The server's clock, such as a <c>FakeTimeProvider</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    public FakeZabbixServer(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _time = timeProvider;
        _listener = Listener();
    }

    /// <summary>Gets where the server listens, for a component's <c>AddServerActive</c>.</summary>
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

    /// <summary>
    /// Treats <paramref name="hostName"/> from now on as a host the server doesn't know, and answers it as the trapper does:
    /// a sender's values of the host fail, each counted in <c>failed</c> of a <c>"response":"success"</c>, beside the
    /// frame's other values; its agent's <c>agent data</c> is answered <c>"response":"success"</c> with nothing taken, so the
    /// agent doesn't send it again; and its <c>active checks</c> get <c>"response":"failed"</c>. Those two answers carry an
    /// <c>info</c> in the fake's own words that names the host. Nothing it sends is taken.
    /// </summary>
    /// <param name="hostName">The host, as the agent or sender names it.</param>
    /// <returns>The server.</returns>
    /// <exception cref="ArgumentException"><paramref name="hostName"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="hostName"/> is <see langword="null"/>.</exception>
    public FakeZabbixServer Refuse(string hostName)
    {
        ArgumentException.ThrowIfNullOrEmpty(hostName);
        lock (_gate) _refused.Add(hostName);
        return this;
    }

    /// <summary>Starts listening, on a loopback port the system picks.</summary>
    /// <param name="cancellationToken">Stops waiting for the listener to bind.</param>
    /// <returns>A task that completes when the server listens: <see cref="EndPoint"/> then says where.</returns>
    public Task StartAsync(CancellationToken cancellationToken = default) => _listener.StartAsync(cancellationToken);

    /// <summary>Stops listening, and closes every connection.</summary>
    /// <returns>A task that completes when the server has stopped.</returns>
    public ValueTask DisposeAsync() => _listener.DisposeAsync();

    private ZabbixListener Listener()
        => ZabbixListener.CreateBuilder()
            .Listen(IPAddress.Loopback, 0)
            .AllowPeer(IPAddress.Loopback)
            .OnRequest(HandleAsync)
            .Build();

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
            if (Unknown(root, kind) is { } unknown) return ValueTask.FromResult(unknown);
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
    // or an agent's by the id its checks gave it, whichever host that item is of (upstream doesn't compare it with the
    // frame's); a row of a host the server doesn't know fails; clock and ns default to arrival; state 1 makes the value the
    // reason the item isn't supported; and an agent's row whose id its session already sent is a duplicate.
    private ReadOnlyMemory<byte> Take(JsonElement frame, long started)
    {
        if (!frame.TryGetProperty("data", out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
            return s_noData;
        string session = Text(frame, "session") ?? string.Empty;
        DateTimeOffset now = _time.GetUtcNow();
        int processed = 0, failed = 0;
        lock (_gate)
        {
            long last = _lastIds.GetValueOrDefault(session);
            foreach (JsonElement row in rows.EnumerateArray())
            {
                if (Read(row, last, now) is not (true, var value)) { failed++; continue; }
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
    private (bool Taken, ZabbixValue? Value) Read(JsonElement row, long lastId, DateTimeOffset now)
    {
        if (row.ValueKind != JsonValueKind.Object) return (false, null);
        if (row.TryGetProperty("id", out JsonElement id) && id.TryGetInt64(out long valueId) && valueId != 0 && valueId <= lastId) return (false, null);
        string? hostName;
        ZabbixItemKey key;
        if (row.TryGetProperty("itemid", out JsonElement itemId) && Unsigned(itemId) is { } assigned)
        {
            (ulong Id, string HostName, ZabbixItemKey Key, TimeSpan Delay) item = _items.Find(candidate => candidate.Id == assigned);
            if (item.Id == 0) return (false, null);
            (hostName, key) = (item.HostName, item.Key);
        }
        else
        {
            hostName = Text(row, "host");
            if (string.IsNullOrEmpty(hostName) || !ZabbixItemKey.TryParse(Text(row, "key"), out key)) return (false, null);
        }

        if (_refused.Contains(hostName)) return (false, null);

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

    // The trapper's answer to a frame that names a host it doesn't know: active checks fail (zbx_get_active_checks), and an
    // agent's data is answered success with nothing taken (zbx_process_agent_history_data), so the agent doesn't send again
    // what no one will take. Sender data names a host on each row, and Read fails a row of a host the server doesn't know.
    private ReadOnlyMemory<byte>? Unknown(JsonElement frame, string? kind)
    {
        if (kind is not ("active checks" or "agent data") || Text(frame, "host") is not { } hostName) return null;
        lock (_gate)
        {
            if (!_refused.Contains(hostName)) return null;
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("response", kind == "active checks" ? "failed" : "success");
            writer.WriteString("info", $"The fake server doesn't know the host {hostName}.");
            writer.WriteEndObject();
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
