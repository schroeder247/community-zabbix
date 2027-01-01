// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Proxy;

/// <summary>A host the proxy monitors, as the server's <c>hosts</c> table sends it.</summary>
public sealed record ZabbixProxyConfigurationHost
{
    /// <summary>Initializes a host.</summary>
    /// <param name="hostId">The host's id.</param>
    /// <param name="hostName">The technical name, which senders and agents use.</param>
    /// <param name="name">The visible name.</param>
    /// <param name="status">Whether it is monitored.</param>
    public ZabbixProxyConfigurationHost(ZabbixHostId hostId, string hostName, string name, ZabbixHostStatus status)
    {
        HostId = hostId;
        HostName = hostName;
        Name = name;
        Status = status;
    }

    /// <summary>Gets the host's id.</summary>
    public ZabbixHostId HostId { get; init; }

    /// <summary>Gets the technical name, which senders and agents use.</summary>
    public string HostName { get; init; }

    /// <summary>Gets the visible name.</summary>
    public string Name { get; init; }

    /// <summary>Gets whether it is monitored.</summary>
    public ZabbixHostStatus Status { get; init; }

    /// <summary>
    /// Gets the connections the server accepts from the host, its <c>tls_accept</c>: a proxy refuses the host's values and
    /// its <c>active checks</c> over any other kind (<see cref="ZabbixProxyAdmission.GetConnectionRefusalReason"/>).
    /// Unencrypted unless the server says otherwise, as the column defaults.
    /// </summary>
    public ZabbixTlsAcceptModes TlsAccept { get; init; } = ZabbixTlsAcceptModes.Unencrypted;

    /// <summary>Gets the identity of the host's pre-shared key, its <c>tls_psk_identity</c>: the one a PSK connection must have proved the key of. Empty when the host has none.</summary>
    public string TlsPskIdentity { get; init; } = string.Empty;

    /// <summary>The key under <see cref="TlsPskIdentity"/>, its <c>tls_psk</c>: a secret, for the listener alone.</summary>
    [ZabbixSecret]
    internal string TlsPsk { get; init; } = string.Empty;

    /// <summary>Gets the issuer the host's certificate must have, its <c>tls_issuer</c>, as Zabbix writes a name; empty admits any issuer the listener trusts.</summary>
    public string TlsIssuer { get; init; } = string.Empty;

    /// <summary>Gets the subject the host's certificate must have, its <c>tls_subject</c>, as Zabbix writes a name; empty admits any subject.</summary>
    public string TlsSubject { get; init; } = string.Empty;

    /// <summary>
    /// Gets the addresses the host is reached at, in the order the server sent them. Empty for a host without interfaces,
    /// as one that only sends values can be.
    /// </summary>
    public IReadOnlyList<ZabbixProxyConfigurationInterface> Interfaces { get; init; } = [];

    /// <summary>Whether <paramref name="other"/> is the same host: every member equal, the interfaces in the same order.</summary>
    /// <param name="other">The host to compare with this one; <see langword="null"/> is never equal.</param>
    /// <returns><see langword="true"/> when every member holds the same value; otherwise <see langword="false"/>.</returns>
    public bool Equals(ZabbixProxyConfigurationHost? other)
        => other is not null && HostId == other.HostId && string.Equals(HostName, other.HostName, StringComparison.Ordinal)
            && string.Equals(Name, other.Name, StringComparison.Ordinal) && Status == other.Status && TlsAccept == other.TlsAccept
            && string.Equals(TlsPskIdentity, other.TlsPskIdentity, StringComparison.Ordinal) && string.Equals(TlsPsk, other.TlsPsk, StringComparison.Ordinal) && string.Equals(TlsIssuer, other.TlsIssuer, StringComparison.Ordinal)
            && string.Equals(TlsSubject, other.TlsSubject, StringComparison.Ordinal) && ZabbixValueEquality.ListEqual(Interfaces, other.Interfaces);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(HostId);
        hash.Add(HostName, StringComparer.Ordinal);
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(Status);
        hash.Add(TlsAccept);
        hash.Add(TlsPskIdentity, StringComparer.Ordinal);
        hash.Add(TlsIssuer, StringComparer.Ordinal);
        hash.Add(TlsSubject, StringComparer.Ordinal);
        ZabbixValueEquality.AddList(ref hash, Interfaces);
        return hash.ToHashCode();
    }
}
