// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Sends a group's hosts to the proxy that monitors them (<c>dc_get_host_redirect</c>): an agent or a sender that reaches
/// this proxy for a host another proxy of its group monitors is answered with that proxy's address, and the agent goes there
/// until it is told otherwise. When this proxy monitors the host but has lost the server for one and a half failover periods,
/// the group has taken the host elsewhere, so the agent is told to forget its redirect and ask its own list again.
/// </summary>
/// <param name="name">This proxy's name as the server knows it.</param>
/// <param name="time">The clock.</param>
internal sealed class ZabbixProxyRedirects(Func<string> name, TimeProvider time)
{
    /// <summary>How long a host that was told to reset is left alone: upstream's five minutes.</summary>
    internal static TimeSpan ResetEvery { get; } = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, long> _resets = new(StringComparer.Ordinal);
    private long _online = time.GetTimestamp();

    /// <summary>The server answered this proxy, or asked it for something: it is online as the group counts it.</summary>
    public void Online() => Interlocked.Exchange(ref _online, time.GetTimestamp());

    /// <summary>The reply that sends a host elsewhere, or empty when it is to be served here.</summary>
    /// <param name="host">The host a request names.</param>
    /// <param name="config">The configuration held, with the group's map.</param>
    /// <param name="security">How the request's connection is protected: a host the map doesn't let connect so is told nothing.</param>
    /// <returns><c>{"response":"failed","redirect":{…}}</c>, or empty.</returns>
    public ReadOnlyMemory<byte> For(string host, ZabbixProxyConfiguration config, ZabbixConnectionSecurity security)
    {
        ZabbixProxyGroupMap map = config.Group;
        if (map.Find(host) is not { } assigned || !map.Proxies.TryGetValue(assigned.ProxyId, out ZabbixProxyGroupMap.Member? proxy)) return default;
        if (string.Equals(proxy.Name, name(), StringComparison.Ordinal)) return IsResetDue(host, map) ? Reply(null, 0) : default;
        if (ZabbixProxyAdmission.GetConnectionRefusalReason(assigned.Host, security) is not null) return default;
        return AddressOf(proxy, config) is { } address ? Reply(address, assigned.Revision) : default;
    }

    private bool IsResetDue(string host, ZabbixProxyGroupMap map)
    {
        long now = time.GetTimestamp();
        if (time.GetElapsedTime(Interlocked.Read(ref _online), now) < map.FailoverDelay * 1.5)
        {
            _ = _resets.TryRemove(host, out _);
            return false;
        }
        if (_resets.TryGetValue(host, out long last) && time.GetElapsedTime(last, now) < ResetEvery) return false;
        _resets[host] = now;                                                                 // only the map's hosts, so as many at most
        return true;
    }

    // host, host:port or [address]:port, as a ServerActive element is written; nothing for a proxy with no address, or a
    // port that is a macro nobody defines.
    private static string? AddressOf(ZabbixProxyGroupMap.Member proxy, ZabbixProxyConfiguration config)
    {
        if (proxy.Address.Length == 0) return null;
        string port = config.ResolveGlobalMacros(proxy.Port);
        if (port.Length == 0) return proxy.Address;
        if (!ushort.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out ushort number)) return null;
        return string.Create(CultureInfo.InvariantCulture,
            $"{(IPAddress.TryParse(proxy.Address, out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{proxy.Address}]" : proxy.Address)}:{number}");
    }

    private static ReadOnlyMemory<byte> Reply(string? address, long revision)
    {
        var buffer = new ArrayBufferWriter<byte>(96);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("response"u8, "failed"u8);
            writer.WriteStartObject("redirect"u8);
            if (address is null)
            {
                writer.WriteBoolean("reset"u8, true);
            }
            else
            {
                writer.WriteNumber("revision"u8, revision);
                writer.WriteString("address"u8, address);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return buffer.WrittenMemory;
    }
}
