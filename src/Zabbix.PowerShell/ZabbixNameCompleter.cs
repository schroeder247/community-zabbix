// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;
using System.Management.Automation.Language;
using Community.Zabbix.PowerShell.Diagnostics;
using Microsoft.Extensions.Caching.Memory;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Completes the names of one entity on the command's server that start with the word being completed — at most
/// <see cref="ZabbixCompletion.Limit"/> of them, asked for with <c>search</c>/<c>startSearch</c>/<c>limit</c> — kept per
/// server, entity and word in the context's <see cref="IMemoryCache"/> for <see cref="ZabbixCompletion.Lifetime"/>.
/// The fetch is bounded by <see cref="ZabbixCompletion.Deadline"/> through a <see cref="CancellationTokenSource"/> on
/// the clock, so a slow server
/// costs the user one short pause and the request is cancelled, not abandoned; a failure offers nothing, caches nothing,
/// and is logged (<see cref="ZabbixPowerShellLog.CompletionFailed"/>), surfacing as a warning on the next command.
/// </summary>
/// <typeparam name="TEntity">The entity.</typeparam>
/// <param name="shape">The entity's shape.</param>
/// <param name="insertsId">
/// Whether a completion inserts the object's id, listed by its name (<see cref="ZabbixIdCompleterAttribute{TEntity}"/>), rather
/// than its name.
/// </param>
internal sealed class ZabbixNameCompleter<TEntity>(ZabbixEntityShape<TEntity> shape, bool insertsId = false) : IArgumentCompleter
{
    public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters)
    {
        if (insertsId) return CompleteIds(wordToComplete, fakeBoundParameters);
        if (!ZabbixContext.TryGetCurrent(out ZabbixContext? context)) return [];
        ZabbixConnection? connection = ConnectionOf(context, fakeBoundParameters);
        // A word with a wildcard completes the names it matches (Get-ZbxHost *web<Tab>), as the parameter would; the
        // server is asked with the API's one wildcard ('?' becomes '*', the answer is narrowed here).
        string prefix = (wordToComplete ?? string.Empty).Trim('\'', '"');
        if (connection is null || !TryNames(context, connection, prefix.Replace('?', '*'), out IReadOnlyList<KeyValuePair<string, string>>? names)) return [];

        ZabbixNamePattern? pattern = WildcardPattern.ContainsWildcardCharacters(prefix) ? ZabbixNamePattern.Parse(prefix + "*") : null;
        return names
            .Where(pair => pattern?.IsMatch(pair.Key) ?? pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(pair => new CompletionResult(ZabbixCompletion.Quote(pair.Key), pair.Key, CompletionResultType.ParameterValue, $"{pair.Key} ({shape.IdField} {pair.Value})"));
    }

    // An id parameter: the objects whose name starts with the word, or, for a word of digits, those whose id does (of the
    // first ZabbixCompletion.Limit by name: the API has no id prefix search), each inserted as its id and listed by name.
    private IEnumerable<CompletionResult> CompleteIds(string? wordToComplete, IDictionary? fakeBoundParameters)
    {
        if (!ZabbixContext.TryGetCurrent(out ZabbixContext? context) || ConnectionOf(context, fakeBoundParameters) is not { } connection) return [];
        string word = (wordToComplete ?? string.Empty).Trim('\'', '"');
        bool byId = word.Length > 0 && word.All(char.IsAsciiDigit);
        if (!TryNames(context, connection, byId ? string.Empty : word.Replace('?', '*'), out IReadOnlyList<KeyValuePair<string, string>>? names)) return [];
        ZabbixNamePattern? pattern = !byId && WildcardPattern.ContainsWildcardCharacters(word) ? ZabbixNamePattern.Parse(word + "*") : null;
        return names
            .Where(pair => pair.Value.Length > 0 && (byId ? pair.Value.StartsWith(word, StringComparison.Ordinal)
                : pattern?.IsMatch(pair.Key) ?? pair.Key.StartsWith(word, StringComparison.OrdinalIgnoreCase)))
            .Select(pair => new CompletionResult(pair.Value, pair.Key, CompletionResultType.ParameterValue, $"{pair.Key} ({shape.IdField} {pair.Value})"));
    }

    // The connection a completion asks: the command's -Connection, by object or name, else the current one.
    private static ZabbixConnection? ConnectionOf(ZabbixContext context, IDictionary? fakeBoundParameters) => fakeBoundParameters?["Connection"] switch
    {
        ZabbixConnection given => given,
        string name when context.Servers.TryGetValue(name, out ZabbixConnection? named) => named,
        _ => context.Current,
    };

    private bool TryNames(ZabbixContext context, ZabbixConnection connection, string start, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IReadOnlyList<KeyValuePair<string, string>>? names)
        => ZabbixCompletionFetch.TryFetch(context, connection, (shape.Api, start.ToUpperInvariant()), shape.Api, async (client, cancellationToken) =>
        {
            IReadOnlyList<TEntity> found = await shape.SelectStartingWithAsync(client, start, ZabbixCompletion.Limit, cancellationToken).ConfigureAwait(false);
            return [.. found
                .Select(entity => new KeyValuePair<string, string>(shape.NameOf(entity) ?? string.Empty, shape.IdOf(entity)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty))
                .Where(pair => pair.Key.Length > 0)
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)];
        }, out names);
}
