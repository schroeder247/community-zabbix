// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Security.Cryptography.X509Certificates;

namespace Community.Zabbix.Protocol;

/// <summary>
/// Represents what one connection verb of <see cref="ZabbixConnectionBuilderExtensions"/> sets, so each builder applies it
/// where its component keeps its connection. A component that connects applies it to its
/// <see cref="ZabbixConnectionOptions"/> with <see cref="Apply"/>. A passive proxy, whose server connects to it, applies it
/// to its trapper: the TLS a client would connect with is what the trapper presents and a kind it accepts, and the deadline
/// and compression are the trapper's own. Each kind of setting says which of those parts it sets, and nothing else.
/// </summary>
internal abstract class ZabbixConnectionSetting
{
    private ZabbixConnectionSetting()
    {
    }

    /// <summary>Applies the setting to the connection a component makes.</summary>
    /// <param name="connection">The component's connection options.</param>
    public abstract void Apply(ZabbixConnectionOptions connection);

    // Certificate mode's settings change the TLS a connection already has in certificate mode, so the identity, the trust
    // and the pins can be set in any order; any other TLS, or none, is replaced.
    private static ZabbixTlsOptions CertificateMode(ZabbixConnectionOptions connection)
        => connection.Tls = connection.Tls is { Mode: ZabbixTlsConnectMode.Certificate } held ? held : new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Certificate };

    /// <summary>A pre-shared key: its identity, and the key as the hex text a <c>TLSPSKFile</c> holds.</summary>
    /// <param name="identity">The identity the peer knows the key by.</param>
    /// <param name="key">The key, as hex.</param>
    internal sealed class Psk(string identity, [ZabbixSecret] string key) : ZabbixConnectionSetting
    {
        /// <summary>Gets the identity the peer knows the key by.</summary>
        public string Identity => identity;

        /// <summary>Gets the key, as the hex a <c>TLSPSKFile</c> holds.</summary>
        [ZabbixSecret]
        public string Key => key;

        /// <summary>Connects with the key alone: it replaces whatever TLS the connection had.</summary>
        /// <param name="connection">The component's connection options.</param>
        public override void Apply(ZabbixConnectionOptions connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            connection.Tls = new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Psk };
            SetOn(connection.Tls);
        }

        /// <summary>Sets the identity and the key on <paramref name="tls"/>, and nothing else.</summary>
        /// <param name="tls">The TLS options to set.</param>
        public void SetOn(ZabbixTlsOptions tls)
        {
            ArgumentNullException.ThrowIfNull(tls);
            tls.PskIdentity = identity;
            tls.Psk = key;
        }
    }

    /// <summary>
    /// This end's certificate and what it trusts: three PEM files, or an <see cref="X509Certificate2"/> with its key and the
    /// authorities to trust as certificates; without those authorities, the options keep the trust anchor they hold.
    /// </summary>
    internal sealed class Certificate : ZabbixConnectionSetting
    {
        private readonly string? _certificateFile;
        private readonly string? _keyFile;
        private readonly string? _caFile;
        private readonly X509Certificate2? _certificate;
        private readonly X509Certificate2Collection? _trustedRoots;

        /// <summary>The certificate and its key as PEM files, and the authorities to trust as a PEM file.</summary>
        /// <param name="certificateFile">This end's certificate.</param>
        /// <param name="keyFile">Its private key.</param>
        /// <param name="caFile">The certificate authorities to trust.</param>
        public Certificate(string certificateFile, string keyFile, string caFile) => (_certificateFile, _keyFile, _caFile) = (certificateFile, keyFile, caFile);

        /// <summary>The certificate with its key, and the authorities to trust; <see langword="null"/> to keep the ones held.</summary>
        /// <param name="certificate">This end's certificate, with its private key.</param>
        /// <param name="trustedRoots">The certificate authorities to trust; <see langword="null"/> to keep the ones the options hold.</param>
        public Certificate(X509Certificate2 certificate, X509Certificate2Collection? trustedRoots) => (_certificate, _trustedRoots) = (certificate, trustedRoots);

        /// <summary>Connects with certificates: the connection's certificate-mode TLS keeps its pins, and any other is replaced.</summary>
        /// <param name="connection">The component's connection options.</param>
        public override void Apply(ZabbixConnectionOptions connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            SetOn(CertificateMode(connection));
        }

        /// <summary>Sets this end's certificate and the authorities it trusts on <paramref name="tls"/>, in place of the others' form.</summary>
        /// <param name="tls">The TLS options to set.</param>
        public void SetOn(ZabbixTlsOptions tls)
        {
            ArgumentNullException.ThrowIfNull(tls);
            if (_certificate is { } certificate)
            {
                tls.SetCertificate(certificate);
                (tls.CertificateFile, tls.KeyFile) = (null, null);
                if (_trustedRoots is { } roots)
                {
                    tls.SetTrustedRoots(roots);
                    tls.CaFile = null;
                }
                return;
            }
            (tls.CertificateFile, tls.KeyFile, tls.CaFile) = (_certificateFile, _keyFile, _caFile);
            tls.SetCertificate(null);
            tls.SetTrustedRoots(null);
        }
    }

    /// <summary>A pin on the peer's certificate: the issuer or the subject it must carry, RFC 2253 as OpenSSL prints it.</summary>
    internal sealed class PeerCertificate : ZabbixConnectionSetting
    {
        private PeerCertificate(string? issuer, string? subject) => (Issuer, Subject) = (issuer, subject);

        /// <summary>Gets the issuer the peer's certificate must carry; <see langword="null"/> when this pins the subject.</summary>
        public string? Issuer { get; }

        /// <summary>Gets the subject the peer's certificate must carry; <see langword="null"/> when this pins the issuer.</summary>
        public string? Subject { get; }

        /// <summary>A pin on the issuer.</summary>
        /// <param name="issuer">The issuer.</param>
        /// <returns>The setting.</returns>
        public static PeerCertificate OfIssuer(string issuer) => new(issuer, null);

        /// <summary>A pin on the subject.</summary>
        /// <param name="subject">The subject.</param>
        /// <returns>The setting.</returns>
        public static PeerCertificate OfSubject(string subject) => new(null, subject);

        /// <summary>
        /// Pins the peer's certificate: on the connection's certificate-mode TLS, or on new certificate-mode TLS when there's
        /// none. A pin beside a pre-shared key stays there, and the options' validation refuses it.
        /// </summary>
        /// <param name="connection">The component's connection options.</param>
        public override void Apply(ZabbixConnectionOptions connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            SetOn(connection.Tls ??= new ZabbixTlsOptions { Mode = ZabbixTlsConnectMode.Certificate });
        }

        /// <summary>Sets the pin on <paramref name="tls"/>, and nothing else.</summary>
        /// <param name="tls">The TLS options to set.</param>
        public void SetOn(ZabbixTlsOptions tls)
        {
            ArgumentNullException.ThrowIfNull(tls);
            if (Issuer is { } issuer) tls.PeerCertificateIssuer = issuer;
            if (Subject is { } subject) tls.PeerCertificateSubject = subject;
        }
    }

    /// <summary>How long one exchange may take.</summary>
    /// <param name="value">The deadline.</param>
    internal sealed class Timeout(TimeSpan value) : ZabbixConnectionSetting
    {
        /// <summary>Gets the deadline.</summary>
        public TimeSpan Value => value;

        /// <summary>Sets the deadline of each attempt on a node.</summary>
        /// <param name="connection">The component's connection options.</param>
        public override void Apply(ZabbixConnectionOptions connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            connection.Timeout = value;
        }
    }

    /// <summary>Whether to compress what the component sends.</summary>
    /// <param name="enabled">Whether to compress.</param>
    internal sealed class Compression(bool enabled) : ZabbixConnectionSetting
    {
        /// <summary>Gets whether to compress.</summary>
        public bool Enabled => enabled;

        /// <summary>Sets whether a request is compressed when that makes it smaller.</summary>
        /// <param name="connection">The component's connection options.</param>
        public override void Apply(ZabbixConnectionOptions connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            connection.Compress = enabled;
        }
    }
}
