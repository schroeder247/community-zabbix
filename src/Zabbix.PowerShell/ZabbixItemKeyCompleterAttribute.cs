// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Management.Automation.Language;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Completes an item key from the keys of the items on the command's server that start with the word being completed
/// (<c>Send-ZbxData web-01 app.&lt;Tab&gt;</c>), listed with the item's name: on the host the command names in
/// <see cref="HostParameter"/> when it is given, else on any host. A key, never an item's name: the parameter takes a key.
/// The fetch, its deadline and its cache are <see cref="ZabbixCompletionFetch"/>'s.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixItemKeyCompleterAttribute : ArgumentCompleterFactoryAttribute
{
    /// <summary>
    /// The command's parameter that names the host whose keys to offer: a technical name, an id, a host object or a
    /// reference to one; <see langword="null"/> for keys on any host.
    /// </summary>
    public string? HostParameter { get; init; }

    /// <inheritdoc/>
    public override IArgumentCompleter Create() => new Completer(HostParameter);

    private sealed class Completer(string? hostParameter) : IArgumentCompleter
    {
        public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters)
        {
            if (!ZabbixContext.TryGetCurrent(out ZabbixContext? context)) return [];
            ZabbixConnection? connection = fakeBoundParameters?["Connection"] switch
            {
                ZabbixConnection given => given,
                string name when context.Servers.TryGetValue(name, out ZabbixConnection? named) => named,
                _ => context.Current,
            };
            if (connection is null) return [];
            string prefix = (wordToComplete ?? string.Empty).Trim('\'', '"');
            (string? hostName, ulong? hostId) = HostOf(hostParameter is null ? null : fakeBoundParameters?[hostParameter]);
            if (!ZabbixCompletionFetch.TryFetch(context, connection, ("item.key_", prefix, hostName, hostId), "item", async (client, cancellationToken) =>
                {
                    var parameters = new ZabbixItemGetParameters
                    {
                        Output = [ZabbixItemFields.Key, ZabbixItemFields.Name],
                        HostName = hostName,
                        HostIds = hostId is { } id ? [id] : null,
                        StartSearch = prefix.Length == 0 ? null : true,
                        Limit = ZabbixCompletion.Limit,
                    };
                    if (prefix.Length > 0) parameters.Search.Key = prefix;
                    IReadOnlyList<ZabbixItem> items = await client.Items.GetAsync(parameters, cancellationToken).ConfigureAwait(false);
                    return [.. items
                        .Where(item => item.Key is not null)
                        .DistinctBy(item => item.Key!.ToString(), StringComparer.Ordinal)
                        .Select(item => new KeyValuePair<string, string>(item.Key!.ToString()!, item.Name ?? string.Empty))
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)];
                }, out IReadOnlyList<KeyValuePair<string, string>>? keys))
            {
                return [];
            }
            return keys
                .Where(pair => pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(pair => new CompletionResult(ZabbixCompletion.Quote(pair.Key), pair.Key, CompletionResultType.ParameterValue,
                    pair.Value.Length > 0 ? $"{pair.Key} ({pair.Value})" : pair.Key));
        }

        // The host as the command was given it so far: a technical name, an id, a host, or a reference to one.
        private static (string? Name, ulong? Id) HostOf(object? bound)
        {
            object? value = bound is PSObject wrapped ? wrapped.BaseObject : bound;
            if (value is object[] { Length: 1 } single) value = single[0] is PSObject inner ? inner.BaseObject : single[0];
            return value switch
            {
                string text when ulong.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong id) => (null, id),
                string text when text.Length > 0 && !WildcardPattern.ContainsWildcardCharacters(text) => (text, null),
                ZabbixHost host => (null, host.HostId?.Value),
                ZabbixHostId id => (null, id.Value),
                ulong id => (null, id),
                int id when id > 0 => (null, (ulong)id),
                long id when id > 0 => (null, (ulong)id),
                _ => (null, null),
            };
        }
    }
}
