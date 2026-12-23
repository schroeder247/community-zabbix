// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>What a credential is handed when a token is asked for: the transport (for an anonymous <c>user.login</c>), the method, and the clock.</summary>
/// <remarks>
/// A class, not a struct: it holds three references, none of which may be null, and a struct's <c>default</c> would hold
/// three nulls. It is built once per token request.
/// </remarks>
public sealed class ZabbixTokenRequestContext
{
    private readonly IZabbixTransport _transport;
    private readonly string _method;
    private readonly TimeProvider _time;

    /// <summary>Initializes the context of one request.</summary>
    /// <param name="transport">The transport the request will go through.</param>
    /// <param name="method">The method being called.</param>
    /// <param name="time">The clock the transport runs on, for a credential that backs off.</param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/>, <paramref name="method"/> or <paramref name="time"/> is <see langword="null"/>.</exception>
    public ZabbixTokenRequestContext(IZabbixTransport transport, string method, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(time);
        _transport = transport;
        _method = method;
        _time = time;
    }

    /// <summary>Gets the transport the request will go through.</summary>
    /// <exception cref="ArgumentNullException">The value set is <see langword="null"/>.</exception>
    public IZabbixTransport Transport
    {
        get => _transport;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _transport = value;
        }
    }

    /// <summary>Gets the method being called.</summary>
    /// <exception cref="ArgumentNullException">The value set is <see langword="null"/>.</exception>
    public string Method
    {
        get => _method;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _method = value;
        }
    }

    /// <summary>Gets the clock the transport runs on, for a credential that backs off.</summary>
    /// <exception cref="ArgumentNullException">The value set is <see langword="null"/>.</exception>
    public TimeProvider Time
    {
        get => _time;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _time = value;
        }
    }
}
