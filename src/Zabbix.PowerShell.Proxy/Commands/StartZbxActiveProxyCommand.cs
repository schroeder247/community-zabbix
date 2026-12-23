// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts an active proxy as a session: it pulls the server's configuration on a cadence and uploads what its data providers return, until stopped.</para>
/// <para type="description">
/// The session is kept in this runspace under <c>-Name</c>. It runs the SDK's active proxy without a trapper: the proxy
/// pulls its configuration now and then every <c>-RefreshInterval</c> (10 seconds by default, Zabbix's <c>ProxyConfigFrequency</c>; change it live with
/// <c>Set-ZbxActiveProxy</c>), and uploads what the data providers registered with
/// <c>Register-ZbxActiveProxyDataProvider</c> return, every second, with the values <c>Write-ZbxActiveProxyHistory</c> queues; to send
/// a page of proxy data yourself, without the session, use <c>Send-ZbxProxyData</c>. A pull or an upload that fails is tried again with backoff, and a server that disables uploads
/// holds them until it enables them again. Pass <c>-PassThru</c> to write the session.
/// </para>
/// <para type="description">
/// A server that requires TLS from the proxy (its <c>tls_accept</c>) is reached with <c>-Psk</c> (the identity is <c>-ProxyName</c> unless
/// <c>-PskIdentity</c> says otherwise), or the certificate parameters, as the proxy's own <c>TLSConnect</c> would. The
/// proxy announces <c>-Version</c>, or without it the newest version the module knows, and adopts the server's own when
/// the server refuses that and names it. <c>Wait-ZbxSession</c> keeps a script running for as long as the proxy does.
/// </para>
/// <para type="description">
/// The command returns once the server has answered the first pull, so the next line of a script finds the proxy
/// configured. A refusal (a proxy the server doesn't know yet) returns the session with a warning that carries the server's
/// words, and the proxy keeps asking with backoff. A server that doesn't answer is asked again for up to <c>-Timeout</c>
/// (30 seconds by default); when it hasn't answered by then, or you press Ctrl+C, the proxy is stopped and no session is
/// kept, and a timeout is an OperationTimeout error. Pass <c>-NoWait</c> to return as soon as the proxy runs: it pulls the configuration in the
/// background, and the session's <c>Status.LastConfigured</c> (<c>Get-ZbxActiveProxy</c>) says when it arrived.
/// </para>
/// <para type="description">
/// Queued values wait in memory until the server takes them, and those still waiting when the session ends are lost. With
/// <c>-BufferMode Hybrid</c> or <c>Disk</c> they are kept in files under <c>-BufferPath</c>, and the next session of
/// the same proxy sends them; <c>-OfflineBuffer</c> says how long they're kept.
/// </para>
/// </summary>
/// <remarks>
/// No data source is registered by default: register one with <c>Register-ZbxActiveProxyDataProvider</c>, or queue
/// values with <c>Write-ZbxActiveProxyHistory</c>. The session's proxy is <see cref="ZabbixActiveProxy"/>, with
/// <see cref="ZabbixProxyOptions.UseTrapper"/> off.
/// </remarks>
[Cmdlet(VerbsLifecycle.Start, "ZbxActiveProxy", SupportsShouldProcess = true, DefaultParameterSetName = ParameterSets.Wait)]
[OutputType(typeof(ZabbixActiveProxySession))]
public sealed class StartZbxActiveProxyCommand : ZabbixWireCmdlet, IDynamicParameters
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

    /// <summary>
    /// How often to re-pull the configuration: Zabbix's time suffix (<c>'1m'</c>), seconds or a time span; 10 seconds when
    /// omitted, the default of Zabbix's <c>ProxyConfigFrequency</c>.
    /// </summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan RefreshInterval { get; set; } = new ZabbixProxyOptions().ConfigurationInterval;

    /// <summary>
    /// The proxy version to announce first (<c>7.0</c>); the newest the module knows when omitted. A server configures
    /// only a proxy of its own major.minor: one that refuses the version names its own, and the proxy adopts it, so the
    /// parameter is needed only to skip that first refusal. The session's <c>Version</c> says what it announces now.
    /// </summary>
    [Parameter]
    public Version? Version { get; set; }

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
    /// The directory the proxy's values are kept in, in a directory of their own named after <c>-ProxyName</c>; made when it isn't
    /// there. A session started again with the same
    /// <c>-ProxyName</c> sends what the last one left. A session holds its directory for itself: two that run at once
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

    /// <summary>
    /// How long to wait for the server's first answer: Zabbix's time suffix (<c>'30s'</c>), seconds or a time span; 30
    /// seconds by default. When it passes, the proxy is stopped and the command writes an OperationTimeout error. Not with
    /// <c>-NoWait</c>.
    /// </summary>
    [Parameter(ParameterSetName = ParameterSets.Wait)]
    [ZabbixDuration(MinimumSeconds = 1)]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Return as soon as the proxy runs, without waiting for the server's first configuration.
    /// </summary>
    /// <remarks>The SDK's <c>WaitForServerAtStart</c>, unset.</remarks>
    [Parameter(ParameterSetName = ParameterSets.NoWait, Mandatory = true)]
    public SwitchParameter NoWait { get; set; }

    /// <summary>Writes the session to the pipeline.</summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    private protected override string? DefaultPskIdentity => ProxyName;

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
        // The SDK's options, as an application's builder writes them with Configure(...).
        void Configure(ZabbixProxyOptions options)
        {
            if (Version is not null) options.Version = Version.ToString();
            options.ConfigurationInterval = RefreshInterval;
            options.Connection = connection;
            options.OfflineBuffer = OfflineBuffer;
            options.MemoryBufferSize = MemoryBufferSize;
            options.MemoryBufferAge = MemoryBufferAge;
            options.WaitForServerAtStart = !NoWait;                                     // a command finishes its action, within -Timeout
        }

        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        // TLS words that don't validate, certificate files that can't be read, or a session that can't start: one error,
        // and no session.
        // The wait is bounded on the context's clock. A start that ends early, by the timeout or by Ctrl+C, has already
        // stopped and disposed the proxy (the session host does on any failed start), so nothing is left running.
        bool timedOut = false;
        async Task<ZabbixActiveProxySession?> StartAsync(CancellationToken cancellationToken)
        {
            if (NoWait) return await ZabbixActiveProxySession.StartAsync(Name, ProxyName, nodes, Configure, BufferMode, BufferPath, time, cancellationToken).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(Timeout, time);
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                return await ZabbixActiveProxySession.StartAsync(Name, ProxyName, nodes, Configure, BufferMode, BufferPath, time, waiting.Token).ConfigureAwait(false);
            }
            // Once -Timeout has passed, the wait ended for want of an answer, however it surfaces: the token's cancellation, or
            // the TimeoutException of the last exchange's own deadline falling at the same moment, which the retry pipeline
            // returns rather than retry once the start is cancelled. Either is the start timeout the help describes.
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                timedOut = true;
                return null;
            }
            catch (TimeoutException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                timedOut = true;
                return null;
            }
        }
        bool ran = TryRun(StartAsync, out ZabbixActiveProxySession? session, Name);
        if (timedOut)
        {
            string server = ServerText(nodes);
            // An operation's failure, like a server that refused the connection: a non-terminating error, and no session.
            WriteError(new ErrorRecord(
                new TimeoutException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"the server '{server}' didn't answer the proxy's configuration request within {Timeout.TotalSeconds:0.###} seconds, so the proxy was stopped: pass -Timeout to wait longer, or -NoWait to start without waiting")),
                "ZabbixActiveProxyStartTimeout", ErrorCategory.OperationTimeout, Name));
            return;
        }
        if (ran && session is not null && !ZabbixContext.Sessions.TryAdd(session))
        {
            TryRun(async _ => await ((IAsyncDisposable)session!).DisposeAsync().ConfigureAwait(false), Name);
            WriteError(new ErrorRecord(new InvalidOperationException($"an active-proxy session named '{Name}' is already running"), "ZabbixActiveProxyNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        // A refusal ended the wait: the script learns why the proxy has no configuration, in the server's words, which the
        // status keeps until the server hands one over.
        if (!NoWait && session?.Status is { LastConfigured: null, LastRefusal: { } refused })
            WriteWarning($"the server '{ServerText(nodes)}' refused proxy '{ProxyName}' its configuration, so it has none yet and asks again with backoff: {refused}");
        if (session is not null && PassThru) WriteObject(session);
    }

    // The nodes as Zabbix's Server spells them: host:port, an IPv6 address bracketed, the nodes joined by ';'.
    private static string ServerText(IReadOnlyList<DnsEndPoint> nodes)
        => string.Join(';', nodes.Select(node => node.Host.Contains(':', StringComparison.Ordinal) ? $"[{node.Host}]:{node.Port}" : $"{node.Host}:{node.Port}"));

    private static class ParameterSets
    {
        public const string Wait = "Wait";
        public const string NoWait = "NoWait";
    }
}
