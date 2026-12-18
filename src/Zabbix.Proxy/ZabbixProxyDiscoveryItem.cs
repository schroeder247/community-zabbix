// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text.Json.Serialization;
using Community.Zabbix.Proxy;

namespace Community.Zabbix;

/// <summary>
/// Represents one row of <c>discovery data</c>, as the wire carries it (<c>process_discovery_data_contents</c>,
/// <c>src/libs/zbxdbwrap/proxy.c</c>).
/// </summary>
/// <remarks>
/// The rows are a protocol, not independent records: for each address, its service rows, then one row with
/// <see cref="NetworkDiscoveryCheckId"/> 0, port 0 and value "" that closes the host; the server processes the services only when that
/// row arrives. Most callers write a <see cref="ZabbixProxyDiscoveredHost"/>, which emits exactly these rows
/// (<see cref="ZabbixProxyDiscovery.WriteAsync(System.Threading.Channels.ChannelWriter{ZabbixProxyDiscoveryItem}, ZabbixProxyDiscoveredHost, CancellationToken)"/>).
/// </remarks>
public sealed record ZabbixProxyDiscoveryItem
{
    /// <summary>Initializes a service's row, or the row that closes a host.</summary>
    /// <param name="clock">When the check ran.</param>
    /// <param name="networkDiscoveryRuleId">The discovery rule (wire tag <c>drule</c>).</param>
    /// <param name="networkDiscoveryCheckId">
    /// The check within the rule (wire tag <c>dcheck</c>); 0 for the row that closes a host, as upstream's proxy writes it.
    /// Always sent: every server refuses a whole <c>proxy data</c> message with a service row that lacks it ("cannot find
    /// pair with name "dcheck"", on 7.0, 7.4 and 8.0).
    /// </param>
    /// <param name="ip">The address checked.</param>
    /// <param name="dns">The name resolved, when the check does that.</param>
    /// <param name="port">The port checked.</param>
    /// <param name="value">What the check returned.</param>
    /// <param name="status">0 up, 1 down (<c>DOBJECT_STATUS_UP</c>/<c>DOWN</c>).</param>
    public ZabbixProxyDiscoveryItem(DateTimeOffset clock, ZabbixNetworkDiscoveryRuleId networkDiscoveryRuleId, ZabbixNetworkDiscoveryCheckId networkDiscoveryCheckId, IPAddress ip, string? dns, int port, string? value, int status)
        : this(clock, networkDiscoveryRuleId, networkDiscoveryCheckId, ip, dns, port, value, status, error: null)
    {
    }

    /// <summary>Initializes a row with an error: a finalized rule's.</summary>
    /// <param name="clock">When the check ran.</param>
    /// <param name="networkDiscoveryRuleId">The discovery rule (wire tag <c>drule</c>).</param>
    /// <param name="networkDiscoveryCheckId">
    /// The check within the rule (wire tag <c>dcheck</c>); 0 for the row that closes a host and for a finalized rule's row, as
    /// upstream's proxy writes them. Always sent: every server refuses a whole <c>proxy data</c> message with a service row that
    /// lacks it ("cannot find pair with name "dcheck"", on 7.0, 7.4 and 8.0).
    /// </param>
    /// <param name="ip">The address checked.</param>
    /// <param name="dns">The name resolved, when the check does that.</param>
    /// <param name="port">The port checked.</param>
    /// <param name="value">What the check returned.</param>
    /// <param name="status">0 up, 1 down (<c>DOBJECT_STATUS_UP</c>/<c>DOWN</c>); 2 is a finalized rule (<c>DOBJECT_STATUS_FINALIZED</c>, <paramref name="error"/> instead of <paramref name="value"/>).</param>
    /// <param name="error">Why a finalized rule stopped, when it did.</param>
    [JsonConstructor]
    public ZabbixProxyDiscoveryItem(DateTimeOffset clock, ZabbixNetworkDiscoveryRuleId networkDiscoveryRuleId, ZabbixNetworkDiscoveryCheckId networkDiscoveryCheckId, IPAddress ip, string? dns, int port, string? value, int status, string? error)
    {
        Clock = clock;
        NetworkDiscoveryRuleId = networkDiscoveryRuleId;
        NetworkDiscoveryCheckId = networkDiscoveryCheckId;
        IP = ip;
        Dns = dns;
        Port = port;
        Value = value;
        Status = status;
        Error = error;
    }

    /// <summary>Gets when the check ran.</summary>
    [JsonPropertyName("clock")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset Clock { get; init; }

    /// <summary>Gets the discovery rule (wire tag <c>drule</c>).</summary>
    [JsonPropertyName("drule")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixNetworkDiscoveryRuleId>))]
    public ZabbixNetworkDiscoveryRuleId NetworkDiscoveryRuleId { get; init; }

    /// <summary>Gets the check within the rule (wire tag <c>dcheck</c>); 0 for the row that closes a host and for a finalized rule's row.</summary>
    [JsonPropertyName("dcheck")]
    [JsonConverter(typeof(ZabbixIdNumberJsonConverter<ZabbixNetworkDiscoveryCheckId>))]
    public ZabbixNetworkDiscoveryCheckId NetworkDiscoveryCheckId { get; init; }

    /// <summary>Gets the address checked.</summary>
    [JsonPropertyName("ip")]
    [JsonConverter(typeof(ZabbixAddressTextConverter))]
    public IPAddress IP { get; init; }

    /// <summary>Gets the name resolved, when the check does that.</summary>
    [JsonPropertyName("dns")]
    public string? Dns { get; init; }

    /// <summary>Gets the port checked.</summary>
    [JsonPropertyName("port")]
    public int Port { get; init; }

    /// <summary>Gets what the check returned.</summary>
    [JsonPropertyName("value")]
    public string? Value { get; init; }

    /// <summary>Gets 0 up, 1 down; 2 for a finalized rule.</summary>
    [JsonPropertyName("status")]
    public int Status { get; init; }

    /// <summary>Gets why a finalized rule stopped, when it did.</summary>
    [JsonPropertyName("error")]
    public string? Error { get; init; }
}
