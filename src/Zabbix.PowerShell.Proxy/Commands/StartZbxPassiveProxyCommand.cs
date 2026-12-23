// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;
using Community.Zabbix.Proxy;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts a passive proxy's listener as a session: the server pushes configuration and pulls history until stopped.</para>
/// <para type="description">
/// <c>-AllowedServer</c> is required: the addresses the server connects from, as a passive proxy's <c>Server=</c> line names
/// them; only they may push the configuration and pull history and tasks. <c>-AllowedPeer</c> adds the agents and
/// senders that report to the proxy, which the listener then admits too; anyone else is refused. Write history for the server to pull with
/// <c>Write-ZbxProxyHistory</c>.
/// </para>
/// <para type="description">
/// To take the server's connections over TLS, give the proxy's credentials
/// (<c>-PskIdentity</c> and <c>-Psk</c>, or <c>-Certificate</c>, <c>-CertificateKey</c> and <c>-CertificateAuthority</c>):
/// the listener then accepts those kinds only, unless <c>-TlsAccept</c> says otherwise. With <c>-Psk</c> alone the
/// identity is the proxy's name, <c>-Name</c>. <c>-AllowedPsk</c> admits agents and senders that each have a key of
/// their own.
/// </para>
/// <para type="description">
/// A server configures only a passive proxy that announces its own major.minor, and no message of the protocol tells
/// the proxy what that is. <c>-Version</c> says it. Without it the proxy announces the version of the server this
/// session is connected to (<c>Connect-ZbxServer</c>), and with no connection the newest version the module knows. A
/// proxy that announces the wrong one is asked for tasks and never configured: after 30 seconds of that the session
/// logs a warning, which the next command writes, that says so and names the version announced.
/// <c>Wait-ZbxSession</c> keeps a script running for as long as the proxy does.
/// </para>
/// <para type="description">
/// Queued values wait in memory until the server takes them, and those still waiting when the session ends are lost. With
/// <c>-BufferMode Hybrid</c> or <c>Disk</c> they are kept in files under <c>-BufferPath</c>, and the next session of the
/// same name hands them over; <c>-OfflineBuffer</c> says how long they're kept.
/// </para>
/// </summary>
/// <remarks><c>-AllowedServer</c> is required, as the SDK's passive proxy requires it.</remarks>
[Cmdlet(VerbsLifecycle.Start, "ZbxPassiveProxy", SupportsShouldProcess = true)]
[OutputType(typeof(ZabbixPassiveProxySession))]
public sealed class StartZbxPassiveProxyCommand : ZabbixTlsCmdlet, IDynamicParameters
{
    /// <summary>The name this session is kept under.</summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNullOrWhiteSpace]
    public string Name { get; set; } = null!;

    /// <summary>
    /// The server: the IP addresses, CIDR blocks and DNS names it connects from (a passive proxy's <c>Server=</c> line). Only
    /// they may push the configuration and pull history and tasks.
    /// </summary>
    [Parameter(Mandatory = true, Position = 1)]
    [ValidateNotNullOrEmpty]
    public string[] AllowedServer { get; set; } = null!;

    /// <summary>
    /// The agents and senders that report to the proxy: IP addresses, CIDR blocks and DNS names the listener admits beside
    /// the server. They may send values and ask for active checks, never act as the server.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string[]? AllowedPeer { get; set; }

    /// <summary>
    /// The addresses to bind, each at <c>-Port</c>, as Zabbix's <c>ListenIP</c> lists them; every IPv4 interface by default.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public IPAddress[] Address { get; set; } = [IPAddress.Any];

    /// <summary>The port; the proxy's trapper port (10051) by default.</summary>
    [Parameter]
    [ValidateRange(0, 65535)]
    public int Port { get; set; } = ZabbixWireClient.DefaultServerPort;

    /// <summary>
    /// The version the proxy announces: the server's own major.minor (<c>7.0</c>). No server message tells a passive
    /// proxy the server's version, and a server configures only a proxy of its own major.minor. When omitted, the version
    /// of the server this session is connected to (<c>Connect-ZbxServer</c>), else the newest the module knows; a server
    /// that then never configures the proxy is a warning in the session's log.
    /// </summary>
    [Parameter]
    public Version? Version { get; set; }

    /// <summary>
    /// The pre-shared keys of peers that report to the proxy, each under its own identity, beside the proxy's own
    /// (<c>-Psk</c>) and the keys of its hosts, which the server's configuration gives it: a hashtable of identity and key, <c>@{ 'web-01' = $key1; 'web-02' = './web-02.psk' }</c>, each key a
    /// secure string or the path of a key file (Zabbix's <c>TLSPSKFile</c>), 32 to 512 hex digits. The listener then
    /// accepts pre-shared-key connections unless <c>-TlsAccept</c> says otherwise.
    /// </summary>
    [Parameter]
    [ZabbixAllowedPsk]
    [ValidateNotNull]
    public System.Collections.IDictionary? AllowedPsk { get; set; }

    /// <summary>
    /// Which connections are accepted (Zabbix's <c>TLSAccept</c>): <c>Unencrypted</c>, <c>Psk</c>, <c>Certificate</c>,
    /// several as a list (<c>-TlsAccept Unencrypted,Psk</c>). When omitted, the kinds the credentials given allow
    /// (<c>Psk</c> with <c>-Psk</c>, <c>Certificate</c> with <c>-Certificate</c>), and unencrypted only when none is given.
    /// </summary>
    /// <remarks>
    /// An array so <c>-TlsAccept Unencrypted,Psk</c> binds: <c>ZabbixTlsAcceptModes</c> is <c>[Flags]</c>, but
    /// PowerShell only ORs several values together when the parameter's own type is an array; a scalar
    /// <c>ZabbixTlsAcceptModes?</c> rejects an array literal with "Cannot convert 'System.Object[]'".
    /// </remarks>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public ZabbixTlsAcceptModes[]? TlsAccept { get; set; }

    /// <summary>
    /// Where the proxy keeps the values the server hasn't taken yet, by the words of Zabbix proxy's <c>ProxyBufferMode</c>:
    /// <c>Memory</c> (the default), <c>Disk</c>, or <c>Hybrid</c>, which keeps them in memory and moves them to disk when the
    /// memory fills or a value has waited <c>-MemoryBufferAge</c>, and when the session stops. <c>Disk</c> and <c>Hybrid</c> need
    /// <c>-BufferPath</c>; <c>Hybrid</c> takes <c>-MemoryBufferSize</c> and <c>-MemoryBufferAge</c> too.
    /// </summary>
    /// <remarks>The SDK's <c>UseMemoryStore</c>, <c>UseFileStore</c> and <c>UseHybridStore</c>.</remarks>
    [Parameter]
    public ZabbixBufferMode BufferMode { get; set; }

    /// <summary>
    /// The directory the proxy's values are kept in, in a directory of their own named after <c>-Name</c>; made when it isn't
    /// there. A session started again under the same
    /// <c>-Name</c> keeps what the last one left for the server. A session holds its directory for itself: two that run at once
    /// can share <c>-BufferPath</c> under different names.
    /// </summary>
    private string? BufferPath => DynamicValue(nameof(BufferPath)) as string;

    /// <summary>
    /// How many bytes of memory the waiting values may take, estimated, before they move to disk: at least 128KB, 16MB when
    /// omitted (Zabbix proxy's <c>ProxyMemoryBufferSize</c>). Only <c>Hybrid</c> takes it.
    /// </summary>
    private long? MemoryBufferSize => DynamicValue(nameof(MemoryBufferSize)) as long?;

    /// <summary>
    /// How long a value may wait in memory before what memory holds moves to disk: Zabbix's time suffix (<c>'10m'</c>),
    /// seconds or a time span, 10 minutes to 10 days; no limit when omitted (Zabbix proxy's
    /// <c>ProxyMemoryBufferAge</c>). Only <c>Hybrid</c> takes it.
    /// </summary>
    private TimeSpan? MemoryBufferAge => DynamicValue(nameof(MemoryBufferAge)) as TimeSpan?;

    /// <summary>The dynamic parameters: <c>-BufferPath</c> beside a <c>-BufferMode</c> that keeps values on disk, and the memory's limits beside <c>Hybrid</c>.</summary>
    /// <returns>The parameters, or <see langword="null"/> when there are none.</returns>
    public object? GetDynamicParameters() => DynamicParameters();

    /// <inheritdoc/>
    private protected override void AddDynamicParameters(RuntimeDefinedParameterDictionary dynamic)
    {
        base.AddDynamicParameters(dynamic);
        if (BufferMode is ZabbixBufferMode.Disk or ZabbixBufferMode.Hybrid)
            dynamic.Add(nameof(BufferPath), DynamicParameter(nameof(BufferPath), typeof(string), mandatory: true, new ZabbixFilePathAttribute(), new ValidateNotNullOrWhiteSpaceAttribute()));
        if (BufferMode is ZabbixBufferMode.Hybrid)
        {
            dynamic.Add(nameof(MemoryBufferSize), DynamicParameter(nameof(MemoryBufferSize), typeof(long), new ValidateRangeAttribute(128 * 1024L, long.MaxValue)));
            dynamic.Add(nameof(MemoryBufferAge), DynamicParameter(nameof(MemoryBufferAge), typeof(TimeSpan), new ZabbixDurationAttribute { MinimumSeconds = 600, MaximumSeconds = 864000 }));
        }
    }

    /// <summary>
    /// How long a value the server hasn't taken is kept (Zabbix's <c>ProxyOfflineBuffer</c>): Zabbix's time suffix
    /// (<c>'12h'</c>), seconds or a time span, 1 hour to 30 days; 1 hour when omitted. An older value is dropped, never sent.
    /// </summary>
    [Parameter]
    [ZabbixDuration(MinimumSeconds = 3600, MaximumSeconds = 2592000)]
    public TimeSpan OfflineBuffer { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The session is disposed through the async bridge (TryRun) when TryAdd loses the name race, and owned by ZabbixContext.Sessions (disposed on Stop-, Remove-Module or the runspace closing) once TryAdd succeeds; the analyzer cannot see either transfer across the assembly boundary.")]
    protected override void ProcessRecord()
    {
        if (ZabbixContext.Sessions.TryGet(Name, out ZabbixProxySession? _))
        {
            WriteError(new ErrorRecord(new InvalidOperationException($"a passive-proxy session named '{Name}' is already running"), "ZabbixPassiveProxyNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        // The words are checked before the question is asked: nobody confirms a start that is then refused.
        ZabbixTlsAcceptModes accept;
        ZabbixTlsOptions? tls;
        try
        {
            (accept, tls) = ZabbixTlsParameters.Listening(this, TlsAccept, defaultPskIdentity: Name, allowsOtherPsks: AllowedPsk is { Count: > 0 });
        }
        catch (ZabbixParameterException failure)
        {
            ThrowTerminatingError(ZabbixErrors.From(failure, failure.ParamName));
            return;
        }
        if (!ShouldProcess(Name, "Start passive proxy")) return;

        // The server's own version when this session knows it, the one a passive proxy must announce.
        Version announced = Version ?? ZabbixContext.Current?.ApiVersion ?? ZabbixProxyUplink.DefaultVersion;
        if (Version is null) WriteVerbose($"Announcing proxy version {announced.ToString(2)}{(ZabbixContext.Current?.ApiVersion is null ? ", the newest the module knows" : ", the connected server's")}; -Version says another.");
        IReadOnlyDictionary<string, string> allowedPsks = ZabbixAllowedPskAttribute.Read(AllowedPsk);
        // The SDK's options, as an application's builder writes them with Configure(...).
        void Configure(ZabbixProxyOptions options)
        {
            options.Version = announced.ToString();
            options.Trapper.Address = string.Join(',', Address.Select(address => address.ToString()));
            options.Trapper.Port = Port;
            options.Server = string.Join(',', AllowedServer);
            foreach (string peer in AllowedPeer ?? []) options.Trapper.AllowedPeers.Add(peer);
            foreach ((string identity, string key) in allowedPsks) options.Trapper.AllowedPsks[identity] = key;
            (options.Trapper.TlsAccept, options.Trapper.Tls) = (accept, tls);
            options.OfflineBuffer = OfflineBuffer;
            options.MemoryBufferSize = MemoryBufferSize;
            options.MemoryBufferAge = MemoryBufferAge;
        }

        TimeProvider time = ZabbixContext.Time;
        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        if (TryRun(cancellationToken => ZabbixPassiveProxySession.StartAsync(Name, Configure, BufferMode, BufferPath, time, cancellationToken), out ZabbixPassiveProxySession? session, Name)
            && !ZabbixContext.Sessions.TryAdd<ZabbixProxySession>(session!))
        {
            TryRun(async _ => await ((IAsyncDisposable)session!).DisposeAsync().ConfigureAwait(false), Name);
            WriteError(new ErrorRecord(new InvalidOperationException($"a passive-proxy session named '{Name}' is already running"), "ZabbixPassiveProxyNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        if (session is not null && PassThru) WriteObject(session);
    }

    private protected override IReadOnlyDictionary<string, string> OptionParameters => s_optionParameters;

    // The options the command sets under another name.
    private static readonly System.Collections.Frozen.FrozenDictionary<string, string> s_optionParameters
        = System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary([new KeyValuePair<string, string>("Server", nameof(AllowedServer))], StringComparer.Ordinal);
}
