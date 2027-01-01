// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Management.Automation;
using System.Net;
using Community.Zabbix.PowerShell.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Starts a passive agent as a session: a listener that answers the built-in keys to whichever server asks, until stopped.</para>
/// <para type="description">
/// <c>-AllowedPeer</c> is required, as Zabbix's own agent requires <c>Server=</c>: the listener accepts connections only
/// from the peers it names. Give the agent's credentials (<c>-PskIdentity</c> and <c>-Psk</c>, or <c>-Certificate</c>,
/// <c>-CertificateKey</c> and <c>-CertificateAuthority</c>) to require TLS: the listener then accepts those kinds only,
/// unless <c>-TlsAccept</c> (Zabbix's <c>TLSAccept</c>) says otherwise (<c>-TlsAccept Unencrypted,Psk</c> while a
/// server moves over).
/// </para>
/// <para type="description">
/// <c>-Path</c> takes the settings from an agent's configuration file, <c>zabbix_agentd.conf</c> or
/// <c>zabbix_agent2.conf</c>, as Zabbix's agent reads it: <c>-AllowedPeer</c> is then the file's <c>Server</c>. A parameter given
/// beside it wins over the file's setting: the key rules of <c>-KeyRule</c> replace the file's list, and a TLS parameter
/// replaces all of the file's TLS settings.
/// </para>
/// </summary>
[Cmdlet(VerbsLifecycle.Start, "ZbxPassiveAgent", SupportsShouldProcess = true, DefaultParameterSetName = ParameterSets.Default)]
[OutputType(typeof(ZabbixAgentSession))]
public sealed class StartZbxPassiveAgentCommand : ZabbixAgentSessionCommand
{
    /// <summary>Who may connect: IP addresses, CIDR blocks and DNS names (Zabbix's <c>Server=</c> line).</summary>
    [Parameter(Mandatory = true, Position = 1, ParameterSetName = ParameterSets.Default)]
    [Parameter(Position = 1, ParameterSetName = ParameterSets.Path)]
    [ValidateNotNullOrEmpty]
    public string[] AllowedPeer { get; set; } = null!;

    /// <summary>
    /// A Zabbix agent's configuration file (<c>/etc/zabbix/zabbix_agentd.conf</c>, <c>zabbix_agent2.conf</c>) to take the
    /// settings from: its <c>Server</c>, <c>Hostname</c>, <c>ListenIP</c>, <c>ListenPort</c>, <c>Timeout</c>, key rules and TLS
    /// files. A parameter given beside it wins over the file's. What the SDK can't hold as the file means it is refused, with
    /// the line.
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = ParameterSets.Path)]
    [ZabbixFilePath]
    [ValidateNotNullOrEmpty]
    public string? Path { get; set; }

    /// <summary>
    /// The addresses to bind, each at <c>-Port</c>, as Zabbix's <c>ListenIP</c> lists them; every IPv4 interface by default.
    /// </summary>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public IPAddress[] Address { get; set; } = [IPAddress.Any];

    /// <summary>The port; the agent port (10050) by default.</summary>
    [Parameter]
    [ValidateRange(0, 65535)]
    public int Port { get; set; } = ZabbixWireClient.DefaultAgentPort;

    /// <summary>How long one key may take when the request does not say: Zabbix's time suffix (<c>'3s'</c>), seconds or a time span.</summary>
    [Parameter]
    [ZabbixDuration(MinimumSeconds = 1)]
    public TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(3);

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
    /// The pre-shared keys of peers that each have their own, beside the agent's (<c>-Psk</c>): a hashtable of identity
    /// and key, <c>@{ 'proxy-dmz' = $key; 'server' = './server.psk' }</c>, each key a secure string or the path of a key
    /// file (Zabbix's <c>TLSPSKFile</c>), 32 to 512 hex digits. The listener then accepts pre-shared-key connections
    /// unless <c>-TlsAccept</c> says otherwise.
    /// </summary>
    [Parameter]
    [ZabbixAllowedPsk]
    [ValidateNotNull]
    public System.Collections.IDictionary? AllowedPsk { get; set; }

    /// <inheritdoc/>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The session is disposed through the async bridge (TryRun) when TryAdd loses the name race, and owned by ZabbixContext.Sessions (disposed on Stop-, Remove-Module or the runspace closing) once TryAdd succeeds; the analyzer cannot see either transfer across the assembly boundary.")]
    private protected override void ProcessInput()
    {
        // The arguments are checked before the question is asked: nobody confirms a start that is then refused.
        IConfigurationSection? file = Path is null ? null : ReadAgentFile(Path, ZabbixConfigurationSections.PassiveAgents, "Server");
        if (file is not null && !Given(nameof(HostName)) && file[nameof(ZabbixPassiveAgentOptions.HostName)] is { } hostName) HostName = hostName;
        if (!TryPluginOptions(out ZabbixPluginOptions? plugins, out IConfiguration? pluginSettings)) return;
        ZabbixTlsAcceptModes accept = default;
        ZabbixTlsOptions? tls = null;
        try
        {
            (accept, tls) = ZabbixTlsParameters.Listening(this, TlsAccept, DefaultPskIdentity, allowsOtherPsks: AllowedPsk is { Count: > 0 });
        }
        catch (ZabbixParameterException failure)
        {
            RefuseArguments(failure);
        }
        if (NameInUse<ZabbixAgentSession>()) return;
        if (!ShouldProcess(Name, "Start passive agent")) return;

        IReadOnlyDictionary<string, string> allowedPsks = ZabbixAllowedPskAttribute.Read(AllowedPsk);
        // The SDK's options, as an application's builder writes them with Configure(...).
        void Configure(ZabbixPassiveAgentOptions options)
        {
            file?.Bind(options);
            // A parameter that was given, or whose setting the file doesn't have.
            bool Applies(string parameter, string option) => Given(parameter) || file?[option] is null;
            options.HostName = HostName;
            if (Applies(nameof(Address), nameof(options.Address))) options.Address = string.Join(',', Address.Select(address => address.ToString()));
            if (Applies(nameof(Port), nameof(options.Port))) options.Port = Port;
            if (Applies(nameof(CheckTimeout), nameof(options.CheckTimeout))) options.CheckTimeout = CheckTimeout;
            if (file is null || tls is not null || TlsAccept is not null || AllowedPsk is not null)
            {
                options.TlsAccept = accept;
                options.Tls = tls;
            }
            if (AllowedPeer is not null)
            {
                options.AllowedPeers.Clear();
                foreach (string peer in AllowedPeer) options.AllowedPeers.Add(peer);
            }
            foreach ((string identity, string key) in allowedPsks) options.AllowedPsks[identity] = key;
            ApplyKeys(options.KeyRules, bundled => options.IncludeBundledItems = bundled);
        }

        IReadOnlyList<ZabbixAgentHandlerBinding> handlers = CapturedHandlers();
        TimeProvider time = ZabbixContext.Time;
        using Activity? span = ZabbixPowerShellTelemetry.StartCommandSpan(MyInvocation.MyCommand.Name);
        if (TryRun(cancellationToken => ZabbixAgentSession.StartPassiveAsync(Name, Configure, plugins, pluginSettings, handlers, time, cancellationToken), out ZabbixAgentSession? session, Name)
            && !ZabbixContext.Sessions.TryAdd(session!))
        {
            TryRun(async cancellationToken => { await ((IAsyncDisposable)session!).DisposeAsync().ConfigureAwait(false); return true; }, out _, Name);
            WriteError(new ErrorRecord(new InvalidOperationException($"an agent session named '{Name}' is already running"), "ZabbixAgentNameInUse", ErrorCategory.ResourceExists, Name));
            return;
        }
        if (session is not null && PassThru) WriteResult(session);
    }

    private static class ParameterSets
    {
        public const string Default = "Default";
        public const string Path = "Path";
    }
}
