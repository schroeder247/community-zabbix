// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// How a connection is protected: Zabbix's <c>TLSConnect</c>, which an agent, a proxy and the wire client connect with,
/// and the <c>tls_connect</c> of a host or proxy in the API. The values are the API's (<c>HOST_ENCRYPTION_*</c> in
/// <c>defines.inc.php</c>), and the API reads and writes them as their numbers.
/// </summary>
/// <remarks>
/// One enum serves both: the API's records in <c>Community.Zabbix.Api</c> and the connection options in
/// <c>Community.Zabbix.Wire</c>. A listener says which of these it accepts with <c>ZabbixTlsAcceptModes</c>, a set.
/// </remarks>
[SuppressMessage("Design", "CA1027:Mark enums with FlagsAttribute",
    Justification = "One mode per connection, not bits: the API validates a single HOST_ENCRYPTION_* value, and values that happen to be powers of two do not combine.")]
[JsonConverter(typeof(ZabbixEnumConverter<ZabbixTlsConnectMode>))]
public enum ZabbixTlsConnectMode
{
    /// <summary>No mode: the type's default, which a connection and the server refuse.</summary>
    None = 0,

    /// <summary>Plain TCP (<c>unencrypted</c>, 1 on the wire).</summary>
    Unencrypted = 1,

    /// <summary>TLS with a pre-shared key (<c>psk</c>, 2 on the wire).</summary>
    Psk = 2,

    /// <summary>TLS with certificates (<c>cert</c>, 4 on the wire).</summary>
    Certificate = 4,
}
