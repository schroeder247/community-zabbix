// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;
using System.Security;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of a command that speaks the server's own protocol on its trapper port (<c>queue.get</c>,
/// <c>status.get</c>, <c>item.test</c>, the sender): a connected server's command that also takes the TLS words of
/// <see cref="ZabbixWireCmdlet"/>, named the same. The connection's own (<c>Connect-ZbxServer</c>'s TLS parameters)
/// apply when the command is given none; any one given replaces them for that call.
/// </summary>
/// <remarks>
/// The words are declared again here, not inherited: this command derives <see cref="ZabbixServerCmdlet"/> for its
/// connection, and PowerShell composes parameters only through the class hierarchy (<see cref="ZabbixTlsCmdlet"/>
/// says why not dynamic parameters). <c>ModuleShapeTests</c> holds the two declarations to one shape.
/// </remarks>
public abstract class ZabbixServerWireCmdlet : ZabbixServerCmdlet, IZabbixTlsParameters, IZabbixRetryParameters
{
    /// <summary>Whether a server-wire request's body can carry credentials independently of its session token.</summary>
    private protected enum WireRequestClass
    {
        /// <summary>The body carries no credential.</summary>
        NoCredentials,

        /// <summary>The body can carry a caller's or a saved object's credentials.</summary>
        MayContainCredentials,
    }

    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixServerWireCmdlet()
    {
    }

    /// <summary>
    /// How many times the request is sent again after it failed, as <c>Invoke-RestMethod -MaximumRetryCount</c> retries; none
    /// when omitted, so a failure is reported at once. A request no node received (the connection or its TLS handshake failed
    /// before it was written) goes again, and so does a read (<c>queue.get</c>, <c>status.get</c>, <c>expressions.evaluate</c>)
    /// whatever failed; values, an item test or a message the server may have taken never go twice, and neither does a
    /// request the server refused or a TLS handshake either end refused.
    /// </summary>
    [Parameter]
    [ValidateRange(0, int.MaxValue)]
    public int MaximumRetryCount { get; set; }

    /// <summary>
    /// How long, in seconds, a retry waits after the failed try, as <c>Invoke-RestMethod -RetryIntervalSec</c> waits: 5 when
    /// omitted, the same before every retry.
    /// </summary>
    [Parameter]
    [ValidateRange(1, ZabbixRetryParameters.LongestIntervalSec)]
    public int RetryIntervalSec { get; set; } = ZabbixRetryParameters.DefaultIntervalSec;

    /// <summary>
    /// How the connection to the trapper is protected (Zabbix's <c>TLSConnect</c>): <c>Unencrypted</c>,
    /// <c>Psk</c> or <c>Certificate</c> (or <c>cert</c>). When omitted, <c>Psk</c> if
    /// <c>-Psk</c> or <c>-PskIdentity</c> is given, <c>Certificate</c> if a certificate parameter is; with no TLS
    /// parameter at all, the connection's (<c>Connect-ZbxServer -TrapperTls</c>), unencrypted when it has none.
    /// </summary>
    [Parameter]
    [ZabbixTlsMode]
    public ZabbixTlsConnectMode? Tls { get; set; }

    /// <summary>
    /// The pre-shared-key identity (Zabbix's <c>TLSPSKIdentity</c>), at most 128 characters, as Zabbix documents it. With
    /// <c>-Psk</c>, TLS with a pre-shared key.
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

    /// <summary>
    /// Whether the connection's TLS words apply when the command is given none: they are the server's trapper's, so a
    /// command whose <c>-Server</c> may name another peer (a proxy's trapper) answers <see langword="false"/> for it.
    /// </summary>
    private protected virtual bool InheritsConnectionTls => true;

    /// <summary>
    /// How the trapper is reached: TLS from this command's words, else the connection's (when
    /// <see cref="InheritsConnectionTls"/>), else none. Set by <see cref="BeginProcessing"/>, on the pipeline thread.
    /// </summary>
    private protected ZabbixConnectionOptions TrapperOptions { get; private set; } = new();

    /// <summary>Requires the connection (<see cref="ZabbixServerCmdlet"/>), then reads the TLS words once: words that cannot be used stop the command.</summary>
    protected override void BeginProcessing()
    {
        base.BeginProcessing();
        try
        {
            ZabbixTlsOptions? given = ZabbixTlsParameters.Connecting(this, Tls);
            TrapperOptions = new ZabbixConnectionOptions { Tls = given ?? (InheritsConnectionTls ? ConnectedOrNull?.TrapperTls : null) };
        }
        catch (ZabbixParameterException failure)
        {
            ThrowTerminatingError(ZabbixErrors.From(failure, nameof(Tls)));
        }
    }

    /// <summary>
    /// Calls the server's own protocol (<c>queue.get</c>, <c>status.get</c>, <c>item.test</c>, …) over a wire to the
    /// nodes <see cref="ZabbixServerCmdlet.ResolveTrapperAsync"/> answers, tried in order, over <see cref="TrapperOptions"/>,
    /// authenticated with this connection's own token (an API token or the login session; <c>trapper_auth.c</c> takes
    /// both, per <c>CZabbixServer.php</c>). The call is tried once, or retried as <c>-MaximumRetryCount</c> asks. The wire
    /// client composes its connection from its options and lives for the call: disposing it releases what certificate mode
    /// read. Call inside an operation.
    /// </summary>
    /// <typeparam name="T">What the call answers.</typeparam>
    /// <param name="server">The command's <c>-Server</c>, if any.</param>
    /// <param name="requestClass">Whether the request body can carry credentials of its own.</param>
    /// <param name="call">The call, given the wire and the operation's token.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <returns>The call's answer.</returns>
    /// <exception cref="InvalidOperationException">A credential would cross the network in clear, and nothing was sent.</exception>
    private protected async Task<T> CallWireAsync<T>(IReadOnlyList<DnsEndPoint>? server, WireRequestClass requestClass,
        Func<ZabbixWireClient, CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        ZabbixConnectionOptions options = TrapperOptions;
        IReadOnlyList<DnsEndPoint> nodes = await ResolveTrapperAsync(server, cancellationToken).ConfigureAwait(false);
        string? token = await Connected.GetTokenAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(token) || requestClass == WireRequestClass.MayContainCredentials)
            RequireCredentialsProtected(nodes, options, requestClass);
        using ZabbixWireClient wire = ZabbixWireLinks.OpenClient(new ZabbixWireClientOptions
        {
            Server = string.Join(';', nodes.Distinct().Select(ZabbixEndPoint.Format)),
            Connection = options,
            Token = token,
            AllowUnencryptedCredentials = Connected.AllowsUnencryptedCredentials,
            Resilience = ZabbixRetryParameters.Wire(this),
        }, Connected.Loggers, Connected.Time);
        return await call(wire, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The names of the proxies the trapper's rows key by id (<c>queue.get</c> by proxy, <c>status.get</c>), from
    /// <c>proxy.get</c>: a view shows a person the name, and the id stays on the row. Best effort: a proxy the API does not
    /// return (deleted since, or not readable) has no name, and an API that refuses the call, can't be reached or doesn't
    /// answer in time leaves every row without one.
    /// Proxy 0, the server itself, is not asked for. Call inside an operation.
    /// </summary>
    /// <param name="ids">The proxies' ids.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <returns>Each name the API returned, by proxy id.</returns>
    private protected async Task<Dictionary<ulong, string>> ProxyNamesAsync(IEnumerable<ulong> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        Dictionary<ulong, string> names = [];
        ulong[] wanted = [.. ids.Where(id => id != 0).Distinct()];
        if (wanted.Length == 0) return names;
        try
        {
            var parameters = new ZabbixProxyGetParameters { ProxyIds = [.. wanted], Output = [ZabbixProxyFields.ProxyId, ZabbixProxyFields.Name] };
            foreach (ZabbixProxy proxy in await ZabbixClient.Proxies.ListAsync(parameters, cancellationToken).ConfigureAwait(false))
            {
                if (proxy.ProxyId is { } id && proxy.Name is { } name) names[id.Value] = name;
            }
        }
        catch (ZabbixRefusedException)
        {
            // Rows without names: the trapper's answer stands on its own.
        }
        catch (HttpRequestException)
        {
            // The API unreachable while the trapper answered: rows without names, as above.
        }
        catch (TimeoutException)
        {
            // The API too slow: rows without names, as above.
        }
        return names;
    }

    /// <summary>
    /// The names of the items the trapper's rows key by id (<c>queue.get</c>'s details) and of their hosts, from
    /// <c>item.get</c>: a host's visible name, else its technical name. Best effort, as <see cref="ProxyNamesAsync"/>.
    /// Call inside an operation.
    /// </summary>
    /// <param name="ids">The items' ids.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    /// <returns>Each item the API returned, its name and its host's, by item id.</returns>
    private protected async Task<Dictionary<ulong, (string? Item, string? Host)>> ItemNamesAsync(IEnumerable<ulong> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        Dictionary<ulong, (string? Item, string? Host)> names = [];
        ulong[] wanted = [.. ids.Distinct()];
        if (wanted.Length == 0) return names;
        try
        {
            var parameters = new ZabbixItemGetParameters
            {
                ItemIds = [.. wanted],
                Output = [ZabbixItemFields.ItemId, ZabbixItemFields.Name],
                SelectHosts = [ZabbixHostFields.HostName, ZabbixHostFields.VisibleName],
            };
            foreach (ZabbixItem item in await ZabbixClient.Items.ListAsync(parameters, cancellationToken).ConfigureAwait(false))
            {
                ZabbixHost? host = item.Hosts is { Count: > 0 } hosts ? hosts[0] : null;
                if (item.ItemId is { } id) names[id.Value] = (item.Name, host?.VisibleName ?? host?.HostName);
            }
        }
        catch (ZabbixRefusedException)
        {
            // Rows without names, as ProxyNamesAsync.
        }
        catch (HttpRequestException)
        {
            // As ProxyNamesAsync.
        }
        catch (TimeoutException)
        {
            // As ProxyNamesAsync.
        }
        return names;
    }

    /// <summary>
    /// Puts a name a person reads on a row as a note property (<c>Proxy</c>, <c>Item</c>, <c>Host</c>), beside the row's
    /// own id: the row's views show it. PowerShell keeps a note on the object itself, so it stays on a row reached through
    /// its parent too (<c>(Get-ZbxServerStatus).Proxies</c>).
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="name">The note's name.</param>
    /// <param name="value">The name it holds; <see langword="null"/> when there is none.</param>
    /// <returns>The row, wrapped.</returns>
    private protected static PSObject Note(object row, string name, string? value)
    {
        PSObject shell = PSObject.AsPSObject(row);
        shell.Properties.Remove(name);
        shell.Properties.Add(new PSNoteProperty(name, value));
        return shell;
    }

    // The rule of ZabbixWireClientOptions.AllowUnencryptedCredentials, extended to bodies that can carry their own
    // credentials: checked here first, so the refusal names this module's parameters. Every node is checked, since a
    // failover can reach any of them, before anything is written.
    private void RequireCredentialsProtected(IReadOnlyList<DnsEndPoint> nodes, ZabbixConnectionOptions options, WireRequestClass requestClass)
    {
        if (Connected.AllowsUnencryptedCredentials || options.Tls?.Mode is ZabbixTlsConnectMode.Psk or ZabbixTlsConnectMode.Certificate) return;
        string credential = requestClass == WireRequestClass.MayContainCredentials ? "credentials in the request" : "the token";
        foreach (DnsEndPoint node in nodes)
        {
            if (!IsLoopback(node.Host))
                throw new InvalidOperationException($"The trapper {ZabbixEndPoint.Format(node)} is another host and the connection to it is unencrypted, so {credential} would cross the network in clear; connect with -TrapperTls or give the command -Tls, or connect with -AllowUnencryptedCredential.");
        }
    }

    // The SDK's loopback host, whose rule is internal to it (ZabbixClientOptions.AllowsCredentialsTo): an address as the
    // socket reaches it, a name only when it is localhost.
    private static bool IsLoopback(string host)
        => IPAddress.TryParse(host, out IPAddress? address) ? IPAddress.IsLoopback(address) : string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
}
