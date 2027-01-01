// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Management.Automation.Language;

namespace Community.Zabbix.PowerShell.Sessions;

/// <summary>
/// Completes the <c>-Name</c> of a <c>ZbxSession</c> command with the names of the sessions running in the runspace's
/// context, each once, and only those of <c>-Kind</c> when it is given. It sends nothing anywhere and offers no file names.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixAnySessionCompleterAttribute : ArgumentCompleterFactoryAttribute
{
    /// <inheritdoc/>
    public override IArgumentCompleter Create() => new Completer();

    private sealed class Completer : IArgumentCompleter
    {
        public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters)
            => ZabbixContext.TryGetCurrent(out ZabbixContext? context)
                ? context.Sessions.All
                    .Where(session => Kinds(fakeBoundParameters) is not { } kinds || kinds.Contains(session.Kind))
                    .Select(session => session.Name)
                    .Where(name => name.StartsWith(wordToComplete ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(name => new CompletionResult(ZabbixCompletion.Quote(name), name, CompletionResultType.ParameterValue, name))
                : [];

        // The -Kind already on the line, or null when there is none or it does not read as one.
        private static ZabbixSessionKind[]? Kinds(IDictionary? bound)
            => bound?["Kind"] is { } given && LanguagePrimitives.TryConvertTo(given, out ZabbixSessionKind[] kinds) ? kinds : null;
    }
}
