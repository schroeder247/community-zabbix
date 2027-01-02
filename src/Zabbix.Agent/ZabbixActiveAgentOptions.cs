// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Threading.Channels;
using Community.Zabbix.Hosting;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>Represents the settings of one active agent. A builder's verbs write them as named options, and
/// <see cref="ZabbixAgentsServiceCollectionExtensions.AddZabbixAgents"/> binds them from the document's <c>ActiveAgents:{name}</c>
/// row; <c>AddZabbixActiveAgent</c> alone binds nothing (call <c>Bind(section)</c> or <c>Configure</c> on its builder).</summary>
public sealed class ZabbixActiveAgentOptions : IValidatableObject
{
    /// <summary>
    /// What this agent is called in its logs, metrics and status when it is constructed directly: <see cref="HostName"/> when unset. A
    /// registration's name takes its place.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// The host name as the server knows it: the agent's name in a builder, unless set, and the machine's host name for an
    /// agent constructed directly, as Zabbix's agent registers by it (<c>system.hostname</c>: the whole name on Linux and
    /// macOS, the NetBIOS name on Windows). Letters, digits, spaces, '.', '_' and '-', at most 128 characters, as Zabbix's
    /// <c>Hostname</c> takes it: the server refuses any other name.
    /// </summary>
    public string HostName { get; set; } = ZabbixLocalHost.Name;

    /// <summary>What the server auto-registers the host by, when it does.</summary>
    public string? HostMetadata { get; set; }

    /// <summary>
    /// The key of one of the agent's own items whose value is its host metadata when <see cref="HostMetadata"/> is unset,
    /// Zabbix's <c>HostMetadataItem</c>: <c>system.uname</c>, or a key the application answers. The agent asks it before each
    /// <c>active checks</c> request, as Zabbix's agent does, and <c>agent.hostmetadata</c> answers it; the key rules don't
    /// screen it, since the agent asks it of itself. A value longer than 65,535 characters is cut there. While the item gives
    /// no value the agent doesn't ask for its checks, as Zabbix's agent 2 doesn't, rather than register the host by other
    /// metadata: its refresh loop faults, naming the item, and asks again at the next refresh; a start that waits for the
    /// server (<see cref="WaitForServerAtStart"/>) fails instead.
    /// </summary>
    public string? HostMetadataItem { get; set; }

    /// <summary>
    /// The IP address the host's passive agent listens on, Zabbix's first <c>ListenIP</c>, which the agent sends with
    /// <c>active checks</c>: autoregistration gives the host's agent interface that address. None by default: the server
    /// takes the address the request comes from.
    /// </summary>
    public string? ListenAddress { get; set; }

    /// <summary>
    /// The port the host's passive agent listens on, Zabbix's <c>ListenPort</c>, which the agent sends with
    /// <c>active checks</c> when it isn't 10050, as Zabbix's agent does: autoregistration gives the host's agent interface
    /// that port. None by default: 10050.
    /// </summary>
    [Range(1, 65_535)]
    public int? ListenPort { get; set; }

    /// <summary>
    /// Where the agent talks to, in Zabbix's <c>ServerActive</c> grammar: <c>zbx1;zbx2</c>
    /// is one HA destination, <c>zbx1,proxy-b</c> two independent destinations, each with its own item list, session,
    /// buffer and heartbeat — upstream starts one active-checks thread per destination. A builder's <c>AddServerActive</c> adds one
    /// destination to it.
    /// </summary>
    public string? ServerActive { get; set; }

    /// <inheritdoc cref="ZabbixConnectionOptions"/>
    [Microsoft.Extensions.Options.ValidateObjectMembers(typeof(ZabbixConnectionOptionsValidator))]
    public ZabbixConnectionOptions Connection { get; set; } = new();

    /// <summary>How often the item list is refreshed; Zabbix's <c>RefreshActiveChecks</c>: whole seconds, 1 to 86400.</summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Whether <c>StartAsync</c> waits for the server's first answer from each destination; <see langword="false"/> by default.
    /// Unset, the start makes no call and returns once the loops run: the first <c>active checks</c> is the refresh loop's
    /// first turn, and the health check reports Degraded until an item list arrives. Set, the start awaits the server's first
    /// answer on the <see cref="ZabbixResilienceOptions.Config"/> pipeline: an item list, or a refusal, since a server that
    /// doesn't know the host yet has answered (the agent then keeps asking on its backoff, and
    /// <see cref="ZabbixComponentStatus.LastRefusal"/> says what the server said). That pipeline retries until the server
    /// answers, so the wait ends with the server's first answer, the host's <c>StartupTimeout</c>, or the cancellation of the
    /// start's token, and a pipeline that gives up first fails the start. Set it in a batch job or a test that needs the
    /// server's answer before it goes on, and leave it in a web application, whose endpoints shouldn't wait on the Zabbix
    /// server. Read once, at start.
    /// </summary>
    public bool WaitForServerAtStart { get; set; }

    /// <summary>How often a heartbeat goes; Zabbix's <c>HeartbeatFrequency</c>: whole seconds, 1 to 3600. Zero turns it off.</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long one check may take when the server does not say.</summary>
    public TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Which keys the agent answers, as lines of Zabbix's agent configuration: <c>AllowKey=&lt;pattern&gt;</c> and
    /// <c>DenyKey=&lt;pattern&gt;</c>, tried in order, the first that matches deciding (<see cref="ZabbixKeyRules"/>).
    /// None by default: every key but <c>system.run</c>, as in Zabbix's agents.
    /// </summary>
    public IList<string> KeyRules { get; } = [];

    /// <summary>
    /// Whether the agent answers the bundled items, Zabbix's own system, process, file, network and web keys, beside the
    /// four every agent answers (docs/reference/bundled-items.md); on by default. A handler or a provider of the same name
    /// is answered instead.
    /// </summary>
    public bool IncludeBundledItems { get; set; } = true;

    /// <summary>
    /// How many checks run at once; four per processor by default. Each check runs on its own and its item is scheduled again
    /// when it ends, so a slow check delays only its own item, and a due check waits only for a free slot. Upstream's agent 2
    /// runs a bounded pool of plugin workers too: ten thousand items falling due together must not start ten thousand handlers.
    /// </summary>
    [Range(1, 65_536)]
    public int MaxConcurrentChecks { get; set; } = Math.Max(4, 4 * Environment.ProcessorCount);

    /// <summary>The store's item cap; <see cref="ZabbixStorePolicy{T}.DefaultMaxItems"/> when unset.</summary>
    [Range(1, int.MaxValue)]
    public int? MaxItems { get; set; }

    /// <summary>
    /// What a full store sheds (<see cref="BoundedChannelFullMode.DropOldest"/> by default). <see cref="BoundedChannelFullMode.Wait"/>
    /// is refused: checks run on their schedule, and a slow server must cost counted drops, never a late check.
    /// </summary>
    public BoundedChannelFullMode FullMode { get; set; } = BoundedChannelFullMode.DropOldest;

    /// <summary>
    /// How many bytes of memory the values waiting in a destination's store may take, estimated, as a push agent's
    /// <see cref="ZabbixPushAgentOptions.MemoryBufferSize"/>: at least 128 KiB. Unset, it is 16 MiB
    /// (<see cref="ZabbixStorePolicy{T}.DefaultMemoryBufferSize"/>), because the server decides what an active agent collects
    /// and can pause its uploads; set it higher to hold more through an outage. An in-memory store whose <see cref="FullMode"/>
    /// is <see cref="BoundedChannelFullMode.DropNewest"/>, which takes no byte limit, has only <see cref="MaxItems"/> while this
    /// is unset. A file store on its own doesn't read it.
    /// </summary>
    [Range(128 * 1024L, long.MaxValue)]
    public long? MemoryBufferSize { get; set; }

    /// <summary>The byte limit the store gets: <see cref="MemoryBufferSize"/>, or the default, except under <c>DropNewest</c>, which sheds by count alone.</summary>
    internal long? StoreMemoryBufferSize
        => MemoryBufferSize ?? (FullMode == BoundedChannelFullMode.DropNewest ? null : ZabbixStorePolicy<ZabbixAgentDataItem>.DefaultMemoryBufferSize);

    /// <summary>
    /// How long a value may wait in a hybrid store's memory before the store moves what it holds to disk: 10 minutes to 10
    /// days. No limit when unset. No other store reads it.
    /// </summary>
    public TimeSpan? MemoryBufferAge { get; set; }

    /// <summary>The directory of a file or a hybrid store, which the store verbs give; the store is in memory without one. Code only.</summary>
    internal string? StoreDirectory { get; set; }

    /// <summary>What the store is; code only.</summary>
    internal ZabbixStoreKind StorageKind { get; set; }

    /// <summary>How values are batched and sent; <c>FlushInterval</c> is Zabbix's <c>BufferSend</c>.</summary>
    [ValidateObjectMembers]
    public ZabbixSendOptions Send { get; set; } = new();

    /// <summary>
    /// How the agent retries, for each destination: its <see cref="ZabbixResilienceOptions.Config"/>, which asks again for a
    /// list it couldn't refresh or that the server refused, from 2 to 60 seconds, as Zabbix's agent backs off; and its
    /// <see cref="ZabbixResilienceOptions.Upload"/>, which offers a batch of <c>agent data</c> until the server takes it. The
    /// heartbeat isn't retried. It reloads while the agent runs.
    /// </summary>
    [ValidateObjectMembers(typeof(ZabbixResilienceOptionsValidator))]
    public ZabbixResilienceOptions Resilience { get; set; } = new();

    /// <summary>
    /// Gets or sets how the agent answers the instruments its metrics rules enable: from intervals of 30 seconds by default, each
    /// instrument's name the item key and its tags the key's parameters.
    /// </summary>
    [ValidateObjectMembers(typeof(ZabbixMeterOptionsValidator))]
    public ZabbixMeterOptions Meters { get; set; } = new();

    /// <summary>The key <see cref="HostMetadataItem"/> names, when it names one; the options' validation refuses text that isn't a key.</summary>
    // A method, not a property: the configuration binder's generator takes an internal property for one to bind, and a
    // compilation that sees ZabbixItemKey's source (docfx's) then writes code that reaches its private members.
    internal ZabbixItemKey? GetHostMetadataItemKey()
        => !string.IsNullOrEmpty(HostMetadataItem) && ZabbixItemKey.TryParse(HostMetadataItem, out ZabbixItemKey key) ? key : null;

    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext)
        => ZabbixOptionsRanges.Failures(
            ZabbixOptionsRanges.HostName(HostName, nameof(HostName)),
            ZabbixOptionsRanges.Seconds(RefreshInterval, nameof(RefreshInterval), 1, 86_400, "RefreshActiveChecks"),
            ZabbixOptionsRanges.Duration(HeartbeatInterval, nameof(HeartbeatInterval), zeroAllowed: true, longest: TimeSpan.FromHours(1)),
            ZabbixOptionsRanges.Duration(CheckTimeout, nameof(CheckTimeout)),
            ZabbixOptionsRanges.KeyRules(KeyRules, nameof(KeyRules)),
            HostMetadataItemFailure(),
            ZabbixStoreBuilderExtensions.GetModeRefusal(StorageKind, FullMode, MemoryBufferSize) is { } refusal ? new ValidationResult(refusal, [nameof(FullMode)]) : null,
            MemoryBufferAge is { } age ? ZabbixOptionsRanges.MemoryBufferAge(age, nameof(MemoryBufferAge)) : null,
            ListenAddress is { } address && !IPAddress.TryParse(address, out _)
                ? new ValidationResult($"{nameof(ListenAddress)} \"{address}\" is not an IP address: it is the first address of Zabbix's ListenIP, which active checks sends.", [nameof(ListenAddress)])
                : null);

    // An item key, and not agent.hostmetadata, which answers HostMetadataItem itself and so would ask itself without end.
    private ValidationResult? HostMetadataItemFailure()
    {
        if (string.IsNullOrEmpty(HostMetadataItem)) return null;
        if (GetHostMetadataItemKey() is not { } key)
            return new ValidationResult("HostMetadataItem is not an item key.", [nameof(HostMetadataItem)]);
        return key.Name == "agent.hostmetadata"
            ? new ValidationResult("HostMetadataItem can't be agent.hostmetadata, which answers with the HostMetadataItem's value.", [nameof(HostMetadataItem)])
            : null;
    }
}

/// <summary>The generated validator for <see cref="ZabbixActiveAgentOptions"/>.</summary>
[OptionsValidator]
internal sealed partial class ZabbixActiveAgentOptionsValidator : IValidateOptions<ZabbixActiveAgentOptions>
{
}
