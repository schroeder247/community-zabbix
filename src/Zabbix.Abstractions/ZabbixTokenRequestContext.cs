// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>What a credential is handed when a token is asked for: the transport (for an anonymous <c>user.login</c>), the method, and the clock.</summary>
public readonly record struct ZabbixTokenRequestContext
{
    /// <summary>Initializes the context of one request.</summary>
    /// <param name="transport">The transport the request will go through.</param>
    /// <param name="method">The method being called.</param>
    /// <param name="time">The clock the transport runs on, for a credential that backs off.</param>
    public ZabbixTokenRequestContext(IZabbixTransport transport, string method, TimeProvider time)
    {
        Transport = transport;
        Method = method;
        Time = time;
    }

    /// <summary>Gets the transport the request will go through.</summary>
    public IZabbixTransport Transport { get; init; }

    /// <summary>Gets the method being called.</summary>
    public string Method { get; init; }

    /// <summary>Gets the clock the transport runs on, for a credential that backs off.</summary>
    public TimeProvider Time { get; init; }
}
