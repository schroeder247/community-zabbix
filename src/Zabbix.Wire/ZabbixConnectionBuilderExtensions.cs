// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography.X509Certificates;
using Community.Zabbix.Protocol;

namespace Community.Zabbix;

/// <summary>
/// Provides the verbs that protect and time a component's connection to its server, the same on every builder of one: the
/// wire client's, the push and active agents', and the active and passive proxies', whether <c>CreateBuilder</c> or an
/// <c>AddZabbix…</c> registration returned it. Each verb writes the component's named options, in order with the builder's
/// other verbs, and returns the builder it was called on.
/// </summary>
/// <remarks>
/// <para>
/// A wire client, an agent and an active proxy use these settings for every connection they make: to their server or
/// proxy, and a wire client to each agent it reads from too. A passive proxy's server connects to it, so on a passive proxy
/// the TLS verbs set what its trapper presents and accepts, beside the kinds it accepted, and <c>WithTimeout</c> and
/// <c>WithCompression</c> set the trapper's deadline and compression.
/// </para>
/// <para>
/// The options keep the text that configuration spells, a key as hex digits and a certificate as the paths of its files, so
/// a configuration section can fill them. The verbs take the .NET types and write that text. A certificate object has no
/// text, so the options hold the object.
/// </para>
/// </remarks>
[SuppressMessage("Design", "CA1034:Nested types should not be visible",
    Justification = "The extension block is C# 14 syntax for extension members; the type the compiler emits for it is not one a caller names.")]
public static class ZabbixConnectionBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixConnectionBuilder
    {
        /// <summary>
        /// Protects the connection with a pre-shared key, as Zabbix's <c>TLSConnect=psk</c>, <c>TLSPSKIdentity</c> and
        /// <c>TLSPSKFile</c> do: the peer must hold the same identity and key. A later <c>WithPsk</c> or
        /// <c>WithCertificate</c> replaces it. A passive proxy's trapper takes pre-shared-key connections with it: one that
        /// accepted only unencrypted connections, its default, then accepts pre-shared-key ones only, and one that accepted
        /// more kinds keeps them.
        /// </summary>
        /// <param name="identity">The key's identity, as the peer has it.</param>
        /// <param name="key">
        /// The key, 16 to 256 bytes: what Zabbix's <c>TLSPSKFile</c> holds as hex digits. The options keep it as that text.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="identity"/> is empty, or <paramref name="key"/> isn't 16 to 256 bytes.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="identity"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// byte[] key = Convert.FromHexString(File.ReadAllText("/etc/zabbix/web-01.psk").Trim());
        /// builder.WithPsk("web-01", key);
        /// </code>
        /// </example>
        public TBuilder WithPsk(string identity, [ZabbixSecret] ReadOnlySpan<byte> key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrEmpty(identity);
            string hex = ZabbixTls.PskHex(key, nameof(key));
            builder.ConfigureConnection(new ZabbixConnectionSetting.Psk(identity, hex));
            return builder;
        }

        /// <summary>
        /// Protects the connection with a pre-shared key whose identity is the component's name, the builder's
        /// <c>Name</c>, as <c>WithPsk(Name, key)</c> does: a proxy's or an agent's name as the server knows it. Call
        /// <c>WithPsk(identity, key)</c> when the identity differs from the name, or for a component without one, such as
        /// the unnamed wire client. A later <c>WithPsk</c> or <c>WithCertificate</c> replaces it.
        /// </summary>
        /// <param name="key">
        /// The key, 16 to 256 bytes: what Zabbix's <c>TLSPSKFile</c> holds as hex digits. The options keep it as that text.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">The component has no name, or <paramref name="key"/> isn't 16 to 256 bytes.</exception>
        /// <example>
        /// <code language="csharp">
        /// // identity "dmz-proxy"
        /// ZabbixPassiveProxy.CreateBuilder("dmz-proxy").WithVersion("7.4").WithPsk(key);
        /// </code>
        /// </example>
        public TBuilder WithPsk([ZabbixSecret] ReadOnlySpan<byte> key)
        {
            ArgumentNullException.ThrowIfNull(builder);
            if (string.IsNullOrEmpty(builder.Name))
                throw new ArgumentException("This component has no name to use as the key's identity: call WithPsk(identity, key).", nameof(key));
            return builder.WithPsk(builder.Name, key);
        }

        /// <summary>
        /// Protects the connection with certificates, read from their PEM files once, when the component first needs them, as
        /// Zabbix's <c>TLSCertFile</c>, <c>TLSKeyFile</c> and <c>TLSCAFile</c> are. The authorities in
        /// <paramref name="caFile"/> are the only trust anchor. A later <c>WithPsk</c> replaces it, and a later
        /// <c>WithCertificate</c> replaces the certificate and the authorities, keeping the pins. A passive proxy's trapper
        /// takes certificate connections with it, beside the kinds it accepted, as <c>WithPsk</c> describes.
        /// </summary>
        /// <param name="certificateFile">This end's certificate, PEM (<c>TLSCertFile</c>), which may carry its chain after it.</param>
        /// <param name="keyFile">Its private key, PEM (<c>TLSKeyFile</c>).</param>
        /// <param name="caFile">The certificate authorities to trust, PEM (<c>TLSCAFile</c>).</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException">A file name is empty.</exception>
        /// <exception cref="ArgumentNullException">A file name is <see langword="null"/>.</exception>
        public TBuilder WithCertificate(string certificateFile, string keyFile, string caFile)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(certificateFile);
            ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
            ArgumentException.ThrowIfNullOrWhiteSpace(caFile);
            builder.ConfigureConnection(new ZabbixConnectionSetting.Certificate(certificateFile, keyFile, caFile));
            return builder;
        }

        /// <summary>
        /// Protects the connection with <paramref name="certificate"/>, which this end presents, and trusts the authorities
        /// the options hold: a <c>CaFile</c> that configuration set, or the roots an earlier <c>WithCertificate</c> gave. Use it
        /// for a certificate that isn't in a file, such as one from a key vault.
        /// </summary>
        /// <param name="certificate">
        /// This end's certificate, with its private key. The component uses it as it is, so keep it undisposed while the
        /// component runs.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="certificate"/> has no private key.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="certificate"/> is <see langword="null"/>.</exception>
        public TBuilder WithCertificate(X509Certificate2 certificate) => builder.WithCertificate(certificate, null);

        /// <summary>
        /// Protects the connection with <paramref name="certificate"/>, which this end presents, and trusts only the
        /// authorities in <paramref name="trustedRoots"/>, as Zabbix trusts only its <c>TLSCAFile</c>: the peer's certificate
        /// must chain to one of them, and the operating system's store is never consulted. A later <c>WithPsk</c> replaces it,
        /// and a later <c>WithCertificate</c> replaces the certificate, keeping the pins. A passive proxy's trapper takes
        /// certificate connections with it, beside the kinds it accepted, as <c>WithPsk</c> describes.
        /// </summary>
        /// <param name="certificate">
        /// This end's certificate, with its private key. The component uses it as it is, so keep it undisposed while the
        /// component runs.
        /// </param>
        /// <param name="trustedRoots">
        /// The certificate authorities to trust; <see langword="null"/> to keep the ones the options hold. The component reads
        /// them when it first needs them and keeps copies.
        /// </param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="certificate"/> has no private key, or <paramref name="trustedRoots"/> is empty.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="certificate"/> is <see langword="null"/>.</exception>
        /// <example>
        /// <code language="csharp">
        /// X509Certificate2Collection bundle = X509CertificateLoader.LoadPkcs12CollectionFromFile(
        ///     "web-01.pfx",
        ///     password);
        /// X509Certificate2 certificate = bundle.First(c =&gt; c.HasPrivateKey);
        /// builder.WithCertificate(certificate, [.. bundle.Where(c =&gt; !c.HasPrivateKey)]);
        /// </code>
        /// </example>
        public TBuilder WithCertificate(X509Certificate2 certificate, X509Certificate2Collection? trustedRoots)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(certificate);
            if (!certificate.HasPrivateKey)
                throw new ArgumentException("The certificate has no private key: this end presents it, so it needs its key.", nameof(certificate));
            if (trustedRoots is { Count: 0 })
                throw new ArgumentException("The collection holds no certificate authority to trust.", nameof(trustedRoots));
            builder.ConfigureConnection(new ZabbixConnectionSetting.Certificate(certificate, trustedRoots));
            return builder;
        }

        /// <summary>
        /// Accepts only a peer whose certificate's issuer is <paramref name="issuer"/>, as Zabbix's <c>TLSServerCertIssuer</c>
        /// does: compared, case-sensitive, with the issuer's name as OpenSSL prints it in RFC 2253 form. Set it where the
        /// authorities you trust sign more than the peers you mean, since the host name isn't checked. It applies with
        /// certificates, which <c>WithCertificate</c> sets.
        /// </summary>
        /// <param name="issuer">The issuer, as OpenSSL prints it: <c>CN=Zabbix CA,O=Example</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="issuer"/> is empty.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="issuer"/> is <see langword="null"/>.</exception>
        public TBuilder WithPeerCertificateIssuer(string issuer)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
            builder.ConfigureConnection(ZabbixConnectionSetting.PeerCertificate.OfIssuer(issuer));
            return builder;
        }

        /// <summary>
        /// Accepts only a peer whose certificate's subject is <paramref name="subject"/>, as Zabbix's
        /// <c>TLSServerCertSubject</c> does: compared, case-sensitive, with the subject's name as OpenSSL prints it in RFC 2253
        /// form. It applies with certificates, which <c>WithCertificate</c> sets.
        /// </summary>
        /// <param name="subject">The subject, as OpenSSL prints it: <c>CN=zabbix-server,O=Example</c>.</param>
        /// <returns>The builder.</returns>
        /// <exception cref="ArgumentException"><paramref name="subject"/> is empty.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="subject"/> is <see langword="null"/>.</exception>
        public TBuilder WithPeerCertificateSubject(string subject)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrWhiteSpace(subject);
            builder.ConfigureConnection(ZabbixConnectionSetting.PeerCertificate.OfSubject(subject));
            return builder;
        }

        /// <summary>
        /// Sets how long one attempt on one node may take: connect, handshake, request, and reply. On a passive proxy, it's
        /// how long its trapper gives one connection.
        /// </summary>
        /// <param name="timeout">The longest an attempt may take: 10 seconds unless set, and 30 seconds for a passive proxy's trapper.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithTimeout(TimeSpan timeout)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureConnection(new ZabbixConnectionSetting.Timeout(timeout));
            return builder;
        }

        /// <summary>
        /// Makes the component compress what it sends when that makes it smaller. On a passive proxy, it's its trapper's
        /// replies that are compressed.
        /// </summary>
        /// <returns>The builder.</returns>
        public TBuilder WithCompression() => builder.WithCompression(enabled: true);

        /// <summary>
        /// Sets whether the component compresses what it sends when that makes it smaller. On a passive proxy, it's whether
        /// its trapper compresses its replies.
        /// </summary>
        /// <param name="enabled">Whether to compress; <see langword="false"/> unless set.</param>
        /// <returns>The builder.</returns>
        public TBuilder WithCompression(bool enabled)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureConnection(new ZabbixConnectionSetting.Compression(enabled));
            return builder;
        }
    }
}
