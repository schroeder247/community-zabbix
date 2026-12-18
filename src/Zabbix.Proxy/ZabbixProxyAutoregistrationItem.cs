// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Text.Json.Serialization;
using Community.Zabbix.Proxy;

namespace Community.Zabbix;

/// <summary>One row of <c>auto registration</c>: an unknown active-agent host offered for registration (<c>process_auto_registration_contents</c>).</summary>
public sealed record ZabbixProxyAutoregistrationItem
{
    /// <summary>Initializes a row for an agent that sends no metadata.</summary>
    /// <param name="clock">When the agent was seen.</param>
    /// <param name="hostName">The host name it announced.</param>
    /// <param name="ip">Its address, which the server checks is one.</param>
    /// <param name="dns">Its name, when resolved.</param>
    /// <param name="port">Its agent port; the default (10050) when <see langword="null"/>.</param>
    public ZabbixProxyAutoregistrationItem(DateTimeOffset clock, string hostName, IPAddress? ip, string? dns, int? port)
        : this(clock, hostName, ip, dns, port, hostMetadata: null, connection: null, tlsAccepted: null)
    {
    }

    /// <summary>Initializes a row for an agent that sends its <c>HostMetadata</c>.</summary>
    /// <param name="clock">When the agent was seen.</param>
    /// <param name="hostName">The host name it announced.</param>
    /// <param name="ip">Its address, which the server checks is one.</param>
    /// <param name="dns">Its name, when resolved.</param>
    /// <param name="port">Its agent port; the default (10050) when <see langword="null"/>.</param>
    /// <param name="hostMetadata">Its <c>HostMetadata</c>, when the agent sends one.</param>
    public ZabbixProxyAutoregistrationItem(DateTimeOffset clock, string hostName, IPAddress? ip, string? dns, int? port, string? hostMetadata)
        : this(clock, hostName, ip, dns, port, hostMetadata, connection: null, tlsAccepted: null)
    {
    }

    /// <summary>Initializes a row with how the agent connects and how its connection was protected.</summary>
    /// <param name="clock">When the agent was seen.</param>
    /// <param name="hostName">The host name it announced.</param>
    /// <param name="ip">Its address, which the server checks is one; <see langword="null"/> when <paramref name="connection"/> is <see cref="ZabbixProxyAutoregistrationConnection.Dns"/>.</param>
    /// <param name="dns">Its name, when resolved.</param>
    /// <param name="port">Its agent port; the default (10050) when <see langword="null"/>.</param>
    /// <param name="hostMetadata">Its <c>HostMetadata</c>, when the agent sends one.</param>
    /// <param name="connection">How the server is to reach it: by its address, its name, or either (the row's <c>flags</c>).</param>
    /// <param name="tlsAccepted">How the connection it was seen on was protected.</param>
    [JsonConstructor]
    public ZabbixProxyAutoregistrationItem(DateTimeOffset clock, string hostName, IPAddress? ip, string? dns, int? port, string? hostMetadata, ZabbixProxyAutoregistrationConnection? connection,
        ZabbixTlsConnectMode? tlsAccepted)
    {
        Clock = clock;
        HostName = hostName;
        IP = ip;
        Dns = dns;
        Port = port;
        HostMetadata = hostMetadata;
        Connection = connection;
        TlsAccepted = tlsAccepted;
    }

    /// <summary>Gets when the agent was seen.</summary>
    [JsonPropertyName("clock")]
    [JsonConverter(typeof(ZabbixUnixTimeConverter))]
    public DateTimeOffset Clock { get; init; }

    /// <summary>Gets the host name it announced.</summary>
    [JsonPropertyName("host")]
    public string HostName { get; init; }

    /// <summary>Gets its address; <see langword="null"/> when it connected DNS-only.</summary>
    [JsonPropertyName("ip")]
    [JsonConverter(typeof(ZabbixAddressTextConverter))]
    public IPAddress? IP { get; init; }

    /// <summary>Gets its name, when resolved.</summary>
    [JsonPropertyName("dns")]
    public string? Dns { get; init; }

    /// <summary>Gets its agent port; <see langword="null"/> for the default, 10050.</summary>
    [JsonPropertyName("port")]
    public int? Port { get; init; }

    /// <summary>Gets its <c>HostMetadata</c>, when the agent sends one.</summary>
    [JsonPropertyName("host_metadata")]
    public string? HostMetadata { get; init; }

    /// <summary>Gets how the server is to reach it: by its address, its name, or either (the row's <c>flags</c>).</summary>
    [JsonPropertyName("flags")]
    public ZabbixProxyAutoregistrationConnection? Connection { get; init; }

    /// <summary>Gets how the connection it was seen on was protected: unencrypted, with a pre-shared key, or with certificates.</summary>
    [JsonPropertyName("tls_accepted")]
    public ZabbixTlsConnectMode? TlsAccepted { get; init; }
}
