// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;

namespace Community.Zabbix.Items;

/// <summary>
/// The bundled items (docs/adr/0009-bundled-items.md): every family provider and the two agent keys beside the four
/// every agent answers, added to an agent's table as defaults, so a handler or a provider of the same name replaces them.
/// </summary>
internal static class ZabbixBundledItems
{
    /// <summary>The family providers, sampling through the agent's collector and on its clock.</summary>
    public static IReadOnlyList<ZabbixItemProvider> Providers(ZabbixItemCollector collector) =>
    [
#pragma warning disable CA2000 // these own nothing: the collector they share is its owner's to dispose of
        new ZabbixSystemItems(collector),
        new ZabbixProcessItems(collector),
        new ZabbixFileSystemItems(collector),
#pragma warning restore CA2000
        new ZabbixFileItems(collector.Time),
        new ZabbixNetworkItems(collector.Files, collector.Time),
        new ZabbixWebItems(collector.Time),
    ];

    /// <summary>Adds the bundled keys under every name <paramref name="handlers"/> leaves free.</summary>
    /// <param name="handlers">The table.</param>
    /// <param name="hostMetadata">What <c>agent.hostmetadata</c> answers: the active agent's <c>HostMetadata</c>, empty when none.</param>
    /// <param name="hostMetadataItem">The active agent's <c>HostMetadataItem</c>, whose value <c>agent.hostmetadata</c> answers when <paramref name="hostMetadata"/> is unset.</param>
    /// <param name="collector">The agent's collector.</param>
    public static void AddTo(ZabbixItemDictionary handlers, string? hostMetadata, ZabbixItemKey? hostMetadataItem, ZabbixItemCollector collector)
    {
        handlers.TryAddPlain("agent.variant", () => ZabbixWire.AgentVariant.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (hostMetadata is null && hostMetadataItem is { } metadataItem)
            handlers.TryAdd("agent.hostmetadata", (key, cancellationToken) => HostMetadataAsync(handlers, key, metadataItem, cancellationToken));
        else
            handlers.TryAddPlain("agent.hostmetadata", () => hostMetadata ?? string.Empty);
        foreach (ZabbixItemProvider provider in Providers(collector))
        {
            foreach (ZabbixItemDefinition item in provider.Items) handlers.TryAdd(item.KeyName, provider.GetValueAsync);
        }
    }

    // agent.hostmetadata over a HostMetadataItem, as upstream's agent_hostmetadata answers it (src/libs/zbxsysinfo/agent/agent.c):
    // the item's value, asked of the agent's own items as a check it makes of itself, or not supported when the item gives
    // none. The check's own deadline bounds the item's.
    private static async ValueTask<ZabbixAgentAnswer> HostMetadataAsync(ZabbixItemDictionary handlers, ZabbixItemKey key, ZabbixItemKey item, CancellationToken cancellationToken)
    {
        ZabbixAgentAnswer answer = await handlers.AnswerOwnAsync(item, Timeout.InfiniteTimeSpan, handlers.Time, logger: null, cancellationToken).ConfigureAwait(false);
        return answer is { IsSupported: true, Value: { } value }
            ? ZabbixAgentAnswer.Supported(key, value)
            : ZabbixAgentAnswer.NotSupported(key, $"Cannot get host metadata using item \"{item.Name}\": {answer.Error ?? "it gave no value."}");
    }
}
