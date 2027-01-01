// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Threading.Channels;
using Community.Zabbix.Listening;
using Community.Zabbix.Proxy;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Represents the options of one proxy. A builder's verbs write them as named options, and a file's <c>Proxies:{name}</c>
/// section binds them. The name is the proxy's name, and its name as the server knows it unless <see cref="HostName"/> says another. Each knob is the upstream proxy's configuration
/// parameter of the same meaning, with its default. The public members are the keys; a chosen store, the providers and the
/// handlers are what only code can give, through the builder's verbs. Whether a proxy is active or passive is its class:
/// a file's row says it with its <c>Mode</c> key, which
/// <see cref="ZabbixProxiesServiceCollectionExtensions.AddZabbixProxies"/> reads to choose the class.
/// </summary>
public sealed class ZabbixProxyOptions : IValidatableObject
{
    /// <summary>
    /// The proxy's name: what its logs, metrics and status call it and, unless <see cref="HostName"/> is set, its name as
    /// the server knows it. Required when the proxy is constructed directly. A registration's name takes its place.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// The proxy's name as the server knows it, which an active proxy sends with every request; Zabbix proxy's
    /// <c>Hostname</c>. The proxy's own name when unset. Set it where the two differ: the server's name holds a character
    /// a configuration key or an environment variable cannot (<c>dmz-proxy</c> as <c>Proxies__dmz-proxy__Server</c>), or
    /// one process runs the proxies of two servers that both call theirs the same. A passive proxy sends no name.
    /// </summary>
    public string? HostName { get; set; }

    /// <summary>
    /// The server, as Zabbix's proxy reads its <c>Server</c> line in either mode. An active proxy's is the server it reports
    /// to: <c>host</c>, <c>host:port</c> or <c>[ipv6]:port</c>, on port 10051 when it names none, or the nodes of one HA
    /// cluster joined by <c>;</c>, tried in order; a proxy reports to one server or one cluster, so a <c>,</c> is refused,
    /// as Zabbix's proxy refuses it (a builder's <c>WithServer</c> adds each node to it). A passive proxy's is <b>required</b>: the
    /// addresses, CIDR blocks and DNS names its server connects from, comma-separated (a builder's <c>AllowServer</c>
    /// adds one). Only they may push <c>proxy config</c> and pull <c>proxy data</c> and <c>proxy tasks</c>; the agents and
    /// senders the trapper's allowed peers admit may not. The listener admits them beside its allowed peers.
    /// </summary>
    public string? Server { get; set; }

    /// <summary>
    /// Whether a builder's <c>WithServer</c> wrote <see cref="Server"/>: the first <c>WithServer</c> replaces a server that
    /// configuration set, and each later one adds the next node.
    /// </summary>
    internal bool ServerFromVerb { get; set; }

    /// <inheritdoc cref="ZabbixConnectionOptions"/>
    [ValidateObjectMembers(typeof(Protocol.ZabbixConnectionOptionsValidator))]
    public ZabbixConnectionOptions Connection { get; set; } = new();

    /// <summary>
    /// The protocol version announced: <c>major.minor[.patch]</c>. A server serves configuration only to its own
    /// major.minor. An active proxy announces <c>7.4.0</c> when this is not set and
    /// adopts the version a refusing server names. A passive proxy must have it set, to the server's: no server message
    /// says its version to a passive proxy, and one of another version is rated unsupported or outdated and never
    /// configured (<c>proxy.c</c> <c>zbx_get_proxy_compatibility</c>, 8.0:3007-3031), so
    /// <see cref="ZabbixPassiveProxyServiceCollectionExtensions.AddZabbixPassiveProxy"/> fails at start without it.
    /// </summary>
    public string? Version { get; set; }

    /// <summary>
    /// How often an active proxy pulls its configuration; Zabbix's <c>ProxyConfigFrequency</c>. A running proxy reads it
    /// again after each pull, so a change takes effect from the next one.
    /// </summary>
    public TimeSpan ConfigurationInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Whether an active proxy's <c>StartAsync</c> waits for the first configuration; <see langword="false"/> by default.
    /// Unset, the start makes no call and returns once the loops run: the first <c>proxy config</c> is the configuration
    /// loop's first turn, the trapper answers values "failed" until that configuration is admitted, so an agent keeps
    /// them and sends them again, and the health check reports Degraded until then. Set, the start awaits the server's first answer: a configuration, which is admitted
    /// before the start returns, or a refusal (a proxy it doesn't know, which it answers by closing the connection), after
    /// which the start returns and the loop asks again with backoff. No answer at all is asked for again on the
    /// <see cref="ZabbixResilienceOptions.Config"/> pipeline, so the wait ends with the server's first answer, the host's
    /// <c>StartupTimeout</c>, or the cancellation of the start's token, and another failure fails the start. Set it in
    /// a batch job or a test that needs the configuration before it goes on, and leave it in a web application, whose
    /// endpoints shouldn't wait on the Zabbix server. A passive proxy reads no configuration at start, so it has no effect
    /// there. Read once, at start.
    /// </summary>
    public bool WaitForServerAtStart { get; set; }

    /// <summary>How often an active proxy sends history when there is no <c>more</c>; Zabbix's <c>DataSenderFrequency</c>.</summary>
    public TimeSpan DataInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>How many values one page carries at most; upstream's <c>ZBX_MAX_HRECORDS</c>.</summary>
    [Range(1, 100_000)]
    public int PageSize { get; set; } = 1000;

    /// <summary>
    /// How long history is kept when it cannot be sent; Zabbix's <c>ProxyOfflineBuffer</c> (1 to 720 hours, default 1). A
    /// stored value older than this is dropped (counted <c>expired</c>) instead of sent.
    /// </summary>
    public TimeSpan OfflineBuffer { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// How long a stopping proxy keeps trying to send what it holds: the loss window at shutdown for a memory store. With a
    /// durable or hybrid store the proxy stops at the first page the server doesn't take, since the store keeps the values.
    /// </summary>
    public TimeSpan DrainTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The store's item cap. Unset, it's <see cref="ZabbixStorePolicy{T}.DefaultMaxItems"/>, except for the history a hybrid
    /// store keeps, which has none: <see cref="OfflineBuffer"/> says how much that holds, as in Zabbix's proxy.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int? MaxItems { get; set; }

    /// <inheritdoc cref="ZabbixStorePolicy{T}.FullMode"/>
    public BoundedChannelFullMode FullMode { get; set; } = BoundedChannelFullMode.DropOldest;

    /// <summary>
    /// How many bytes of memory the values waiting in a store may take, estimated; Zabbix proxy's <c>ProxyMemoryBufferSize</c>,
    /// at least 128 KiB. Unset, a hybrid store takes 16 MiB (<see cref="ZabbixStorePolicy{T}.DefaultMemoryBufferSize"/>) and
    /// the in-memory store has no limit but <see cref="MaxItems"/>. A hybrid store moves its values to disk before it reaches
    /// it; the in-memory store then does what <see cref="FullMode"/> says. A durable store on its own doesn't read it.
    /// </summary>
    [Range(128 * 1024L, long.MaxValue)]
    public long? MemoryBufferSize { get; set; }

    /// <summary>
    /// How long a value may wait in a hybrid store's memory before the store moves what it holds to disk; Zabbix proxy's
    /// <c>ProxyMemoryBufferAge</c>, 10 minutes to 10 days, and at most <see cref="OfflineBuffer"/>. No limit when unset. No other store reads it.
    /// </summary>
    public TimeSpan? MemoryBufferAge { get; set; }

    /// <summary>
    /// The listener: the trapper agents and senders reach the proxy on, and for a passive proxy the server too. Its options are
    /// validated when the proxy opens it: an active proxy when <see cref="UseTrapper"/> is set, a passive proxy always.
    /// </summary>
#pragma warning disable SYSLIB1212 // no [ValidateObjectMembers]: ZabbixProxyOptionsValidator validates it, only when the proxy opens it
    public ZabbixListenerOptions Trapper { get; set; } = new();
#pragma warning restore SYSLIB1212

    /// <summary>
    /// Whether an active proxy opens its <see cref="Trapper"/>; <see langword="false"/> by default. A <c>Listen</c> verb on the
    /// proxy's builder sets it, and says where the trapper listens. Unset, the proxy pulls its configuration and uploads what
    /// its providers and stores hold, and takes nothing from agents or senders, as Zabbix's proxy with <c>StartTrappers=0</c>
    /// does; the trapper's options aren't validated then, so it needs no allowed peers. Set, the trapper opens at start and
    /// must name its allowed peers. A passive proxy is reached on its trapper, so it opens it whatever this says.
    /// </summary>
    public bool UseTrapper { get; set; }

    /// <summary>
    /// How an active proxy retries: its <see cref="ZabbixResilienceOptions.Config"/>, which asks again for a configuration it
    /// couldn't pull or that the server refused, from 2 to 60 seconds with jitter; and its
    /// <see cref="ZabbixResilienceOptions.Upload"/>, which sends a turn of <c>proxy data</c> that failed again, from 0.5 to 5
    /// seconds, with the same ids, so the server stores nothing twice. A passive proxy's server connects to it, so it reads
    /// none of them. It reloads while the proxy runs.
    /// </summary>
    [ValidateObjectMembers(typeof(ZabbixResilienceOptionsValidator))]
    public ZabbixResilienceOptions Resilience { get; set; } = new();

    /// <summary>A store other than the in-memory default; code only.</summary>
    internal ZabbixStoreFactory? Storage { get; set; }

    /// <summary>What <see cref="Storage"/> is; code only.</summary>
    internal ZabbixStoreKind StorageKind { get; set; }

    /// <summary>The data providers asked for a page before each upload, in the order they were added; code only.</summary>
    internal List<ZabbixProxyDataCallback> Providers { get; } = [];

    /// <summary>What runs a task the server hands back; code only. Without it, tasks are logged.</summary>
    internal ZabbixProxyTaskCallback? TaskHandler { get; set; }

    /// <summary>What may veto a configuration the server pushes to a passive proxy; code only. Without it, every one is taken.</summary>
    internal ZabbixPassiveProxyConfigurationCallback? ConfigurationHandler { get; set; }

    /// <summary>What answers <c>zabbix.stats</c> for the internal statistics on either proxy; code only. Without it, the reply's <c>data</c> is empty.</summary>
    internal ZabbixProxyStatisticsCallback? StatisticsHandler { get; set; }

    /// <summary>What answers <c>zabbix.stats</c> for the queue on either proxy; code only. Without it, the reply's <c>data</c> is empty.</summary>
    internal ZabbixProxyQueueCallback? QueueHandler { get; set; }

    /// <summary>DNS for the names in items' allowed hosts; code only (tests).</summary>
    internal ZabbixPeerResolverCallback? Resolve { get; set; }

    /// <summary>Why a passive proxy without <see cref="Server"/> is refused, as the validator and the host say it.</summary>
    internal const string PassiveServerRequired = "Server is required for a passive proxy: set it to the addresses, CIDR blocks or DNS names its Zabbix server connects from (AllowServer), as Zabbix's Server= line for a passive proxy. Only they may push the configuration and pull data and tasks.";

    /// <summary>Why a passive proxy without <see cref="Version"/> is refused, as the validator and the host say it.</summary>
    internal const string PassiveVersionRequired = "Version is required for a passive proxy: set it to the server's version (major.minor[.patch]). The server never tells a passive proxy its own, and one of another major.minor is never configured.";

    /// <summary>The version, parsed; valid once the options are validated.</summary>
    internal ZabbixComponentVersion ProtocolVersion => Version is null ? ZabbixProxyProtocol.Default
        : ZabbixComponentVersion.TryParse(Version, System.Globalization.CultureInfo.InvariantCulture, out ZabbixComponentVersion version) ? version : throw new InvalidOperationException($"The version '{Version}' is not major.minor[.patch].");

    /// <summary>
    /// The store's policy: the cap, the overflow, the offline buffer's age and what it admits, a value for an enabled item of
    /// a monitored host (<see cref="ZabbixProxyAdmission.Knows"/>); the item's type and peer are the intake's to check.
    /// </summary>
    internal ZabbixStorePolicy<ZabbixValue> StoragePolicy(Func<ZabbixValue, bool> admit) => new()
    {
        // A hybrid store's disk is bounded by the offline buffer's age, as Zabbix's proxy bounds its database.
        MaxItems = MaxItems ?? (StorageKind == ZabbixStoreKind.Hybrid ? null : ZabbixStorePolicy<ZabbixValue>.DefaultMaxItems),
        FullMode = FullMode,
        MaxAge = OfflineBuffer,
        MemoryBufferSize = MemoryBufferSize,
        MemoryBufferAge = MemoryBufferAge,
        Admit = admit,
    };

    /// <summary>
    /// The store's policy for a kind that has no admission rule of its own (discovery, auto-registration, interface
    /// availability, task results): the same cap, overflow and offline-buffer age as <see cref="StoragePolicy"/>, with
    /// every record admitted.
    /// </summary>
    internal ZabbixStorePolicy<T> SimpleStoragePolicy<T>() => new()
    {
        MaxItems = MaxItems ?? ZabbixStorePolicy<T>.DefaultMaxItems,
        FullMode = FullMode,
        MaxAge = OfflineBuffer,
    };

    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext)
        => Hosting.ZabbixOptionsRanges.Failures(
            Hosting.ZabbixOptionsRanges.Duration(ConfigurationInterval, nameof(ConfigurationInterval)),
            Hosting.ZabbixOptionsRanges.Duration(DataInterval, nameof(DataInterval)),
            Hosting.ZabbixOptionsRanges.Duration(OfflineBuffer, nameof(OfflineBuffer), longest: TimeSpan.FromHours(720), shortest: TimeSpan.FromHours(1)),   // ProxyOfflineBuffer's 1 to 720 hours
            Hosting.ZabbixOptionsRanges.Duration(DrainTimeout, nameof(DrainTimeout), zeroAllowed: true),
            HostName is not null && string.IsNullOrWhiteSpace(HostName) ? new ValidationResult("HostName is the proxy's name as the server knows it; leave it out to use the proxy's own name.", [nameof(HostName)]) : null,
            // The history store refuses it at its construction, at start: the proxy's build says so first.
            ZabbixStoreBuilderExtensions.GetModeRefusal(StorageKind, FullMode, MemoryBufferSize) is { } refusal ? new ValidationResult(refusal, [nameof(FullMode)]) : null,
            MemoryBufferAge is { } age ? Hosting.ZabbixOptionsRanges.MemoryBufferAge(age, nameof(MemoryBufferAge), kept: OfflineBuffer) : null);
}

/// <summary>
/// The validator for <see cref="ZabbixProxyOptions"/>: its members' rules, and its <see cref="ZabbixProxyOptions.Trapper"/>'s
/// when the proxy opens one: an active proxy with <see cref="ZabbixProxyOptions.UseTrapper"/> set, and a passive proxy
/// always. A trapper that never binds admits no one, so a proxy without one needs no address, port or allowed peers.
/// </summary>
internal sealed class ZabbixProxyOptionsValidator : IValidateOptions<ZabbixProxyOptions>
{
    private static readonly ZabbixProxyOptionsMembersValidator s_members = new();
    private static readonly ZabbixListenerOptionsValidator s_trapper = new();
    private readonly bool _passive;

    /// <summary>Validates options as an active proxy reads them, or as a passive proxy's registration has set them.</summary>
    public ZabbixProxyOptionsValidator()
    {
    }

    /// <summary>Validates options as a proxy reads them.</summary>
    /// <param name="passive">Whether the proxy is passive, which opens its trapper whatever <see cref="ZabbixProxyOptions.UseTrapper"/> says.</param>
    public ZabbixProxyOptionsValidator(bool passive) => _passive = passive;

    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, ZabbixProxyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Trapper.TakesConfiguredPsks = true;                                    // the keys the server's configuration gives the proxy's hosts
        if (_passive) options.Trapper.Servers = options.Server;                        // the listener admits the server beside its allowed peers
        ValidateOptionsResult members = s_members.Validate(name, options);
        if (!options.UseTrapper && !_passive) return members;
        var results = new ValidateOptionsResultBuilder();
        results.AddResult(members);
        if (_passive)
        {
            string server = string.IsNullOrEmpty(name) ? $"{nameof(ZabbixProxyOptions)}.{nameof(ZabbixProxyOptions.Server)}" : $"{name}.{nameof(ZabbixProxyOptions.Server)}";
            if (string.IsNullOrWhiteSpace(options.Server)) results.AddError(ZabbixProxyOptions.PassiveServerRequired, server);
            else if (!ZabbixAllowedPeers.TryParse(options.Server, out _, out string? error)) results.AddError($"Server: {error}", server);
        }
        // Named as the options generator names a nested member's failures.
        string trapper = string.IsNullOrEmpty(name) ? $"{nameof(ZabbixProxyOptions)}.{nameof(ZabbixProxyOptions.Trapper)}" : $"{name}.{nameof(ZabbixProxyOptions.Trapper)}";
        ValidateOptionsResult listener = s_trapper.Validate(trapper, options.Trapper);
        results.AddResult(listener);
        // An active proxy's trapper is one it was asked for: say what asked, and how to do without it.
        if (listener.Failed && !_passive && options.Trapper.AllowedPeers.Count == 0)
            results.AddError($"Proxy '{name ?? options.Name}' opens a trapper (UseTrapper, which a Listen verb sets) and names no allowed peer: call AllowPeer, or leave UseTrapper false for a proxy that takes nothing from agents or senders.", trapper);
        return results.Build();
    }
}

/// <summary>The generated validator for <see cref="ZabbixProxyOptions"/>'s members, its trapper aside.</summary>
[OptionsValidator]
internal sealed partial class ZabbixProxyOptionsMembersValidator : IValidateOptions<ZabbixProxyOptions>
{
}
