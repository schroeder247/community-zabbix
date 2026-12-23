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
/// Completes a <c>-Session</c> or a session command's <c>-Name</c> with the names of the running sessions of its kind in
/// the runspace's context. It sends nothing anywhere and offers no file names.
/// </summary>
/// <typeparam name="TSession">The kind of session the parameter names.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixSessionCompleterAttribute<TSession> : ArgumentCompleterFactoryAttribute
    where TSession : class, IZabbixSessionKind<TSession>
{
    /// <inheritdoc/>
    public override IArgumentCompleter Create() => new Completer();

    private sealed class Completer : IArgumentCompleter
    {
        public IEnumerable<CompletionResult> CompleteArgument(string commandName, string parameterName, string wordToComplete, CommandAst commandAst, IDictionary fakeBoundParameters)
            => ZabbixContext.TryGetCurrent(out ZabbixContext? context)
                ? context.Sessions.OfType<TSession>()
                    .Where(session => TSession.Offers(session, commandName ?? string.Empty))
                    .Select(session => session.Name)
                    .Where(name => name.StartsWith(wordToComplete ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(name => new CompletionResult(ZabbixCompletion.Quote(name), name, CompletionResultType.ParameterValue, name))
                : [];
    }
}
