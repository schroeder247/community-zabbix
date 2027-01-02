// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using Community.Zabbix.Hosting;
using Community.Zabbix.PowerShell.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts an active agent as a session: it asks its servers which items to collect, answers the
/// built-in keys, and pushes <c>agent data</c> until stopped.</para>
/// <para type="description">
/// The session is kept in this runspace under
/// <c>-Name</c> (see <c>Get-ZbxSession</c>, <c>Stop-ZbxSession</c>); pass <c>-PassThru</c> to also write
/// it. Give <c>-Psk</c> to connect with a pre-shared key (its identity is the host's name unless <c>-PskIdentity</c> says
/// otherwise), or <c>-Certificate</c>,
/// <c>-CertificateKey</c> and <c>-CertificateAuthority</c> to connect with certificates (Zabbix's <c>TLSConnect</c>,
/// <c>-Tls</c>, chooses when both are given).
/// </para>
/// <para type="description">
/// <c>-Path</c> takes the settings from an agent's configuration file, <c>zabbix_agentd.conf</c> or
/// <c>zabbix_agent2.conf</c>, as Zabbix's agent reads it. A parameter given beside it wins over the file's setting: the
/// key rules of <c>-KeyRule</c> replace the file's list, and a TLS parameter replaces all of the file's TLS settings.
/// </para>
/// <para type="description">
/// The command returns once it has the server's first answer, so the next line of a script finds the agent connected.
/// The answer is the item list, or a refusal: a server that doesn't know the host yet has answered, so the command returns
/// the session, writes a warning with the server's words, and the agent keeps asking until the host exists
/// (<c>Initialize-ZbxAgentHost</c> creates it). When the server can't be reached it asks again with backoff for up to
/// <c>-Timeout</c> (30 seconds by default); when there is still no answer, or you press Ctrl+C, the agent is stopped and no
/// session is kept, and a timeout is an OperationTimeout error. Pass <c>-NoWait</c> to return as soon
/// as the agent runs: it asks for the list in the background, and the session's <c>AgentStatus.LastConfigured</c>
/// (<c>Get-ZbxSession</c>) says when it arrived. <c>Wait-ZbxSession</c> keeps a script running for as long as the
/// agent does.
/// </para>
/// <para type="description">
/// The values the server hasn't taken wait in memory, and those still waiting when the session ends are lost. With
/// <c>-BufferMode Hybrid</c> or <c>Disk</c> they are kept in files under <c>-BufferPath</c>, and the next session of the
/// same name sends them, oldest first.
/// </para>
/// </summary>
/// <remarks>
/// Runs a <see cref="ZabbixActiveAgentDestination"/>; of its state only the values waiting are persisted, with <c>-BufferMode</c>.
/// </remarks>
[Cmdlet(VerbsLifecycle.Start, "ZbxActiveAgent", SupportsShouldProcess = true, DefaultParameterSetName = ParameterSets.Wait)]
[OutputType(typeof(ZabbixAgentSession))]
public sealed class StartZbxActiveAgentCommand : ZabbixAgentSessionCommand, IDynamicParameters
{
    /// <summary>
    /// Where the agent sends, as Zabbix's <c>ServerActive</c> spells it: <c>host</c> or <c>host:port</c> (port 10051
    /// when omitted; an IPv6 address with a port is bracketed, <c>[::1]:10051</c>). In one string, <c>;</c> separates
    /// the nodes of one HA cluster, tried in order on failover (<c>'zbx1;zbx2'</c>), and <c>,</c> separates independent
    /// destinations, each sent every value (<c>'zbx-a,zbx-b'</c>); quote the text, because PowerShell reads a bare
    /// <c>;</c> as the end of the command. A list (<c>-Server zbx1, zbx2</c>) is the nodes of one HA cluster, as every
    /// other <c>-Server</c> reads it.
    /// </summary>
    [Parameter(Mandatory = true, Position = 1, ParameterSetName = ParameterSets.Wait)]
    [Parameter(Mandatory = true, Position = 1, ParameterSetName = ParameterSets.NoWait)]
    [Parameter(Position = 1, ParameterSetName = ParameterSets.PathWait)]
    [Parameter(Position = 1, ParameterSetName = ParameterSets.PathNoWait)]
    [ZabbixServerActive]
    [ValidateNotNull]
    public string Server { get; set; } = null!;

    /// <summary>
    /// A Zabbix agent's configuration file (<c>/etc/zabbix/zabbix_agentd.conf</c>, <c>zabbix_agent2.conf</c>) to take the
    /// settings from: its <c>ServerActive</c>, <c>Hostname</c>, <c>HostMetadata</c>, timeouts, buffer, key rules and TLS files. A
    /// parameter given beside it wins over the file's. What the SDK can't hold as the file means it is refused, with the line.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSets.PathWait)]
    [Parameter(Mandatory = true, ParameterSetName = ParameterSets.PathNoWait)]
    [ZabbixFilePath]
    [ValidateNotNullOrEmpty]
    public string? Path { get; set; }

    /// <summary>Host metadata for auto-registration action filters (Zabbix's <c>HostMetadata</c>). Not with <c>-HostMetadataItem</c>.</summary>
    [Parameter]
    public string? HostMetadata { get; set; }

    /// <summary>
    /// The item key whose value is the host metadata (Zabbix's <c>HostMetadataItem</c>), read from the agent's own items
    /// each time it asks for its checks: <c>system.uname</c>, or a key a <c>-Handler</c> answers. Not with
    /// <c>-HostMetadata</c>. A key that a <c>-Handler</c> scriptblock answers needs <c>-NoWait</c>: a scriptblock answers
    /// once the session has started.
    /// </summary>
    [Parameter]
    [ValidateNotNull]
    [ZabbixValue<ZabbixItemKey>(Required = true)]
    [ZabbixAgentKeyCompleter]
    public ZabbixItemKey? HostMetadataItem { get; set; }

    /// <summary>
    /// How long one check may take before the agent reports it as timed out: Zabbix's time suffix (<c>'10s'</c>), seconds
    /// or a time span; 3 seconds when omitted, as Zabbix's <c>Timeout</c> is. A scriptblock handler that calls a service
    /// on its first run may need more.
    /// </summary>
    [Parameter]
    [ZabbixDuration(MinimumSeconds = 1)]
    public TimeSpan CheckTimeout { get; set; } = new ZabbixActiveAgentOptions().CheckTimeout;

    /// <summary>How often to re-ask which items to collect: Zabbix's time suffix (<c>'5s'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How often to send an empty heartbeat when nothing else is flowing: Zabbix's time suffix (<c>'1m'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration]
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How the connection is protected (Zabbix's <c>TLSConnect</c>): <c>Unencrypted</c>, <c>Psk</c> or
    /// <c>Certificate</c> (or <c>cert</c>). When omitted, <c>Psk</c> if <c>-Psk</c> or
    /// <c>-PskIdentity</c> is given, <c>Certificate</c> if a certificate parameter is, and unencrypted if neither is.
    /// </summary>
    [Parameter]
    [ZabbixTlsMode]
    public ZabbixTlsConnectMode? Tls { get; set; }

    /// <summary>
    /// Where the agent keeps the values the server hasn't taken yet, by the words of Zabbix proxy's <c>ProxyBufferMode</c>:
    /// <c>Memory</c> (the default), <c>Disk</c>, or <c>Hybrid</c>, which keeps them in memory and moves them to disk when the
    /// memory fills or a value has waited <c>-MemoryBufferAge</c>, and when the session stops. <c>Disk</c> and <c>Hybrid</c> need
    /// <c>-BufferPath</c>; <c>Hybrid</c> takes <c>-MemoryBufferSize</c> and <c>-MemoryBufferAge</c> too.
    /// </summary>
    /// <remarks>The SDK's <c>UseMemoryStore</c>, <c>UseFileStore</c> and <c>UseHybridStore</c>.</remarks>
    [Parameter]
    public ZabbixBufferMode BufferMode { get; set; }

    /// <summary>
    /// The directory the agent's values are kept in, in a directory of their own named after the session; made when it isn't
    /// there. A session started again under the same <c>-Name</c> and
    /// <c>-Server</c> sends what the last one left. A session holds its directory for itself: two that run at once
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
    /// How long to wait for the server's first answer: Zabbix's time suffix (<c>'30s'</c>), seconds or a time span; 30
    /// seconds by default. When it passes, the agent is stopped and the command writes an OperationTimeout error. Not with
    /// <c>-NoWait</c>.
    /// </summary>
    [Parameter(ParameterSetName = ParameterSets.Wait)]
    [Parameter(ParameterSetName = ParameterSets.PathWait)]
    [ZabbixDuration(MinimumSeconds = 1)]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Return as soon as the agent runs, without waiting for the server's first answer.
    /// </summary>
    /// <remarks>The SDK's <c>WaitForServerAtStart</c>, unset.</remarks>
    [Parameter(ParameterSetName = ParameterSets.NoWait, Mandatory = true)]
    [Parameter(ParameterSetName = ParameterSets.PathNoWait, Mandatory = true)]
    public SwitchParameter NoWait { get; set; }

    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The session is disposed through the async bridge (TryRun) when TryAdd loses the name race, and owned by ZabbixContext.Sessions (disposed on Stop-, Remove-Module or the runspace closing) once TryAdd succeeds; the analyzer cannot see either transfer across the assembly boundary.")]
    private protected override void ProcessInput()
    {
        // The arguments are checked before the question is asked: nobody confirms a start that is then refused.
        IConfigurationSection? file = Path is null ? null : ReadAgentFile(Path, ZabbixConfigurationSections.ActiveAgents, "ServerActive");
        if (file is not null) TakeSettings(file);
        if (HostMetadata is not null && HostMetadataItem is not null)
            RefuseArguments(new ZabbixParameterException("ZabbixHostMetadataAmbiguous", nameof(HostMetadataItem), "-HostMetadata gives the metadata and -HostMetadataItem names the item that answers it: give one of them."));
        // A -Handler scriptblock answers once the session exists, and a start that waits for the server's first answer
        // asks the metadata item before that: the two would wait for each other until the check times out.
        if (!NoWait && HostMetadataItem is { } metadataItem && Handler.Any(binding => string.Equals(binding.KeyName, metadataItem.Name, StringComparison.Ordinal)))
        {
            RefuseArguments(new ZabbixParameterException("ZabbixHostMetadataItemNeedsNoWait", nameof(HostMetadataItem),
                $"-HostMetadataItem names {metadataItem.Name}, which a -Handler scriptblock answers, and a scriptblock answers once the session has started: start with -NoWait, or give the text with -HostMetadata."));
        }
        if (!TryPluginOptions(out ZabbixPluginOptions? plugins, out IConfiguration? pluginSettings)) return;
        ZabbixTlsOptions? tls = null;
        try
        {
            tls = ZabbixTlsParameters.Connecting(this, Tls, DefaultPskIdentity);
        }
        catch (ZabbixParameterException failure)
        {
            RefuseArguments(failure);
        }
        if (NameInUse<ZabbixAgentSession>()) return;
        if (!ShouldProcess(Name, "Start active agent")) return;

        IReadOnlyList<ZabbixAgentHandlerBinding> handlers = CapturedHandlers();
        TimeProvider time = ZabbixContext.Time;
        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        // The SDK's options, as an application's builder writes them with Configure(...).
        void Configure(ZabbixActiveAgentOptions options)
        {
            file?.Bind(options);
            options.HostName = HostName;
            options.HostMetadata = HostMetadata;
            options.HostMetadataItem = HostMetadataItem?.ToString();
            options.CheckTimeout = CheckTimeout;
            options.ServerActive = Server;
            options.RefreshInterval = RefreshInterval;
            options.HeartbeatInterval = HeartbeatInterval;
            if (tls is not null || file is null) options.Connection.Tls = tls;
            if (MemoryBufferSize is { } memoryBufferSize) options.MemoryBufferSize = memoryBufferSize;
            options.MemoryBufferAge = MemoryBufferAge;
            options.WaitForServerAtStart = !NoWait;                                     // a command finishes its action, within -Timeout
            ApplyKeys(options.KeyRules, bundled => options.IncludeBundledItems = bundled);
        }
        // The wait is bounded on the context's clock. A start that ends early, by the timeout or by Ctrl+C, has already
        // stopped and disposed the agent (the session host does on any failed start), so nothing is left running.
        bool timedOut = false;
        async Task<ZabbixAgentSession?> StartAsync(CancellationToken cancellationToken)
        {
            if (NoWait) return await ZabbixAgentSession.StartActiveAsync(Name, Configure, BufferMode, BufferPath, plugins, pluginSettings, handlers, time, cancellationToken).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(Timeout, time);
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                return await ZabbixAgentSession.StartActiveAsync(Name, Configure, BufferMode, BufferPath, plugins, pluginSettings, handlers, time, waiting.Token).ConfigureAwait(false);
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
        bool ran = TryRun(StartAsync, out ZabbixAgentSession? session, Name);
        if (timedOut)
        {
            // An operation's failure, like a server that refused the connection: a non-terminating error, and no session.
            WriteError(new ErrorRecord(
                new TimeoutException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"the server '{Server}' did not answer within {Timeout.TotalSeconds:0.###} seconds (no first answer, not even a refusal), so the agent was stopped: pass -Timeout to wait longer, or -NoWait to start without waiting")),
                "ZabbixAgentStartTimeout", ErrorCategory.OperationTimeout, Name));
            return;
        }
        if (ran && session is not null && !ZabbixContext.Sessions.TryAdd(session))
        {
            TryRun(async cancellationToken => { await ((IAsyncDisposable)session!).DisposeAsync().ConfigureAwait(false); return true; }, out _, Name);
            WriteError(new ErrorRecord(new InvalidOperationException($"an agent session named '{Name}' is already running"), "ZabbixAgentNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        // A refusal was the server's first answer: the session runs and keeps asking, and the server's words say why.
        if (session?.AgentStatus is { LastConfigured: null, LastRefusal: { } refusal })
            WriteWarning($"the server's first answer, from '{Server}' for host '{HostName}', was a refusal: {refusal}. The agent keeps asking; if the host doesn't exist yet, Initialize-ZbxAgentHost -Session '{Name}' creates it with the agent's items.");
        if (session is not null && PassThru) WriteResult(session);
    }

    // The file's settings that are parameters too, each where its parameter wasn't given.
    private void TakeSettings(IConfigurationSection file)
    {
        var settings = new ZabbixActiveAgentOptions();
        file.Bind(settings);
        bool Takes(string parameter, string option) => !Given(parameter) && file[option] is not null;
        if (Takes(nameof(Server), nameof(settings.ServerActive))) Server = settings.ServerActive!;
        if (Takes(nameof(HostName), nameof(settings.HostName))) HostName = settings.HostName;
        // One of the two gives the metadata: a parameter for either puts both of the file's aside.
        if (!Given(nameof(HostMetadata)) && !Given(nameof(HostMetadataItem)))
        {
            HostMetadata = settings.HostMetadata;
            HostMetadataItem = settings.HostMetadataItem is { } item ? ZabbixItemKey.Parse(item) : null;
        }
        if (Takes(nameof(CheckTimeout), nameof(settings.CheckTimeout))) CheckTimeout = settings.CheckTimeout;
        if (Takes(nameof(RefreshInterval), nameof(settings.RefreshInterval))) RefreshInterval = settings.RefreshInterval;
        if (Takes(nameof(HeartbeatInterval), nameof(settings.HeartbeatInterval))) HeartbeatInterval = settings.HeartbeatInterval;
    }

    private static class ParameterSets
    {
        public const string Wait = "Wait";
        public const string NoWait = "NoWait";
        public const string PathWait = "PathWait";
        public const string PathNoWait = "PathNoWait";
    }
}
