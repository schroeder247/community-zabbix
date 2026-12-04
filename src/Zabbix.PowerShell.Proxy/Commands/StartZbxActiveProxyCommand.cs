// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts an active proxy as a session: it pulls the server's configuration on a cadence and uploads what its data providers return, until stopped.</para>
/// <para type="description">
/// The session is kept in this runspace under <c>-Name</c>. It runs the SDK's active proxy without a trapper: the proxy
/// pulls its configuration now and then every <c>-RefreshInterval</c> (60 seconds by default; change it live with
/// <c>Set-ZbxActiveProxy</c>), and uploads what the data providers registered with
/// <c>Register-ZbxActiveProxyDataProvider</c> return, every second; to push history yourself, use
/// <c>Send-ZbxProxyData</c>. A pull or an upload that fails is tried again with backoff, and a server that disables uploads
/// holds them until it enables them again. Pass <c>-PassThru</c> to write the session. A server that requires TLS from
/// the proxy (its <c>tls_accept</c>) is reached with <c>-PskIdentity</c> and <c>-Psk</c>, or the certificate parameters,
/// as the proxy's own <c>TLSConnect</c> would.
/// </para>
/// </summary>
/// <remarks>
/// No data source is registered by default: register one with <c>Register-ZbxActiveProxyDataProvider</c>, or push
/// history with <c>Send-ZbxProxyData</c>. The session's proxy is <see cref="ZabbixActiveProxy"/>, with
/// <see cref="ZabbixProxyOptions.UseTrapper"/> off.
/// </remarks>
[Cmdlet(VerbsLifecycle.Start, "ZbxActiveProxy", SupportsShouldProcess = true)]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class StartZbxActiveProxyCommand : ZabbixWireCmdlet
{
    /// <summary>The name this session is kept under.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string Name { get; set; } = null!;

    /// <summary>The proxy's name as the server knows it.</summary>
    [Parameter(Mandatory = true, Position = 1)]
    [ValidateNotNullOrWhiteSpace]
    public string ProxyName { get; set; } = null!;

    /// <summary>
    /// The server: <c>host</c> or <c>host:port</c> (port 10051 when omitted; an IPv6 address with a port is bracketed,
    /// <c>[::1]:10051</c>). Several are the nodes of one HA cluster, tried in order.
    /// </summary>
    [Parameter(Mandatory = true, Position = 2)]
    [ValidateNotNullOrEmpty]
    [ZabbixEndPoint]
    public DnsEndPoint[] Server { get; set; } = null!;

    /// <summary>How often to re-pull the configuration: Zabbix's time suffix (<c>'1m'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The session is disposed through the async bridge (TryRun) when TryAdd loses the name race, and owned by ZabbixContext.Sessions (disposed on Stop-, Remove-Module or the runspace closing) once TryAdd succeeds; the analyzer cannot see either transfer across the assembly boundary.")]
    protected override void ProcessRecord()
    {
        if (ZabbixContext.Sessions.TryGet(Name, out ZabbixActiveProxySession? _))
        {
            WriteError(new ErrorRecord(new InvalidOperationException($"an active-proxy session named '{Name}' is already running"), "ZabbixActiveProxyNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        if (!ShouldProcess(Name, "Start active proxy")) return;

        TimeProvider time = ZabbixContext.Time;
        IReadOnlyList<DnsEndPoint> nodes = Server;
        var connection = new ZabbixConnectionOptions { Tls = TlsOptions };
        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        // TLS words that don't validate, certificate files that can't be read, or a session that can't start: one error,
        // and no session.
        if (TryRun(cancellationToken => ZabbixActiveProxySession.StartAsync(Name, ProxyName, nodes, RefreshInterval, connection, time, cancellationToken), out ZabbixActiveProxySession? session, Name)
            && !ZabbixContext.Sessions.TryAdd(session!))
        {
            TryRun(async _ => await ((IAsyncDisposable)session!).DisposeAsync().ConfigureAwait(false), Name);
            WriteError(new ErrorRecord(new InvalidOperationException($"an active-proxy session named '{Name}' is already running"), "ZabbixActiveProxyNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        if (session is not null && PassThru) WriteObject(session);
    }
}
