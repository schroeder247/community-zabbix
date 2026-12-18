// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Community.Zabbix.Generator;

/// <summary>
/// Generates the API from its description. Every enum, record, parameter set and request in <c>zabbix-api.json</c>
/// (extracted from the Zabbix source by <c>tools/ZabbixApiExtract</c>) is emitted as a type; every API object as a client
/// with the methods it has; the clients as the properties of <c>ZabbixApi</c>; the methods' capabilities as
/// <c>ZabbixApiMethods</c>. Nothing about an entity is written twice, and nothing is reflected over at run time.
/// What the emitter cannot type is a diagnostic at the description's line, never a silent <c>JsonElement</c>.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ZabbixApiGenerator : IIncrementalGenerator
{
    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // A generator's output is invisible to the other generators, so the records go to one assembly
        // (ZabbixEmit=Models) and the clients that System.Text.Json's context must serialize them for go to another
        // (ZabbixEmit=Clients), and the id types to the assembly every protocol shares (ZabbixEmit=Ids); the context itself is written before CoreCompile by the build step in Zabbix.Sdk.csproj,
        // from this same emitter.
        // The members the last release shipped (PublicAPI.Shipped.txt, which the public-API analyzers read already): a member
        // renamed since keeps its shipped name as an [Obsolete] forwarder (ZabbixApiEmitter.EmitRenamedForwarder).
        IncrementalValueProvider<EquatableArray<string>> shipped = context.AdditionalTextsProvider
            .Where(static text => Path.GetFileName(text.Path) == "PublicAPI.Shipped.txt")
            .Select(static (text, cancellationToken) => text.GetText(cancellationToken)?.ToString() ?? string.Empty)
            .Collect()
            .Select(static (texts, _) => ShippedMembers(texts));
        IncrementalValuesProvider<GeneratorOutput> output = DescriptionPipeline.Select(context, static name => name == "zabbix-api.json")
            .Select(static (selected, cancellationToken) => DescriptionPipeline.Parse(selected.Text, selected.Part is "Clients" or "Ids" ? selected.Part : "Models", cancellationToken))
            .WithTrackingName(DescriptionPipeline.ParseStep)
            .Combine(shipped)
            .Select(static (pair, cancellationToken) => DescriptionPipeline.Emit(
                pair.Left,
                (api, part, token) => new ZabbixApiEmitter(api, pair.Right).Emit(part switch { "Clients" => ZabbixApiPart.Clients, "Ids" => ZabbixApiPart.Ids, _ => ZabbixApiPart.Models }, token),
                cancellationToken))
            .WithTrackingName(DescriptionPipeline.EmitStep);

        context.RegisterSourceOutput(output, DescriptionPipeline.Produce);
    }

    /// <summary>The members a <c>PublicAPI.Shipped.txt</c> declares with a getter, as <c>ZabbixHost.Name</c>.</summary>
    /// <param name="texts">The baselines' text.</param>
    internal static EquatableArray<string> ShippedMembers(ImmutableArray<string> texts)
    {
        const string Prefix = "Community.Zabbix.";
        const string Requests = ZabbixNames.RequestsNamespace + ".";
        var members = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string text in texts)
        {
            foreach (string line in text.Split('\n'))
            {
                int getter = line.IndexOf(".get -> ", StringComparison.Ordinal);
                // a request's line names its namespace too (Community.Zabbix.Requests.), and the emitter keys a member by type name alone
                int start = line.StartsWith(Requests, StringComparison.Ordinal) ? Requests.Length : Prefix.Length;
                if (line.StartsWith(Prefix, StringComparison.Ordinal) && getter > start) members.Add(line.Substring(start, getter - start));
            }
        }
        return new([.. members]);
    }
}
