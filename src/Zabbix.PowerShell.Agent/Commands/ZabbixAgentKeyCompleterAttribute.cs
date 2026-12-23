// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Management.Automation.Language;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Completes the name of an item key an agent answers (<c>Test-ZbxAgentItem system.cpu.&lt;Tab&gt;</c>): the keys of the
/// agent session the command names in <c>-Session</c> (its handlers, plugins, bundled and built-in keys), else the keys
/// Zabbix's own agents answer. A name: the key's parameters, where it takes any, are typed after it.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixAgentKeyCompleterAttribute : ArgumentCompleterFactoryAttribute
{
    // The keys a session-less agent answers: the built-in and bundled keys, as Test-ZbxAgentItem without -Session answers them.
    private static readonly Lazy<string[]> s_builtIn = new(() => [.. ZabbixItemDictionary.BuiltIn(Environment.MachineName).Keys.Order(StringComparer.Ordinal)]);

    /// <summary>Whether to offer only the keys a scriptblock is registered for on the session (<c>Unregister-ZbxAgentHandler</c>).</summary>
    public bool RegisteredOnly { get; init; }

    /// <inheritdoc/>
    public override IArgumentCompleter Create() => new Completer(RegisteredOnly);

    private sealed class Completer(bool registeredOnly) : IArgumentCompleter
    {
        public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters)
        {
            ZabbixAgentSession? session = SessionOf(fakeBoundParameters?["Session"]);
            IEnumerable<string> keys = session is null
                ? registeredOnly ? [] : s_builtIn.Value
                : session.Handlers.Keys.Where(key => !registeredOnly || session.HasRegisteredHandler(key)).Order(StringComparer.Ordinal);
            string prefix = (wordToComplete ?? string.Empty).Trim('\'', '"');
            return keys
                .Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(key => new CompletionResult(ZabbixCompletion.Quote(key), key, CompletionResultType.ParameterValue, key));
        }

        // The session as the command was given it so far: the object, or a running session's name.
        private static ZabbixAgentSession? SessionOf(object? bound) => (bound is PSObject wrapped ? wrapped.BaseObject : bound) switch
        {
            ZabbixAgentSession session => session,
            string name when ZabbixContext.TryGetCurrent(out ZabbixContext? context) && context.Sessions.TryGet(name, out ZabbixAgentSession? named) => named,
            _ => null,
        };
    }
}
