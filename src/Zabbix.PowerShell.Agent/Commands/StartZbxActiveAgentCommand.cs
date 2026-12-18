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
/// <c>-Name</c> (see <c>Get-ZbxActiveAgent</c>, <c>Stop-ZbxActiveAgent</c>); pass <c>-PassThru</c> to also write
/// it. Give <c>-PskIdentity</c> and <c>-Psk</c> to connect with a pre-shared key, or <c>-Certificate</c>,
/// <c>-CertificateKey</c> and <c>-CertificateAuthority</c> to connect with certificates (Zabbix's <c>TLSConnect</c>,
/// <c>-Tls</c>, chooses when both are given).
/// </para>
/// <para type="description">
/// The command returns once it has the server's first answer, so the next line of a script finds the agent connected.
/// The answer is the item list, or a refusal: a server that doesn't know the host yet has answered, so the command returns
/// the session, writes a warning with the server's words, and the agent keeps asking until the host exists
/// (<c>Initialize-ZbxAgentHost</c> creates it). When the server can't be reached it asks again with backoff for up to
/// <c>-Timeout</c> (30 seconds by default); when there is still no answer, or you press Ctrl+C, the agent is stopped and no
/// session is kept, and a timeout ends the command with an OperationTimeout error. Pass <c>-NoWait</c> to return as soon
/// as the agent runs: it asks for the list in the background, and the session's <c>AgentStatus.LastConfigured</c>
/// (<c>Get-ZbxActiveAgent</c>) says when it arrived.
/// </para>
/// </summary>
/// <remarks>
/// Runs a <see cref="ZabbixActiveAgentDestination"/>; its session state is not persisted.
/// </remarks>
[Cmdlet(VerbsLifecycle.Start, "ZbxActiveAgent", SupportsShouldProcess = true, DefaultParameterSetName = ParameterSets.Wait)]
[OutputType(typeof(ZabbixAgentSession))]
public sealed class StartZbxActiveAgentCommand : ZabbixAgentSessionCommand
{
    /// <summary>
    /// Where the agent sends, as Zabbix's <c>ServerActive</c> spells it: <c>host</c> or <c>host:port</c> (port 10051
    /// when omitted; an IPv6 address with a port is bracketed, <c>[::1]:10051</c>). In one string, <c>;</c> separates
    /// the nodes of one HA cluster, tried in order on failover (<c>'zbx1;zbx2'</c>), and <c>,</c> separates independent
    /// destinations, each sent every value (<c>'zbx-a,zbx-b'</c>); quote the text, because PowerShell reads a bare
    /// <c>;</c> as the end of the command. A list (<c>-Server zbx1, zbx2</c>) is the nodes of one HA cluster, as every
    /// other <c>-Server</c> reads it.
    /// </summary>
    [Parameter(Mandatory = true, Position = 2)]
    [ZabbixServerActive]
    [ValidateNotNull]
    public string Server { get; set; } = null!;

    /// <summary>Host metadata for auto-registration action filters.</summary>
    [Parameter]
    public string? HostMetadata { get; set; }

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
    /// How long to wait for the server's first answer: Zabbix's time suffix (<c>'30s'</c>), seconds or a time span; 30
    /// seconds by default. When it passes, the agent is stopped and the command ends with an OperationTimeout error. Not with
    /// <c>-NoWait</c>.
    /// </summary>
    [Parameter(ParameterSetName = ParameterSets.Wait)]
    [ZabbixDuration(MinimumSeconds = 1)]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Return as soon as the agent runs, without waiting for the server's first answer (the SDK's
    /// <c>WaitForServerAtStart</c> unset).
    /// </summary>
    [Parameter(ParameterSetName = ParameterSets.NoWait, Mandatory = true)]
    public SwitchParameter NoWait { get; set; }

    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The session is disposed through the async bridge (TryRun) when TryAdd loses the name race, and owned by ZabbixContext.Sessions (disposed on Stop-, Remove-Module or the runspace closing) once TryAdd succeeds; the analyzer cannot see either transfer across the assembly boundary.")]
    protected override void ProcessRecord()
    {
        if (NameInUse<ZabbixAgentSession>()) return;
        if (!ShouldProcess(Name, "Start active agent")) return;
        if (!TryPluginOptions(out ZabbixPluginOptions? plugins, out IConfiguration? pluginSettings)) return;

        ZabbixTlsOptions? tls;
        try
        {
            tls = ZabbixTlsParameters.Connecting(this, Tls);
        }
        catch (ZabbixParameterException failure)
        {
            WriteError(ZabbixErrors.From(failure, nameof(Tls)));
            return;
        }

        TimeProvider time = ZabbixContext.Time;
        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        // The SDK's options, as an application's builder writes them with Configure(...).
        void Configure(ZabbixActiveAgentOptions options)
        {
            options.HostName = HostName;
            options.HostMetadata = HostMetadata;
            options.ServerActive = Server;
            options.RefreshInterval = RefreshInterval;
            options.HeartbeatInterval = HeartbeatInterval;
            options.Connection.Tls = tls;
            options.WaitForServerAtStart = !NoWait;                                     // a command finishes its action, within -Timeout
            ApplyKeys(options.KeyRules, bundled => options.IncludeBundledItems = bundled);
        }
        // The wait is bounded on the context's clock. A start that ends early, by the timeout or by Ctrl+C, has already
        // stopped and disposed the agent (the session host does on any failed start), so nothing is left running.
        bool timedOut = false;
        async Task<ZabbixAgentSession?> StartAsync(CancellationToken cancellationToken)
        {
            if (NoWait) return await ZabbixAgentSession.StartActiveAsync(Name, Configure, plugins, pluginSettings, Handler, time, cancellationToken).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(Timeout, time);
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                return await ZabbixAgentSession.StartActiveAsync(Name, Configure, plugins, pluginSettings, Handler, time, waiting.Token).ConfigureAwait(false);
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
            ThrowTerminatingError(new ErrorRecord(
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
        if (session is not null && PassThru) WriteObject(session);
    }

    private static class ParameterSets
    {
        public const string Wait = "Wait";
        public const string NoWait = "NoWait";
    }
}
