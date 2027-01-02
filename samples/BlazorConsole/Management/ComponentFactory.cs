// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;
using Community.Zabbix;

namespace BlazorConsole.Management;

/// <summary>
/// Builds an agent or a proxy from its settings, with the SDK's builders. Building checks the
/// settings and starts nothing.
/// </summary>
public sealed class ComponentFactory(IConfiguration configuration, ILoggerFactory loggers)
{
    /// <summary>
    /// How long a proxy that stops may take to send what it holds. Values the server hasn't taken
    /// by then are lost.
    /// </summary>
    public static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Builds an agent or a proxy.</summary>
    /// <param name="settings">Its settings.</param>
    /// <param name="activity">Where its values and its log go, for the page.</param>
    /// <returns>The agent or proxy, not started.</returns>
    public ZabbixComponent Build(ComponentSettings settings, ComponentActivity activity)
    {
        var logging = new ActivityLoggerFactory(loggers, activity);
        // A key is a secret: it comes from the environment or a vault, and the page neither shows
        // nor saves it.
        byte[]? psk = configuration.GetSection("Psk")[settings.Name] is { Length: > 0 } key
            ? Convert.FromHexString(key)
            : null;
        return settings.Kind switch
        {
            ComponentKind.ActiveAgent => ActiveAgent(settings, activity, logging, psk),
            ComponentKind.PassiveAgent => PassiveAgent(settings, activity, logging, psk),
            ComponentKind.PushAgent => PushAgent(settings, activity, logging, psk),
            ComponentKind.ActiveProxy => ActiveProxy(settings, activity, logging, psk),
            ComponentKind.PassiveProxy => PassiveProxy(settings, activity, logging, psk),
            _ => throw new ArgumentException(
                $"{settings.Kind} is no kind of agent or proxy.",
                nameof(settings)),
        };
    }

    private static ZabbixActiveAgent ActiveAgent(
        ComponentSettings settings,
        ComponentActivity activity,
        ILoggerFactory logging,
        byte[]? psk)
    {
        ZabbixActiveAgentBuilder builder = ZabbixActiveAgent.CreateBuilder(settings.Name)
            .AddAppItems()
            .Configure(options => options.IncludeBundledItems = settings.AnswersZabbixKeys)
            .UseLogging(logging);
        foreach (string server in settings.Servers)
            builder.AddServerActive(server);
        foreach (string key in settings.DeniedKeys)
            builder.DenyKey(key);
        if (psk is not null)
            builder.WithPsk(psk);
        ZabbixActiveAgent agent = builder.Build();
        Note(agent.Items, settings.Name, activity);
        return agent;
    }

    private static ZabbixPassiveAgent PassiveAgent(
        ComponentSettings settings,
        ComponentActivity activity,
        ILoggerFactory logging,
        byte[]? psk)
    {
        ZabbixPassiveAgentBuilder builder = ZabbixPassiveAgent.CreateBuilder(settings.Name)
            .AddAppItems()
            .ListenAnyIP(settings.Port)
            .Configure(options => options.IncludeBundledItems = settings.AnswersZabbixKeys)
            .UseLogging(logging);
        AllowPeers(builder, settings);
        foreach (string key in settings.DeniedKeys)
            builder.DenyKey(key);
        if (psk is not null)
            builder.WithPsk(psk);
        ZabbixPassiveAgent agent = builder.Build();
        Note(agent.Items, settings.Name, activity);
        return agent;
    }

    private static ZabbixPushAgent PushAgent(
        ComponentSettings settings,
        ComponentActivity activity,
        ILoggerFactory logging,
        byte[]? psk)
    {
        ZabbixPushAgentBuilder builder = ZabbixPushAgent.CreateBuilder(settings.Name)
            .AddPoll(AppItems.Memory, TimeSpan.FromSeconds(settings.IntervalSeconds), () =>
            {
                long bytes = AppItems.ReadMemory();
                activity.Add(new ActivityValue(
                    DateTimeOffset.UtcNow,
                    settings.Name,
                    $"{AppItems.Memory}",
                    bytes.ToString(CultureInfo.InvariantCulture),
                    IsSupported: true));
                return bytes;
            })
            .UseLogging(logging);
        foreach (string server in settings.Servers)
            builder.AddServerActive(server);
        if (psk is not null)
            builder.WithPsk(psk);
        return builder.Build();
    }

    private static ZabbixActiveProxy ActiveProxy(
        ComponentSettings settings,
        ComponentActivity activity,
        ILoggerFactory logging,
        byte[]? psk)
    {
        ZabbixActiveProxyBuilder builder = ZabbixActiveProxy.CreateBuilder(settings.Name)
            .ListenAnyIP(settings.Port)
            .Configure(options => Keep(options, settings))
            .UseStore(context => new ZabbixMemoryStore<ZabbixValue>(
                Noting(context.Policy, activity),
                context.LoggerFactory,
                context.TimeProvider,
                context.MeterFactory))
            .UseLogging(logging);
        foreach (string node in settings.Servers)
            builder.WithServer(node);
        AllowPeers(builder, settings);
        if (psk is not null)
            builder.WithPsk(psk);
        return builder.Build();
    }

    private static ZabbixPassiveProxy PassiveProxy(
        ComponentSettings settings,
        ComponentActivity activity,
        ILoggerFactory logging,
        byte[]? psk)
    {
        ZabbixPassiveProxyBuilder builder = ZabbixPassiveProxy.CreateBuilder(settings.Name)
            .WithVersion(settings.ServerVersion)
            .ListenAnyIP(settings.Port)
            .Configure(options => Keep(options, settings))
            .UseStore(context => new ZabbixMemoryStore<ZabbixValue>(
                Noting(context.Policy, activity),
                context.LoggerFactory,
                context.TimeProvider,
                context.MeterFactory))
            .UseLogging(logging);
        foreach (string server in settings.Servers)
        {
            if (IPNetwork.TryParse(server, out IPNetwork network))
                builder.AllowServer(network);
            else if (IPAddress.TryParse(server, out IPAddress? address))
                builder.AllowServer(address);
            else
                builder.AllowServer(server);
        }

        AllowPeers(builder, settings);
        if (psk is not null)
            builder.WithPsk(psk);
        return builder.Build();
    }

    // An agent's table of keys is live: each answer is replaced by one that also notes what was
    // answered.
    private static void Note(ZabbixItemDictionary items, string host, ComponentActivity activity)
    {
        foreach (string name in items.Keys.ToArray())
        {
            var answer = items[name];
            items[name] = async (key, cancellationToken) =>
            {
                ZabbixAgentAnswer given = await answer(key, cancellationToken);
                activity.Add(new ActivityValue(
                    DateTimeOffset.UtcNow,
                    host,
                    $"{key}",
                    given.Value ?? given.Error ?? "",
                    given.IsSupported));
                return given;
            };
        }
    }

    private static void Keep(ZabbixProxyOptions options, ComponentSettings settings)
    {
        options.OfflineBuffer = TimeSpan.FromHours(settings.OfflineHours);
        options.DrainTimeout = DrainTimeout;
    }

    // The proxy's own rule for what it takes in, with a note of each value that passes the rule.
    private static ZabbixStorePolicy<ZabbixValue> Noting(
        ZabbixStorePolicy<ZabbixValue> policy,
        ComponentActivity activity)
        => policy with
        {
            Admit = value =>
            {
                if (policy.Admit?.Invoke(value) == false)
                    return false;
                activity.Add(new ActivityValue(
                    value.Clock,
                    value.HostName,
                    $"{value.Key}",
                    value.Value,
                    value.IsSupported));
                return true;
            },
        };

    private static void AllowPeers<TBuilder>(TBuilder builder, ComponentSettings settings)
        where TBuilder : IZabbixPeersBuilder
    {
        foreach (string peer in settings.AllowedPeers)
        {
            if (IPNetwork.TryParse(peer, out IPNetwork network))
                builder.AllowPeer(network);
            else if (IPAddress.TryParse(peer, out IPAddress? address))
                builder.AllowPeer(address);
            else
                builder.AllowPeer(peer); // a DNS name, or what the SDK says is none
        }
    }
}
