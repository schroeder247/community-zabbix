// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Community.Zabbix;

/// <summary>
/// Represents a connection's TLS settings, one shape for every framed protocol: the mode, the certificate for
/// <see cref="ZabbixTlsConnectMode.Certificate"/>, the identity and key for <see cref="ZabbixTlsConnectMode.Psk"/>. The key is
/// a secret and is redacted by classification. Validated as upstream validates its configuration
/// (<c>zbx_tls_validate_config</c>, <c>src/libs/zbxcomms/tls_validate.c</c>): certificate mode needs this end's certificate
/// and key and the authorities to trust (the CRL file and the pins only beside them); pre-shared-key mode needs the
/// identity and the key.
/// </summary>
/// <remarks>
/// <para>
/// A certificate and its key are PEM files (<see cref="CertificateFile"/> and <see cref="KeyFile"/>), which configuration
/// can name, and the authorities to trust a PEM file (<see cref="CaFile"/>). A builder's <c>WithCertificate</c> also takes an
/// <see cref="X509Certificate2"/> and the authorities as certificates, which only code can give, so the options hold them
/// where configuration doesn't bind.
/// </para>
/// <para>
/// As upstream, certificate mode does not check the peer's host name, and checks revocation only against
/// <see cref="CrlFile"/>; set <see cref="PeerCertificateIssuer"/> and <see cref="PeerCertificateSubject"/> to tell peers
/// signed by one CA apart. The files are read once, when the connection's owner is built. SECURITY.md says what the wire's
/// TLS checks and what it does not.
/// </para>
/// </remarks>
public sealed class ZabbixTlsOptions : IValidatableObject
{
    // Zabbix's documented limit (manual, "Using pre-shared keys": 128 UTF-8 characters; a longer identity fails between
    // components, whose TLS libraries take 127 or 128 bytes), counted in Unicode scalar values as UTF-8 counts characters.
    private const int MaxPskIdentityCharacters = 128;

    // Upstream's HOST_TLS_PSK_IDENTITY_LEN, the buffer for those 128 characters (include/zbxcommon.h, 7.0/7.4/8.0 alike;
    // tls.c zbx_check_psk_identity_len).
    private const int MaxPskIdentityBytes = 512;

    /// <summary>The mode: <see cref="ZabbixTlsConnectMode.Unencrypted"/> unless set.</summary>
    public ZabbixTlsConnectMode Mode { get; set; } = ZabbixTlsConnectMode.Unencrypted;

    /// <summary>This end's certificate, PEM (<c>TLSCertFile</c>).</summary>
    public string? CertificateFile { get; set; }

    /// <summary>This end's private key, PEM (<c>TLSKeyFile</c>), beside <see cref="CertificateFile"/>.</summary>
    public string? KeyFile { get; set; }

    /// <summary>
    /// The CA bundle that signs the peer's certificate, PEM (<c>TLSCAFile</c>). Required in certificate mode, unless a
    /// builder's <c>WithCertificate</c> gave the authorities as certificates, and the only trust anchor: the operating system's
    /// store is never consulted, as upstream trusts only this file.
    /// </summary>
    public string? CaFile { get; set; }

    /// <summary>
    /// Certificate revocation lists, PEM (<c>TLSCRLFile</c>). When set, every certificate in the peer's chain below the
    /// CA must be covered by a current list from its issuer and not be on it; when unset, revocation is not checked,
    /// as upstream checks only against this file. Of an issuer's lists, the one current now with the latest
    /// <c>thisUpdate</c> counts, as OpenSSL chooses it, and a delta list counts for nothing.
    /// </summary>
    public string? CrlFile { get; set; }

    /// <summary>The issuer the peer's certificate must carry, RFC 2253 as OpenSSL prints it (<c>TLSServerCertIssuer</c>); unpinned when unset.</summary>
    public string? PeerCertificateIssuer { get; set; }

    /// <summary>The subject the peer's certificate must carry, RFC 2253 as OpenSSL prints it (<c>TLSServerCertSubject</c>); unpinned when unset.</summary>
    public string? PeerCertificateSubject { get; set; }

    /// <summary>The PSK identity (<c>TLSPSKIdentity</c>), at most 128 characters, as Zabbix documents it, and 512 bytes of UTF-8.</summary>
    public string? PskIdentity { get; set; }

    /// <summary>The pre-shared key, hex, 32 to 512 characters (<c>TLSPSKFile</c>'s contents).</summary>
    [ZabbixSecret]
    public string? Psk { get; set; }

    // This end's certificate and the authorities to trust when a builder's WithCertificate gives them as objects, in place of
    // CertificateFile and KeyFile, and of CaFile. Fields with methods, not properties: only code gives them, and the
    // configuration binder reaches every property of a type it binds, which a certificate isn't.
    private X509Certificate2? _certificate;
    private X509Certificate2Collection? _trustedRoots;

    /// <summary>Gets this end's certificate, with its private key, when code gave it as an object; the application keeps owning it.</summary>
    /// <returns>The certificate, or <see langword="null"/> when the files name it.</returns>
    internal X509Certificate2? GetCertificate() => _certificate;

    /// <summary>Sets this end's certificate as an object, in place of <see cref="CertificateFile"/> and <see cref="KeyFile"/>.</summary>
    /// <param name="certificate">The certificate, with its private key; <see langword="null"/> for the files.</param>
    internal void SetCertificate(X509Certificate2? certificate) => _certificate = certificate;

    /// <summary>Gets the certificate authorities to trust when code gave them as certificates: the only trust anchor, as <see cref="CaFile"/> is.</summary>
    /// <returns>The authorities, or <see langword="null"/> when <see cref="CaFile"/> names them.</returns>
    internal X509Certificate2Collection? GetTrustedRoots() => _trustedRoots;

    /// <summary>Sets the certificate authorities to trust as certificates, in place of <see cref="CaFile"/>.</summary>
    /// <param name="trustedRoots">The authorities; <see langword="null"/> for <see cref="CaFile"/>.</param>
    internal void SetTrustedRoots(X509Certificate2Collection? trustedRoots) => _trustedRoots = trustedRoots;

    /// <summary>A copy that changes to these options don't reach.</summary>
    /// <returns>The copy.</returns>
    internal ZabbixTlsOptions Clone() => new()
    {
        Mode = Mode,
        CertificateFile = CertificateFile,
        KeyFile = KeyFile,
        _certificate = _certificate,
        CaFile = CaFile,
        _trustedRoots = _trustedRoots,
        CrlFile = CrlFile,
        PeerCertificateIssuer = PeerCertificateIssuer,
        PeerCertificateSubject = PeerCertificateSubject,
        PskIdentity = PskIdentity,
        Psk = Psk,
    };

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        switch (Mode)
        {
            case ZabbixTlsConnectMode.Unencrypted:
                break;
            case ZabbixTlsConnectMode.Certificate:
                foreach (ValidationResult failure in ValidateCertificate()) yield return failure;
                break;
            case ZabbixTlsConnectMode.Psk:
                if (CrlFile is not null || PeerCertificateIssuer is not null || PeerCertificateSubject is not null)
                    yield return new ValidationResult("CrlFile and the peer certificate pins belong to certificate mode.", [nameof(CrlFile)]);
                if (string.IsNullOrEmpty(PskIdentity))
                    yield return new ValidationResult("Pre-shared-key mode needs a PskIdentity.", [nameof(PskIdentity)]);
                else if (PskIdentity.EnumerateRunes().Count() > MaxPskIdentityCharacters)
                    yield return new ValidationResult($"A PSK identity is at most {MaxPskIdentityCharacters} characters, as Zabbix documents it; a longer one fails between Zabbix components.", [nameof(PskIdentity)]);
                else if (Encoding.UTF8.GetByteCount(PskIdentity) > MaxPskIdentityBytes)
                    yield return new ValidationResult($"A PSK identity is at most {MaxPskIdentityBytes} bytes of UTF-8, as upstream reads it.", [nameof(PskIdentity)]);
                if (string.IsNullOrEmpty(Psk))
                    yield return new ValidationResult("Pre-shared-key mode needs a Psk.", [nameof(Psk)]);
                // Checked here, not first at the handshake: a malformed key that reached the send loop would fail every
                // exchange with a FormatException, which the loop does not retry as a transport failure.
                else if (!IsPsk(Psk))
                    yield return new ValidationResult("The Psk is not an even number of hex digits, 32 to 512.", [nameof(Psk)]);
                break;
            default:
                yield return new ValidationResult($"Mode {Mode} is not a TLS mode: set Unencrypted, Psk or Certificate.", [nameof(Mode)]);
                break;
        }
    }

    // This end's certificate and key, as files or an object, and the authorities to trust, as a file or certificates: one of
    // each pair, never both, so what the connection presents and trusts is never a guess.
    private IEnumerable<ValidationResult> ValidateCertificate()
    {
        if (CaFile is not null && _trustedRoots is not null)
            yield return new ValidationResult("Set CaFile or the authorities WithCertificate gives, not both: either is the only trust anchor.", [nameof(CaFile)]);
        else if (string.IsNullOrWhiteSpace(CaFile) && _trustedRoots is not { Count: > 0 })
            yield return new ValidationResult("Certificate mode needs CaFile, or the authorities WithCertificate gives: it is the only trust anchor.", [nameof(CaFile)]);
        if (_certificate is not null)
        {
            if (CertificateFile is not null || KeyFile is not null)
                yield return new ValidationResult("Set CertificateFile and KeyFile, or the certificate WithCertificate gives, not both.", [nameof(CertificateFile), nameof(KeyFile)]);
            else if (!_certificate.HasPrivateKey)
                yield return new ValidationResult("The certificate WithCertificate gives has no private key: upstream always presents this end's certificate, which needs its key.", [nameof(CertificateFile)]);
        }
        else if (string.IsNullOrWhiteSpace(CertificateFile) || string.IsNullOrWhiteSpace(KeyFile))
        {
            yield return new ValidationResult("Certificate mode needs CertificateFile and KeyFile, or the certificate WithCertificate gives: upstream always presents this end's certificate.", [nameof(CertificateFile), nameof(KeyFile)]);
        }
    }

    private static bool IsPsk(string hex)
    {
        try
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(Protocol.ZabbixTls.ParsePsk(hex));
            return true;
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException)
        {
            return false;
        }
    }
}
