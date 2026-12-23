// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Management.Automation.Runspaces;
using System.Xml.Linq;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// What the help tests read, built once for their class instead of once for each test: a runspace with the three modules,
/// every module cmdlet's <c>Get-Help -Full</c>, the modules' commands, and each module's examples parsed and statically
/// bound. <c>Get-Help</c> and the static binder are the slow part of those tests, and several tests asked the same of them.
/// The tests of one class run one after another, so the runspace is never used by two at once.
/// </summary>
public sealed class HelpFixture : IDisposable
{
    private static readonly XNamespace Command = "http://schemas.microsoft.com/maml/dev/command/2004/10";
    private static readonly XNamespace Dev = "http://schemas.microsoft.com/maml/dev/2004/10";

    private readonly Dictionary<string, Hashtable> _help = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<HelpBinding>> _examples = new(StringComparer.Ordinal);
    private Dictionary<string, CommandInfo>? _commands;

    internal Shell Shell { get; } = Shell.Open();

    /// <summary>The commands of the three modules, by name, read once.</summary>
    internal IReadOnlyDictionary<string, CommandInfo> Commands => _commands ??= Shell.Invoke("Get-Command -Module Community.Zabbix, Community.Zabbix.Agent, Community.Zabbix.Proxy")
        .Output.Select(found => (CommandInfo)found.BaseObject).ToDictionary(found => found.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every cmdlet of <paramref name="module"/> with its <c>Get-Help -Full</c>, by name: a script takes it as <c>$help</c>.</summary>
    /// <param name="module">The module's name.</param>
    internal Hashtable HelpOf(string module)
    {
        if (!_help.TryGetValue(module, out Hashtable? help))
        {
            Run run = Shell.Invoke("""
                $all = @{}
                Get-Command -Module $module -CommandType Cmdlet | ForEach-Object { $all[$_.Name] = Get-Help $_.Name -Full }
                $all
                """, new Dictionary<string, object?> { ["module"] = module });
            Assert.Empty(run.Errors);
            _help[module] = help = (Hashtable)Assert.Single(run.Output).BaseObject;
        }
        return help;
    }

    /// <summary>Each example of <paramref name="module"/>'s help, every Zabbix command in it bound once.</summary>
    /// <param name="module">The module's name.</param>
    internal IReadOnlyList<HelpBinding> ExamplesOf(string module)
    {
        if (!_examples.TryGetValue(module, out IReadOnlyList<HelpBinding>? bound))
        {
            string[] examples = [.. XDocument.Load(ModuleUnderTest.Named(module).HelpFile).Descendants(Command + "example").Select(e => e.Element(Dev + "code")!.Value)];
            _examples[module] = bound = Bind(examples);
        }
        return bound;
    }

    /// <summary>
    /// Parses each script and statically binds every Zabbix command in it (<see cref="StaticParameterBinder"/>, the engine's
    /// own binder, which runs nothing), resolving each command through this runspace.
    /// </summary>
    /// <param name="scripts">The scripts.</param>
    internal IReadOnlyList<HelpBinding> Bind(IEnumerable<string> scripts)
    {
        var bound = new List<HelpBinding>();
        foreach (string script in scripts)
        {
            ScriptBlockAst ast = Parser.ParseInput(script, out _, out ParseError[] errors);
            if (errors.Length > 0)
            {
                bound.Add(new HelpBinding(script, errors[0].Message, null, null, null));
                continue;
            }
            foreach (CommandAst commandAst in ast.FindAll(a => a is CommandAst, true).Cast<CommandAst>())
            {
                string? name = commandAst.GetCommandName();
                if (name is null || !name.Contains("-Zbx", StringComparison.Ordinal)) continue;
                if (!Commands.TryGetValue(name, out CommandInfo? info))
                {
                    bound.Add(new HelpBinding(script, null, commandAst, null, null));
                    continue;
                }
                // The binder resolves the command through the thread's default runspace: this one, for the call.
                Runspace? before = Runspace.DefaultRunspace;
                Runspace.DefaultRunspace = Shell.Runspace;
                try
                {
                    bound.Add(new HelpBinding(script, null, commandAst, info, StaticParameterBinder.BindCommand(commandAst, resolve: true)));
                }
                finally
                {
                    Runspace.DefaultRunspace = before;
                }
            }
        }
        return bound;
    }

    public void Dispose() => Shell.Dispose();
}

/// <summary>One Zabbix command of a help script, as the static binder bound it, or why it could not be.</summary>
/// <param name="Script">The whole script.</param>
/// <param name="ParseError">Why the script does not parse; nothing was bound.</param>
/// <param name="Command">The command.</param>
/// <param name="Info">The command the modules export under its name; <see langword="null"/> when none does.</param>
/// <param name="Result">What the binder bound.</param>
internal sealed record HelpBinding(string Script, string? ParseError, CommandAst? Command, CommandInfo? Info, StaticBindingResult? Result);
