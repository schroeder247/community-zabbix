// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// How a connection a listener accepted is protected, and who the peer proved to be: nothing on an unencrypted
/// connection, the identity of the pre-shared key it holds, or the issuer and subject of the certificate it presented
/// (upstream's <c>zbx_tls_conn_attr_t</c>). A handler decides by it who may do what, as a proxy holds each host to the
/// <c>tls_accept</c>, PSK identity and certificate names the server configured for it.
/// </summary>
/// <remarks>
/// The listener has already checked the connection against its own settings (<see cref="ZabbixListenerOptions.TlsAccept"/>,
/// its keys, its CA and pins) before a handler sees a request: this says which of the peers it admits the request is from.
/// </remarks>
public sealed record ZabbixConnectionSecurity
{
    private ZabbixConnectionSecurity(ZabbixTlsConnectMode mode, string? pskIdentity, string? certificateIssuer, string? certificateSubject)
    {
        Mode = mode;
        PskIdentity = pskIdentity;
        CertificateIssuer = certificateIssuer;
        CertificateSubject = certificateSubject;
    }

    /// <summary>Gets an unencrypted connection's security: no protection, and no identity.</summary>
    public static ZabbixConnectionSecurity Unencrypted { get; } = new(ZabbixTlsConnectMode.Unencrypted, null, null, null);

    /// <summary>Creates the security of a TLS connection whose peer holds the pre-shared key of an identity.</summary>
    /// <param name="identity">The PSK identity the peer named and proved the key of.</param>
    /// <returns>The connection's security.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="identity"/> is <see langword="null"/>.</exception>
    public static ZabbixConnectionSecurity FromPsk(string identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return new ZabbixConnectionSecurity(ZabbixTlsConnectMode.Psk, identity, null, null);
    }

    /// <summary>Creates the security of a TLS connection whose peer presented a certificate the listener trusts.</summary>
    /// <param name="issuer">The certificate's issuer, as Zabbix writes a name (RFC 2253, the form of a host's <c>tls_issuer</c>).</param>
    /// <param name="subject">The certificate's subject, in the same form.</param>
    /// <returns>The connection's security.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="issuer"/> or <paramref name="subject"/> is <see langword="null"/>.</exception>
    public static ZabbixConnectionSecurity FromCertificate(string issuer, string subject)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(subject);
        return new ZabbixConnectionSecurity(ZabbixTlsConnectMode.Certificate, null, issuer, subject);
    }

    /// <summary>Gets how the connection is protected: unencrypted, with a pre-shared key, or with certificates.</summary>
    public ZabbixTlsConnectMode Mode { get; }

    /// <summary>Gets the PSK identity the peer proved the key of; <see langword="null"/> unless <see cref="Mode"/> is <see cref="ZabbixTlsConnectMode.Psk"/>.</summary>
    public string? PskIdentity { get; }

    /// <summary>
    /// Whether the key is one the server's configuration gave a proxy, a host's or autoregistration's, and not one of the
    /// listener's own: it proves which host the peer is, never that it is the server.
    /// </summary>
    internal bool IsConfiguredPsk { get; init; }

    /// <summary>Gets the issuer of the peer's certificate, as Zabbix writes a name; <see langword="null"/> unless <see cref="Mode"/> is <see cref="ZabbixTlsConnectMode.Certificate"/>.</summary>
    public string? CertificateIssuer { get; }

    /// <summary>Gets the subject of the peer's certificate, as Zabbix writes a name; <see langword="null"/> unless <see cref="Mode"/> is <see cref="ZabbixTlsConnectMode.Certificate"/>.</summary>
    public string? CertificateSubject { get; }
}
