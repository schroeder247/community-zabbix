// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Security;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of a command that speaks a framed Zabbix protocol with no connected server: the TLS words, named as
/// Zabbix's agent and proxy configuration names them (<c>TLSPSKIdentity</c>, <c>TLSPSKFile</c>, <c>TLSCertFile</c>,
/// <c>TLSKeyFile</c>, <c>TLSCAFile</c>, <c>TLSCRLFile</c>, <c>TLSServerCertIssuer</c>, <c>TLSServerCertSubject</c>).
/// A listener (<c>Start-ZbxPassiveAgent</c>, <c>Start-ZbxPassiveProxy</c>) derives it directly and adds
/// <c>-TlsAccept</c>; a command that connects derives <see cref="ZabbixWireCmdlet"/>, which adds <c>-Tls</c>.
/// </summary>
/// <remarks>
/// PowerShell composes parameters only through a command's class hierarchy (or <see cref="IDynamicParameters"/>, which
/// the module does not use for always-present parameters: their help would be lost). The commands that talk to a
/// connected server derive <see cref="ZabbixServerCmdlet"/> and so take the same words from
/// <see cref="ZabbixServerWireCmdlet"/>, declared again there; <c>ModuleShapeTests</c> holds both declarations to one
/// shape on every command.
/// </remarks>
public abstract class ZabbixTlsCmdlet : ZabbixCmdlet, IZabbixTlsParameters
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixTlsCmdlet()
    {
    }

    /// <summary>
    /// The identity <c>-Psk</c> goes by when <c>-PskIdentity</c> is omitted: the name the command runs as (an agent's host
    /// name, a proxy's name), as the SDK's <c>WithPsk(key)</c> takes its component's; <see langword="null"/> when the
    /// command runs under no name. Read once the command's own parameters are bound.
    /// </summary>
    private protected virtual string? DefaultPskIdentity => null;

    /// <summary>
    /// The pre-shared-key identity (Zabbix's <c>TLSPSKIdentity</c>), at most 128 characters, as Zabbix documents it. With
    /// <c>-Psk</c>, TLS with a pre-shared key. When omitted, a command that runs under a name uses that name: an agent's
    /// <c>-HostName</c>, a proxy's name. A command that runs under none (a getter) needs it with <c>-Psk</c>.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? PskIdentity { get; set; }

    /// <summary>
    /// The pre-shared key, 32 to 512 hex digits (the contents of Zabbix's <c>TLSPSKFile</c>): a secure string
    /// (<c>Read-Host -AsSecureString</c>), or the path of a key file that holds it. It is never written to a stream,
    /// a log or an error.
    /// </summary>
    [Parameter]
    [ZabbixPsk]
    [ValidateNotNull]
    public SecureString? Psk { get; set; }

    /// <summary>
    /// This end's certificate, a PEM file (Zabbix's <c>TLSCertFile</c>), which may carry its chain after it. With
    /// <c>-CertificateKey</c> and <c>-CertificateAuthority</c>, TLS with certificates.
    /// </summary>
    [Parameter]
    [ZabbixFilePath]
    [ValidateNotNullOrEmpty]
    public string? Certificate { get; set; }

    /// <summary>This end's private key, a PEM file (Zabbix's <c>TLSKeyFile</c>).</summary>
    [Parameter]
    [ZabbixFilePath]
    [ValidateNotNullOrEmpty]
    public string? CertificateKey { get; set; }

    /// <summary>
    /// The CA certificates that sign the peer's certificate, a PEM file (Zabbix's <c>TLSCAFile</c>): the only trust
    /// anchor, the operating system's store is not consulted.
    /// </summary>
    [Parameter]
    [ZabbixFilePath]
    [ValidateNotNullOrEmpty]
    public string? CertificateAuthority { get; set; }

    /// <summary>
    /// Certificate revocation lists, a PEM file (Zabbix's <c>TLSCRLFile</c>). Without one, revocation is not checked.
    /// </summary>
    [Parameter]
    [ZabbixFilePath]
    [ValidateNotNullOrEmpty]
    public string? CertificateRevocationList { get; set; }

    /// <summary>
    /// The issuer the peer's certificate must carry, RFC 2253 as OpenSSL prints it (Zabbix's
    /// <c>TLSServerCertIssuer</c>, <c>'CN=Zabbix CA,O=Example'</c>); any issuer the CA signs when omitted.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? ServerIssuer { get; set; }

    /// <summary>
    /// The subject the peer's certificate must carry, RFC 2253 as OpenSSL prints it (Zabbix's
    /// <c>TLSServerCertSubject</c>, <c>'CN=zabbix-server,O=Example'</c>); any subject the CA signs when omitted.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string? ServerSubject { get; set; }
}
