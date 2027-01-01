// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>An object another command's example creates, which a generated example works on.</summary>
/// <param name="Command">The command whose example creates it (<c>New-ZbxSla</c>).</param>
/// <param name="Example">That example's number on the command's page, from 1.</param>
/// <param name="Name">The object's name in the examples (<c>Business hours SLA</c>).</param>
internal sealed record ExampleCreator(string Command, int Example, string Name);

/// <summary>
/// What a command's examples assume before the first one runs, all of which the help shows: a reader who copies an
/// example must be able to make it work from the page alone. <c>tools/Test-ZbxHelpExamples.ps1</c> sets up exactly this
/// before it runs the examples against a live server.
/// </summary>
/// <param name="Code">The statements to run first: the help script's text ahead of its first <c>#region</c>, or the
/// schema's <c>liveSetup</c> of a generated command's object. Empty when there are none.</param>
/// <param name="Cleanup">The statements that put the server back: the help script's text after its last <c>#endregion</c>.</param>
/// <param name="Objects">The example objects (<see cref="ExampleObjects"/>) the examples name.</param>
/// <param name="Creators">The other commands' examples that create what a generated command's examples work on.</param>
/// <param name="Connected">Whether an example runs a command that talks to the server's API, so needs a connection.</param>
internal sealed record ExampleSetup(string Code, string Cleanup, IReadOnlyList<string> Objects, IReadOnlyList<ExampleCreator> Creators, bool Connected)
{
    /// <summary>Whether there is anything to say ahead of the examples.</summary>
    public bool HasPrerequisites => Code.Length > 0 || Objects.Count > 0 || Creators.Count > 0;
}

/// <summary>
/// The example objects: the few hosts, groups and items every help example may name, as
/// <c>tools/Test-ZbxHelpExamples.Fixtures.ps1</c> creates them before each example file runs. The file has two regions,
/// the statements that create the objects and the ones that remove them; the reference index prints both, and
/// <c>about_Community.Zabbix_Examples</c> carries the same text for <c>Get-Help</c> (a test holds the two together).
/// </summary>
/// <param name="Create">The statements that create the objects.</param>
/// <param name="Remove">The statements that remove them.</param>
/// <param name="Names">The names the objects are created under, in the file's order.</param>
internal sealed partial record ExampleObjects(string Create, string Remove, IReadOnlyList<string> Names)
{
    /// <summary>No example objects: a module built without the fixtures file.</summary>
    public static ExampleObjects None { get; } = new(string.Empty, string.Empty, []);

    // The name a New- command creates its object under: the first -Name, -Host or -Macro after the command.
    [GeneratedRegex(@"New-Zbx\w+\s[^|\n]*?-(?:Name|Host|Macro)\s+'(?<name>[^']+)'")]
    private static partial Regex Created();

    /// <summary>Reads the fixtures file: its first region creates the objects, its second removes them.</summary>
    /// <param name="text">The file.</param>
    /// <param name="errors">Collects what is malformed.</param>
    public static ExampleObjects Parse(string text, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(errors);
        HelpScript script = HelpScriptParser.Parse(text, errors);
        if (script.Examples.Count != 2)
        {
            errors.Add("the example objects file has two regions: the statements that create the objects, then the ones that remove them");
            return None;
        }
        string create = script.Examples[0].Code;
        return new(create, script.Examples[1].Code, [.. Created().Matches(create).Select(match => match.Groups["name"].Value).Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>The example objects <paramref name="code"/> names: a name after a quote, a slash or a parenthesis, whole
    /// (<c>'web-01'</c>, <c>last(/web-01/app.requests)</c>; never <c>'Web App Nginx'</c> for <c>Web App</c>).</summary>
    /// <param name="code">Example code.</param>
    public IReadOnlyList<string> NamedIn(string code)
        => [.. Names.Where(name => Regex.IsMatch(code, @"(?<=['""/(])" + Regex.Escape(name) + @"(?=['""/)])"))];
}

/// <summary>
/// The sample names of the API's objects (<c>schema/zabbix-api.json</c>, <c>services[].help.sample</c>): the name the
/// generated examples give one object of each kind, by the command noun (<c>ZbxSla</c>: <c>Business hours SLA</c>), and
/// what the lab needs beyond the objects an example names (<c>help.liveSetup</c>).
/// </summary>
/// <param name="Names">The sample name by command noun.</param>
/// <param name="LiveSetup">The extra setup statements by command noun.</param>
internal sealed record ExampleSamples(IReadOnlyDictionary<string, string> Names, IReadOnlyDictionary<string, string> LiveSetup)
{
    /// <summary>No samples: a module without generated commands.</summary>
    public static ExampleSamples None { get; } = new(new Dictionary<string, string>(), new Dictionary<string, string>());

    /// <summary>Reads the samples from the API model's JSON.</summary>
    /// <param name="json">The text of <c>schema/zabbix-api.json</c>.</param>
    public static ExampleSamples Read(string json)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var liveSetup = new Dictionary<string, string>(StringComparer.Ordinal);
        using JsonDocument document = JsonDocument.Parse(json);
        foreach (JsonElement service in document.RootElement.GetProperty("services").EnumerateArray())
        {
            if (!service.TryGetProperty("help", out JsonElement help) || help.ValueKind != JsonValueKind.Object) continue;
            string client = service.GetProperty("client").GetString() ?? string.Empty;
            // ZabbixActionClient: ZbxAction, as the examples run's own reading of the model names it.
            if (client.StartsWith("Zabbix", StringComparison.Ordinal)) client = client["Zabbix".Length..];
            if (client.EndsWith("Client", StringComparison.Ordinal)) client = client[..^"Client".Length];
            string noun = "Zbx" + client;
            if (help.TryGetProperty("sample", out JsonElement sample) && sample.GetString() is { Length: > 0 } name) names[noun] = name;
            if (help.TryGetProperty("liveSetup", out JsonElement setup) && setup.GetString() is { Length: > 0 } statements) liveSetup[noun] = statements;
        }
        return new(names, liveSetup);
    }
}

/// <summary>Works out each command's <see cref="ExampleSetup"/> from its help script, the example objects and the samples.</summary>
internal static partial class ExampleSetups
{
    [GeneratedRegex(@"'(?<literal>[^']+)'")]
    private static partial Regex Literal();

    [GeneratedRegex(@"\b[A-Z][a-z]+-Zbx\w+")]
    private static partial Regex CommandName();

    // Commands of Community.Zabbix that talk to a trapper or an agent, never the API: an example of another module that
    // runs only these needs no connection.
    private static readonly HashSet<string> s_wireOnly = new(StringComparer.OrdinalIgnoreCase) { "Send-ZbxData", "Get-ZbxAgentItem", "Connect-ZbxServer" };

    /// <summary>Every command of <paramref name="cmdlets"/> with its <see cref="CmdletDoc.Setup"/> filled in.</summary>
    /// <param name="cmdlets">The commands, with their final examples.</param>
    /// <param name="scripts">The help scripts, by command.</param>
    /// <param name="objects">The example objects.</param>
    /// <param name="samples">The objects' sample names.</param>
    public static IReadOnlyList<CmdletDoc> Apply(IReadOnlyList<CmdletDoc> cmdlets, IReadOnlyDictionary<string, HelpScript> scripts, ExampleObjects objects, ExampleSamples samples)
    {
        Dictionary<string, CmdletDoc> byName = cmdlets.ToDictionary(cmdlet => cmdlet.Name, StringComparer.OrdinalIgnoreCase);
        return [.. cmdlets.Select(cmdlet => cmdlet with { Setup = Of(cmdlet, scripts.GetValueOrDefault(cmdlet.Name), byName, objects, samples) })];
    }

    private static ExampleSetup Of(CmdletDoc cmdlet, HelpScript? script, Dictionary<string, CmdletDoc> byName, ExampleObjects objects, ExampleSamples samples)
    {
        bool scripted = script is { Examples.Count: > 0 };
        string code = scripted ? script!.Setup : samples.LiveSetup.GetValueOrDefault(cmdlet.Noun, string.Empty);
        string cleanup = scripted ? script!.Cleanup : string.Empty;
        string all = string.Join('\n', cmdlet.Examples.SelectMany(example => new[] { example.Setup, example.Code }).Prepend(code));
        // A help script is whole: what its examples need beyond the example objects, its own setup creates. A generated
        // command's examples name the objects by their sample names, which the New- examples create.
        List<ExampleCreator> creators = scripted ? [] : Creators(cmdlet, all, byName, objects, samples);
        bool connected = CommandName().Matches(all).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase)
            .Any(name => byName.TryGetValue(name, out CmdletDoc? named) ? named.Parameters.Any(p => p.Name == "Connection") : !s_wireOnly.Contains(name));
        return new(code, cleanup, objects.NamedIn(all), creators, connected);
    }

    // The creating example of the command's own object (for a Get-, Set- or Remove-) and of every other object the
    // examples name by its sample name or by a search for it ('Notify*'): the first example on the New- command's page
    // that names the sample.
    private static List<ExampleCreator> Creators(CmdletDoc cmdlet, string code, Dictionary<string, CmdletDoc> byName, ExampleObjects objects, ExampleSamples samples)
    {
        var creators = new List<ExampleCreator>();
        string[] literals = [.. Literal().Matches(code).Select(match => match.Groups["literal"].Value).Distinct(StringComparer.Ordinal)];
        foreach ((string noun, string sample) in samples.Names.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (objects.Names.Contains(sample, StringComparer.Ordinal)) continue;
            bool own = string.Equals(noun, cmdlet.Noun, StringComparison.Ordinal);
            if (own && cmdlet.Verb == "New") continue;
            bool named = literals.Any(literal => literal == sample || (literal.Length > 1 && literal.EndsWith('*') && sample.StartsWith(literal.TrimEnd('*'), StringComparison.Ordinal)));
            if (!named && !own) continue;
            if (!byName.TryGetValue("New-" + noun, out CmdletDoc? creator)) continue;
            int example = creator.Examples.ToList().FindIndex(candidate => candidate.Code.Contains("'" + sample + "'", StringComparison.Ordinal));
            if (example >= 0 && creators.All(known => known.Name != sample)) creators.Add(new(creator.Name, example + 1, sample));
        }
        return creators;
    }
}
