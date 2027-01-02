// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Community.Zabbix.Listening;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Represents a listener's options: an address, its limits, who may connect, and which protections it accepts.
/// </summary>
/// <remarks>
/// One options type for every listener: a trapper's, a push agent's and a proxy's alike, the passive agent's adding its own on
/// top. Like <c>ConsoleFormatterOptions</c>, it is a base that is also used as it is (a bare listener, a trapper), and the role
/// options that extend it are sealed. The builders' <c>AllowPeer</c> and <c>AllowPsk</c> write it. It is read once when the
/// listener starts: a configuration reload does not rebind a port or change a running listener's peers.
/// </remarks>
public class ZabbixListenerOptions : IValidatableObject
{
    // Upstream's HOST_TLS_PSK_IDENTITY_LEN (include/zbxcommon.h, 7.0/7.4/8.0 alike), as ZabbixTlsOptions holds it.
    private const int MaxPskIdentityBytes = 512;

    // Zabbix's documented limit for an identity (manual, "Using pre-shared keys": 128 UTF-8 characters), as the wire
    // options hold a connection's own (ZabbixTlsOptions), counted in Unicode scalar values.
    private const int MaxPskIdentityCharacters = 128;

    /// <summary>
    /// The endpoints to bind, a socket each, which the builders' <c>Listen</c>, <c>ListenLocalhost</c> and
    /// <c>ListenAnyIP</c> add. When it holds any, <see cref="Address"/> and <see cref="Port"/> are not read. An endpoint at
    /// <c>[::]</c> takes IPv4 peers too, as Kestrel's does, and an endpoint's port <c>0</c> lets the platform pick one.
    /// </summary>
    [SuppressMessage("Naming", "CA1721:Property names should not match get methods",
        Justification = "ADR 0019 names both: EndPoints is what the verbs add, GetEndPoints() what the listener binds, which falls back to Address and Port.")]
    public IList<IPEndPoint> EndPoints { get; } = [];

    /// <summary>
    /// The addresses to bind when <see cref="EndPoints"/> is empty, as Zabbix's <c>ListenIP</c> writes them: one address, or
    /// a comma-delimited list, each bound at <see cref="Port"/>. Every IPv4 interface, <c>0.0.0.0</c>, by default.
    /// </summary>
    public string Address { get; set; } = "0.0.0.0";

    /// <summary>
    /// The port every address of <see cref="Address"/> is bound at, as Zabbix's <c>ListenPort</c>; <c>0</c> lets the
    /// platform pick one (tests).
    /// </summary>
    [Range(0, 65535)]
    public int Port { get; set; } = ZabbixServerNode.DefaultPort;

    /// <summary>How many connections are handled at once; the rest wait in the accept queue.</summary>
    [Range(1, 65536)]
    public int MaxConcurrentConnections { get; set; } = 256;

    /// <summary>How many connections one peer address may hold at once; beyond it the connection is refused, not queued.</summary>
    [Range(1, 65536)]
    public int MaxConnectionsPerPeer { get; set; } = 16;

    /// <summary>
    /// Who may connect: IP addresses, CIDR blocks and DNS names, one per entry or comma-separated as Zabbix's
    /// <c>Server=</c> line writes them, each a <see cref="ZabbixPeer"/> (<see cref="ParseAllowedPeers"/> reads them).
    /// <b>Required</b>: an empty list fails validation, as upstream refuses it; say <c>0.0.0.0/0</c> and <c>::/0</c> to
    /// allow everyone.
    /// </summary>
    public IList<string> AllowedPeers { get; } = [];

    /// <summary>How long one request may take, connect to reply.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The largest frame accepted. A passive proxy takes its server's configuration up to 128 MiB, or up to this when it is higher. At most 2,147,483,591 bytes: a frame is read into one array.</summary>
    [Range(1L, ZabbixHeader.MaxFramePayload)]
    public long MaxPayloadBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>Whether replies are compressed.</summary>
    public bool Compress { get; set; }

    /// <summary>
    /// Which protections a connection may arrive with, as a set: Zabbix's <c>TLSAccept</c> (<c>unencrypted</c>,
    /// <c>psk</c>, <c>cert</c>, the wire values 1, 2 and 4 the API's <c>tls_accept</c> uses). Each connection is checked
    /// against it: its first byte says TLS or not (upstream <c>zbx_tcp_accept</c>), and a TLS connection's hello says
    /// pre-shared key or certificate.
    /// </summary>
    /// <value>
    /// <see cref="ZabbixTlsAcceptModes.Unencrypted"/> unless set, as Zabbix's own <c>TLSAccept</c> defaults to
    /// <c>unencrypted</c>. <see cref="ZabbixTlsAcceptModes.None"/>, the empty set, accepts no connection, and validation
    /// refuses it.
    /// </value>
    public ZabbixTlsAcceptModes TlsAccept { get; set; } = ZabbixTlsAcceptModes.Unencrypted;

    /// <summary>
    /// The credentials the accepted TLS kinds use: the certificate and key files (and the CA and pins) for <c>cert</c>,
    /// the identity and key for <c>psk</c>. Its <see cref="ZabbixTlsOptions.Mode"/> is the connecting side's word and
    /// must stay <see cref="ZabbixTlsConnectMode.Unencrypted"/> here; <see cref="TlsAccept"/> decides.
    /// </summary>
    public ZabbixTlsOptions? Tls { get; set; }

    /// <summary>
    /// The pre-shared keys peers may connect with besides <see cref="Tls"/>'s one, identity to hex key, which a builder's
    /// <c>AllowPsk</c> adds: a server-side trapper answers each host by its own identity, as upstream looks the offered
    /// identity up (<c>zbx_psk_server_cb</c>). The keys are secrets.
    /// </summary>
    [ZabbixSecret]
    public IDictionary<string, string> AllowedPsks { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The endpoints the listener binds: <see cref="EndPoints"/> when it holds any, and otherwise every address of
    /// <see cref="Address"/> at <see cref="Port"/>.
    /// </summary>
    /// <returns>The endpoints, in order.</returns>
    /// <exception cref="FormatException">An entry of <see cref="Address"/> isn't an IP address.</exception>
    public IReadOnlyList<IPEndPoint> GetEndPoints()
    {
        if (EndPoints.Count > 0) return [.. EndPoints];
        return [.. Addresses().Select(address => new IPEndPoint(IPAddress.Parse(address), Port))];
    }

    // The entries of the ListenIP list, trimmed; an empty entry is kept, so validation names it.
    private string[] Addresses() => Address.Split(',', StringSplitOptions.TrimEntries);

    /// <summary>Reads <see cref="AllowedPeers"/> as the listener does: each entry an address, a CIDR block or a DNS name.</summary>
    /// <returns>The entries, in order.</returns>
    /// <exception cref="FormatException">The list is empty, or an entry is neither an address, a CIDR block nor a DNS name.</exception>
    public IReadOnlyList<ZabbixPeer> ParseAllowedPeers() => Allowed().Peers;

    // The list the listener matches a peer against: the allowed peers and, on a passive proxy's trapper, its servers.
    internal ZabbixAllowedPeers Allowed() => ZabbixAllowedPeers.Parse(AllowedText(), null);

    /// <summary>
    /// A passive proxy's <see cref="ZabbixProxyOptions.Server"/>, admitted beside <see cref="AllowedPeers"/>; code only, set
    /// by the proxy's validator. A passive proxy that serves only its server needs no allowed peer of its own.
    /// </summary>
    internal string? Servers { get; set; }

    /// <summary>Whether the listener is a proxy's trapper, which also takes the keys the server's configuration gives its hosts; code only.</summary>
    internal bool TakesConfiguredPsks { get; set; }

    private string AllowedText() => string.Join(',', string.IsNullOrWhiteSpace(Servers) ? AllowedPeers : AllowedPeers.Append(Servers));

    /// <summary>
    /// What answers a connection of a listener <c>AddZabbixListener</c> registered, which its <c>OnRequest</c> or <c>OnConnection</c> sets; code
    /// only, never bound. A trapper, a passive agent and a proxy answer with their own and leave it unset.
    /// </summary>
    internal ZabbixConversationCallback? Conversation { get; set; }

    /// <summary>
    /// The rules the attributes cannot say: a parseable address, a non-empty allowed-peer list, a known accept set, and
    /// credentials for every TLS kind accepted. Run by the generated validator at start (<c>ValidateOnStart</c>) and by
    /// the listener itself before it binds.
    /// </summary>
    /// <param name="validationContext">The context.</param>
    /// <returns>One result for each rule broken; empty when the options are valid.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        => [.. ValidateEndpoint(), .. ValidateAcceptSet(), .. ValidateCredentialPairs(), .. ValidatePskTable()];

    // The address, the deadline and who may connect.
    private IEnumerable<ValidationResult> ValidateEndpoint()
    {
        if (Hosting.ZabbixOptionsRanges.Duration(Timeout, nameof(Timeout)) is { } timeout) yield return timeout;
        if (EndPoints.Count == 0 && Addresses().FirstOrDefault(address => !IPAddress.TryParse(address, out _)) is { } wrong)
            yield return new ValidationResult($"Address \"{wrong}\" is not an IP address: Address is a comma-delimited list of them, as Zabbix's ListenIP is.", [nameof(Address)]);
        if (EndPoints.Any(endPoint => endPoint is null))
            yield return new ValidationResult("EndPoints holds a null endpoint.", [nameof(EndPoints)]);
        // A passive proxy's servers are its own member's to answer for (ZabbixProxyOptions.Server, which the proxy's
        // validator reads): beside them the allowed peers may be none, and only they are named here.
        bool served = !string.IsNullOrWhiteSpace(Servers);
        if (!(served && AllowedPeers.Count == 0) && !ZabbixAllowedPeers.TryParse(string.Join(',', AllowedPeers), out _, out string? peers))
            yield return new ValidationResult(peers, [nameof(AllowedPeers)]);                  // the validator names the member
    }

    // What the listener accepts, and the certificate the cert mode needs.
    private IEnumerable<ValidationResult> ValidateAcceptSet()
    {
        const ZabbixTlsAcceptModes known = ZabbixTlsAcceptModes.Unencrypted | ZabbixTlsAcceptModes.Psk | ZabbixTlsAcceptModes.Certificate;
        if (TlsAccept == ZabbixTlsAcceptModes.None || (TlsAccept & ~known) != 0)
            yield return new ValidationResult($"TlsAccept {(int)TlsAccept} is not a set of unencrypted (1), psk (2) and cert (4).", [nameof(TlsAccept)]);
        if (Tls is { Mode: not ZabbixTlsConnectMode.Unencrypted })
            yield return new ValidationResult("Tls.Mode is the connecting side's word; a listener says what it accepts with TlsAccept.", [nameof(Tls), nameof(TlsAccept)]);
        if (TlsAccept.HasFlag(ZabbixTlsAcceptModes.Certificate) && !HasCertificateAndKey(Tls))
            yield return new ValidationResult("TlsAccept includes cert: Tls.CertificateFile and Tls.KeyFile, or the certificate WithCertificate gives, are required.", [nameof(TlsAccept), nameof(Tls)]);
    }

    // Upstream's dependencies (tls_validate.c): a key and its certificate, a PSK and its identity, come in pairs; a CRL, an
    // issuer or a subject only with a certificate. And credentials a listener will never use are a configuration that does not
    // do what it says (a PSK set while TlsAccept stays unencrypted): refused, where upstream refuses them only when TlsAccept is
    // absent.
    private IEnumerable<ValidationResult> ValidateCredentialPairs() => [.. ValidateCertificatePair(), .. ValidatePskPair()];

    // The certificate's companions need the certificate, and the certificate needs the cert mode.
    private IEnumerable<ValidationResult> ValidateCertificatePair()
    {
        if (Tls is not null && !HasCertificate(Tls) && HasCertificateCompanion(Tls))
            yield return new ValidationResult("Tls.KeyFile, CaFile, CrlFile, PeerCertificateIssuer and PeerCertificateSubject are used only with Tls.CertificateFile, or the certificate WithCertificate gives.", [nameof(Tls)]);
        if (!TlsAccept.HasFlag(ZabbixTlsAcceptModes.Certificate) && Tls is not null && HasCertificate(Tls))
            yield return new ValidationResult("A certificate is set but TlsAccept does not include cert: the certificate would never be used.", [nameof(Tls), nameof(TlsAccept)]);
    }

    // This end's certificate, as a file or as the object a builder's WithCertificate gives.
    private static bool HasCertificate(ZabbixTlsOptions tls) => tls.CertificateFile is not null || tls.GetCertificate() is not null;

    // A certificate the listener can present: the files together, or the object with its key.
    private static bool HasCertificateAndKey(ZabbixTlsOptions? tls)
        => tls is not null && ((tls.CertificateFile is not null && tls.KeyFile is not null) || tls.GetCertificate() is not null);

    // The identity and the key come together, and either needs the psk mode.
    private IEnumerable<ValidationResult> ValidatePskPair()
    {
        if (string.IsNullOrEmpty(Tls?.PskIdentity) != string.IsNullOrEmpty(Tls?.Psk))
            yield return new ValidationResult("Tls.PskIdentity and Tls.Psk are set together or not at all.", [nameof(Tls)]);
        if (!TlsAccept.HasFlag(ZabbixTlsAcceptModes.Psk) && HasAnyPsk())
            yield return new ValidationResult("A pre-shared key is set but TlsAccept does not include psk: the key would never be used.", [nameof(Tls), nameof(AllowedPsks), nameof(TlsAccept)]);
    }

    private static bool HasCertificateCompanion(ZabbixTlsOptions tls)
        => (tls.KeyFile ?? tls.CrlFile ?? tls.PeerCertificateIssuer ?? tls.PeerCertificateSubject ?? tls.CaFile) is not null || tls.GetTrustedRoots() is not null;

    private bool HasAnyPsk() => !string.IsNullOrEmpty(Tls?.PskIdentity) || !string.IsNullOrEmpty(Tls?.Psk) || AllowedPsks.Count > 0;

    // Every identity and key the psk mode answers with.
    private IEnumerable<ValidationResult> ValidatePskTable()
    {
        if (!TlsAccept.HasFlag(ZabbixTlsAcceptModes.Psk)) yield break;
        IReadOnlyList<KeyValuePair<string, string>> keys = PskTable();
        // An active proxy's keys may all come from the server; a passive proxy's own is what the server connects with.
        if (keys.Count == 0 && !(TakesConfiguredPsks && string.IsNullOrWhiteSpace(Servers)))
            yield return new ValidationResult("TlsAccept includes psk: Tls.PskIdentity and Tls.Psk, or AllowedPsks, are required.", [nameof(TlsAccept), nameof(Tls), nameof(AllowedPsks)]);
        // The listener answers an identity with the first key it holds for it, so a second key for the same identity would
        // never be used: the listener's own (WithPsk) and an allowed peer's (AllowPsk) can't share one.
        if (Tls?.PskIdentity is { Length: > 0 } own && AllowedPsks.TryGetValue(own, out string? allowed)
            && !string.Equals(allowed, Tls.Psk, StringComparison.OrdinalIgnoreCase))
            yield return new ValidationResult($"The PSK identity \"{own}\" is the listener's own (Tls.PskIdentity, WithPsk) and an allowed peer's (AllowedPsks, AllowPsk) with another key: a peer presenting it would only ever match the first. Give each its own identity.", [nameof(Tls), nameof(AllowedPsks)]);
        foreach ((string identity, string key) in keys)
        {
            if (string.IsNullOrEmpty(identity))
                yield return new ValidationResult("A PSK identity is never empty.", [nameof(AllowedPsks)]);
            else if (identity.EnumerateRunes().Count() > MaxPskIdentityCharacters || Encoding.UTF8.GetByteCount(identity) > MaxPskIdentityBytes)
                yield return new ValidationResult($"A PSK identity is at most {MaxPskIdentityCharacters} characters, as Zabbix documents it, and {MaxPskIdentityBytes} bytes of UTF-8.", [nameof(AllowedPsks)]);
            else if (!IsPsk(key))
                yield return new ValidationResult($"The PSK for identity \"{identity}\" is not an even number of hex digits, 32 to 512.", [nameof(AllowedPsks)]);
        }
    }

    /// <summary>Every identity this listener answers, <see cref="Tls"/>'s one first.</summary>
    internal IReadOnlyList<KeyValuePair<string, string>> PskTable()
    {
        var table = new List<KeyValuePair<string, string>>(AllowedPsks.Count + 1);
        if (!string.IsNullOrEmpty(Tls?.PskIdentity) && !string.IsNullOrEmpty(Tls.Psk)) table.Add(new(Tls.PskIdentity, Tls.Psk));
        table.AddRange(AllowedPsks);
        return table;
    }

    private static bool IsPsk(string hex)
    {
        try
        {
            CryptographicOperations.ZeroMemory(ZabbixTls.ParsePsk(hex));
            return true;
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>The generated validator for <see cref="ZabbixListenerOptions"/>.</summary>
[OptionsValidator]
internal sealed partial class ZabbixListenerOptionsValidator : IValidateOptions<ZabbixListenerOptions>
{
}
