// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// Represents the settings of a push agent. A builder's verbs write them as named options, and a file's
/// <c>PushAgents:{name}</c> section binds them. The public members are the keys; the sources and a chosen store are what
/// only code can give, through the builder's verbs.
/// </summary>
public sealed class ZabbixPushAgentOptions
{
    /// <summary>
    /// What this agent is called in its logs, metrics and status when it is constructed directly: the machine's name when unset. A
    /// registration's name takes its place.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Where the agent sends, in Zabbix's <c>ServerActive</c> grammar: <c>zbx1;zbx2</c> is
    /// one HA destination tried in order, <c>zbx1,proxy-b</c> two independent destinations that each get every value, over
    /// their own store and connection. Each element is <c>host</c>, <c>host:port</c> or <c>[ipv6]:port</c>. A builder's
    /// <c>AddServerActive</c> adds one destination to it.
    /// </summary>
    public string? ServerActive { get; set; }

    /// <summary>
    /// The host, as Zabbix knows it, that typed polls and meters report for: the agent's name, in a builder, unless set. A
    /// <see cref="ZabbixValue"/> names its own host.
    /// </summary>
    public string? HostName { get; set; }

    /// <inheritdoc cref="ZabbixConnectionOptions"/>
    [ValidateObjectMembers(typeof(Protocol.ZabbixConnectionOptionsValidator))]
    public ZabbixConnectionOptions Connection { get; set; } = new();

    /// <summary>The store's item cap; <see cref="ZabbixStorePolicy{T}.DefaultMaxItems"/> when unset.</summary>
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
    /// <c>ProxyMemoryBufferAge</c>, 10 minutes to 10 days. No limit when unset. No other store reads it.
    /// </summary>
    public TimeSpan? MemoryBufferAge { get; set; }

    /// <inheritdoc cref="ZabbixSendOptions"/>
    [ValidateObjectMembers]
    public ZabbixSendOptions Send { get; set; } = new();

    /// <summary>
    /// How the agent retries: its <see cref="ZabbixResilienceOptions.Upload"/>, which offers each destination's batch until
    /// the server takes it, from 0.5 to 5 seconds with exponential backoff and jitter. A push agent uses no other role. It
    /// reloads while the agent runs.
    /// </summary>
    [ValidateObjectMembers(typeof(ZabbixResilienceOptionsValidator))]
    public ZabbixResilienceOptions Resilience { get; set; } = new();

    /// <summary>
    /// Gets or sets how the agent sends the instruments its metrics rules enable: every 30 seconds by default, each instrument's
    /// name the item key and its tags the key's parameters, for <see cref="HostName"/>.
    /// </summary>
    [ValidateObjectMembers(typeof(ZabbixMeterOptionsValidator))]
    public ZabbixMeterOptions Meters { get; set; } = new();

    /// <summary>What produces records; code only.</summary>
    internal List<Func<IServiceProvider, IAsyncEnumerable<ZabbixValue>>> Sources { get; } = [];

    /// <summary>A store other than the in-memory default, built per destination from the agent's policy and services; code only.</summary>
    internal ZabbixStoreFactory? Storage { get; set; }

    /// <summary>What <see cref="Storage"/> is; code only.</summary>
    internal ZabbixStoreKind StorageKind { get; set; }

    /// <summary>Whether a source reports for <see cref="HostName"/> (a typed poll, a meter), which the validator then requires.</summary>
    internal bool ReportsForHost { get; set; }

    /// <summary>The services the polls read, by the item that reads each: the agent's container must have them when it's built.</summary>
    internal List<(Type Service, string KeyName)> Requires { get; } = [];
}

/// <summary>The generated validator for <see cref="ZabbixPushAgentOptions"/>.</summary>
[OptionsValidator]
internal sealed partial class ZabbixPushAgentOptionsValidator : IValidateOptions<ZabbixPushAgentOptions>
{
}
