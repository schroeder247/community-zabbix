// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The help's text reads as Microsoft's cmdlet help does: a synopsis is one sentence in the third person, present tense,
/// that says what the user gets; a description adds what the command does on the server, its parameter sets, what it
/// writes and what it needs, in two to five sentences; every example is real code with real values and a remark that is
/// a sentence. Checked on the built MAML of each module, so a regression in the generator's composition, the overlay's
/// words or a help script fails here.
/// </summary>
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed partial class HelpQualityTests
{
    private static readonly XNamespace Command = "http://schemas.microsoft.com/maml/dev/command/2004/10";
    private static readonly XNamespace Maml = "http://schemas.microsoft.com/maml/2004/10";
    private static readonly XNamespace Dev = "http://schemas.microsoft.com/maml/dev/2004/10";

    // Synopses written from the noun alone, which this check rejects: "Gets action objects.", "Changes item objects.",
    // "Deletes reg exp objects.", "Creates a action.", "Builds a Tag (modelled on HostTagRequest) as a hashtable ...", and
    // nouns spelled from the API object's code name (reg exp, cep rule, mfa, sla, ha node, smp).
    [GeneratedRegex(@"^(Gets|Changes|Deletes) [a-z ]+ objects\.$|modelled on|as a hashtable any owner|\b(reg exps?|cep rules?|mfas?|slas?|ha nodes?|dhosts?|dservices?|drules?|dchecks?)\b(?!\.\w)")]
    private static partial Regex TemplateSynopsis();

    // "a action", "a item", "an host": an article that does not fit the word after it. "a one-time" and "an hour" fit.
    [GeneratedRegex(@"\b[Aa] (?!one\b|one-)[aeio]\w*|\b[Aa]n (?!hour)[bcdfgjklmnpqrstvwxyz]\w*")]
    private static partial Regex WrongArticle();

    // A sentence ends in . ! or ? before the next sentence's capital, a parameter (-Name), a variable or the end.
    [GeneratedRegex(@"[.!?](?=\s+[A-Z(\-$]|$)")]
    private static partial Regex SentenceEnd();

    // A placeholder an example could carry instead of a value: <name>, value1, 'value', a bare id from nowhere.
    [GeneratedRegex(@"<[a-z\-]+>|'value\d?'|'<|\$item = '\d+'")]
    private static partial Regex Placeholder();

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void No_synopsis_is_a_template_and_each_is_one_sentence_in_the_help_voice(string module)
    {
        var violations = new List<string>();
        foreach ((string name, string synopsis, _, _) in Commands(module))
        {
            if (TemplateSynopsis().IsMatch(synopsis)) violations.Add($"{name}: template synopsis \"{synopsis}\"");
            // Third person, present tense: Gets, Creates, Builds, Asks, Applies ...
            if (!VoiceStart().IsMatch(synopsis)) violations.Add($"{name}: \"{synopsis}\" does not start with a verb in the third person");
            if (!synopsis.EndsWith('.') || SentenceEnd().Count(synopsis) != 1) violations.Add($"{name}: \"{synopsis}\" is not one sentence");
            if (synopsis.Contains('—', StringComparison.Ordinal)) violations.Add($"{name}: an em-dash in \"{synopsis}\"");
        }

        Assert.Empty(violations);
    }

    [GeneratedRegex(@"^[A-Z][a-z]+(s|es)\b")]
    private static partial Regex VoiceStart();

    // What a parameter's help said in the API's words instead of the module's: a PHP constant (CCepRuleHelper::
    // STATUS_ENABLED, ZBX_PROXY_...), a search parameter named by its wire field ("whose resourcename matches"), an
    // -Include name glossed by the get's option ("(Groups: selectGroups)"), and an id filter called raw ("Filters by raw
    // objectids"). An API name the help gives as a cross-reference is labelled "API name: x." and is not one of these.
    [GeneratedRegex(@"\w+::\w+|\b(?:ZBX|HOST|ITEM|TRIGGER|EVENT|ACTION|MEDIA|PROXY|SVC|SYSMAP|ZBX_FLAG)_[A-Z0-9_]{3,}\b|whose [a-z_]+ matches one of these patterns|: select[A-Z]\w+\)|Filters by raw\b|the server stores [A-Z]+_[A-Z_]+")]
    private static partial Regex ApiWords();

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void No_parameter_s_help_speaks_in_wire_names_or_PHP_constants(string module)
    {
        var violations = new List<string>();
        int parameters = 0;
        foreach (XElement entry in XDocument.Load(ModuleUnderTest.Named(module).HelpFile).Descendants(Command + "command"))
        {
            string name = entry.Element(Command + "details")!.Element(Command + "name")!.Value;
            foreach (XElement parameter in entry.Descendants(Command + "parameter"))
            {
                parameters++;
                string text = string.Join(' ', parameter.Elements(Maml + "description").Elements(Maml + "para").Select(p => p.Value.Trim()));
                if (ApiWords().Match(text) is { Success: true } word) violations.Add($"{name} -{parameter.Element(Maml + "name")?.Value}: \"{word.Value}\"");
            }
        }

        Assert.True(parameters > 20, "the help's parameters were not found");
        Assert.Empty(violations.Distinct());
    }

    [Theory]
    [InlineData("Left out, the server stores CCepRuleHelper::STATUS_ENABLED.", true)]
    [InlineData("Selects the objects whose resourcename matches one of these patterns", true)]
    [InlineData("each name fills a property (Groups: selectGroups)", true)]
    [InlineData("Filters by raw objectids", true)]
    [InlineData("Left out, the server stores Enabled.", false)]
    [InlineData("Selects the objects whose ResourceName matches one of these patterns", false)]
    [InlineData("Filters by host: ids, names, or objects. API name: hostids.", false)]
    public void The_check_tells_the_API_s_words_from_the_module_s(string help, bool offends)
        => Assert.Equal(offends, ApiWords().IsMatch(help));

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void Every_description_says_more_than_its_synopsis_in_two_to_five_sentences(string module)
    {
        var violations = new List<string>();
        foreach ((string name, string synopsis, string description, _) in Commands(module))
        {
            int sentences = SentenceEnd().Count(description);
            if (string.Equals(description, synopsis, StringComparison.Ordinal)) violations.Add($"{name}: the description repeats the synopsis");
            else if (sentences is < 2 or > 5) violations.Add($"{name}: {sentences} sentence(s) in \"{Shorten(description)}\"");
            if (description.Contains('—', StringComparison.Ordinal)) violations.Add($"{name}: an em-dash in the description");
            if (TemplateSynopsis().IsMatch(description) || WrongArticle().Match(description) is { Success: true }) violations.Add($"{name}: \"{Shorten(description)}\"");
        }

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void No_example_carries_a_placeholder_or_a_wrong_article_and_each_command_explains_one(string module)
    {
        var violations = new List<string>();
        foreach ((string name, _, _, IReadOnlyList<(string Title, string Code, string Remarks)> examples) in Commands(module))
        {
            foreach ((string title, string code, string remarks) in examples)
            {
                if (Placeholder().Match(code) is { Success: true } placeholder) violations.Add($"{name}: '{placeholder.Value}' in \"{title}\"");
                if (WrongArticle().Match(title + " " + remarks) is { Success: true } article) violations.Add($"{name}: '{article.Value}' in \"{title}\"");
                if (title.Length == 0 || char.IsLower(title[0])) violations.Add($"{name}: the example title \"{title}\" is not a capitalized phrase");
            }
            // At least one example says what it does in a sentence: a capital (or a parameter, a variable), a period.
            if (!examples.Any(example => example.Remarks.Split('\n').Any(IsSentence))) violations.Add($"{name}: no example remark is a sentence");
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Every_hand_written_command_has_a_help_script_and_the_README_counts_them()
    {
        // A generated command's examples come from the generator (the overlay's words); every other command's from its
        // help script, which tools/Test-ZbxHelpExamples.ps1 runs against a live server.
        string[] scripts = [.. ModuleUnderTest.All.SelectMany(module => Directory.GetFiles(Path.Combine(module.ProjectDirectory, "Examples"), "*.ps1"))];
        var scripted = new HashSet<string>(scripts.Select(Path.GetFileNameWithoutExtension)!, StringComparer.OrdinalIgnoreCase);
        string[] missing = [.. ModuleUnderTest.AllCmdlets
            .Where(type => !ModuleUnderTest.IsGenerated(type))
            .Select(type => type.GetCustomAttribute<CmdletAttribute>()!)
            .Select(cmdlet => cmdlet.VerbName + "-" + cmdlet.NounName)
            .Where(name => !scripted.Contains(name))];
        string readme = File.ReadAllText(Path.Combine(ModuleUnderTest.RepositoryRoot, "docs", "design", "powershell-module.md"));

        Assert.Empty(missing);
        Match claim = Assert.Single(ScriptCount().Matches(readme));
        Assert.Equal(scripts.Length, int.Parse(claim.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"\b(\d+) help scripts\b")]
    private static partial Regex ScriptCount();

    [Fact]
    public void No_example_doc_about_topic_or_overlay_help_gives_a_target_commands_hidden_InputObject_a_name_or_an_id()
    {
        // A command that acts on the objects it is given (ZabbixTargetCmdlet: every Set- and Remove-, Enable-ZbxHost,
        // Unblock-ZbxUser) takes them by -Name, by -Id or from the pipeline; its -InputObject is the pipeline's, hidden, and
        // on a Set- beside -Name it is refused. A relationship command names its objects for what they are (Add-ZbxTag -Host,
        // Add-ZbxHostGroupMember -Member) and has no -InputObject at all. Text or a number written to a hidden or missing
        // -InputObject is a call site that moved: the help scripts, the documents (the ADRs record what was decided, the
        // CHANGELOG what it replaced, and stay as written), the about topics and the overlay's help words, which the
        // generated examples are made of, are read for it. Variables are HelpTests' (the examples' static binding), as the
        // gate cannot tell a piped object from a name.
        var targets = new HashSet<string>(ModuleUnderTest.AllCmdlets
            .Where(type => type.GetProperty("InputObject") is not { } inputObject || inputObject.GetCustomAttributes<ParameterAttribute>(true).All(use => use.DontShow))
            .Select(type => type.GetCustomAttribute<CmdletAttribute>()!)
            .Select(cmdlet => cmdlet.VerbName + "-" + cmdlet.NounName), StringComparer.OrdinalIgnoreCase);
        string root = ModuleUnderTest.RepositoryRoot;
        var snippets = new List<(string Where, string Script)>();
        foreach (ModuleUnderTest module in ModuleUnderTest.All)
        {
            snippets.AddRange(Directory.GetFiles(Path.Combine(module.ProjectDirectory, "Examples"), "*.ps1").Select(file => (Path.GetRelativePath(root, file), File.ReadAllText(file))));
            string about = Path.Combine(module.ProjectDirectory, "en-US");
            if (Directory.Exists(about))
                snippets.AddRange(Directory.GetFiles(about, "about_*.help.txt").SelectMany(file => File.ReadLines(file).Select((line, index) => ($"{Path.GetRelativePath(root, file)}:{index + 1}", line))));
        }
        string[] documents = [.. Directory.GetFiles(Path.Combine(root, "docs"), "*.md", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(root, file).Replace('\\', '/').StartsWith("docs/adr/", StringComparison.Ordinal))
            .Concat(Directory.GetFiles(Path.Combine(root, "src"), "*.md", SearchOption.AllDirectories).Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            .Append(Path.Combine(root, "README.md"))];
        foreach (string file in documents)
        {
            string text = File.ReadAllText(file);
            string where = Path.GetRelativePath(root, file);
            snippets.AddRange(FencedCode().Matches(text).Select(block => (where, block.Groups[1].Value)));
            snippets.AddRange(InlineCode().Matches(FencedCode().Replace(text, string.Empty)).Select(code => (where, code.Groups[1].Value)));
        }
        using (var overlay = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "schema", "overlay.json"))))
        {
            foreach (System.Text.Json.JsonProperty entry in overlay.RootElement.GetProperty("objects").EnumerateObject())
            {
                if (!entry.Value.TryGetProperty("help", out System.Text.Json.JsonElement help)) continue;
                snippets.AddRange(help.EnumerateObject().Where(word => word.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    .Select(word => ($"schema/overlay.json objects.{entry.Name}.help.{word.Name}", word.Value.GetString()!)));
            }
        }

        var problems = new List<string>();
        foreach ((string where, string script) in snippets)
        {
            System.Management.Automation.Language.ScriptBlockAst ast = System.Management.Automation.Language.Parser.ParseInput(script, out _, out _);
            foreach (System.Management.Automation.Language.CommandAst command in ast.FindAll(node => node is System.Management.Automation.Language.CommandAst, searchNestedScriptBlocks: true).Cast<System.Management.Automation.Language.CommandAst>())
            {
                if (command.GetCommandName() is not { } name || !targets.Contains(name)) continue;
                for (int i = 1; i < command.CommandElements.Count; i++)
                {
                    if (command.CommandElements[i] is not System.Management.Automation.Language.CommandParameterAst { ParameterName: { } parameter } given
                        || !"InputObject".StartsWith(parameter, StringComparison.OrdinalIgnoreCase) || parameter.Length < 2) continue;
                    System.Management.Automation.Language.CommandElementAst? argument = given.Argument ?? (i + 1 < command.CommandElements.Count ? command.CommandElements[i + 1] : null);
                    IEnumerable<System.Management.Automation.Language.CommandElementAst> values = argument is System.Management.Automation.Language.ArrayLiteralAst list ? list.Elements : argument is null ? [] : [argument];
                    if (values.Any(value => value is System.Management.Automation.Language.ConstantExpressionAst or System.Management.Automation.Language.ExpandableStringExpressionAst))
                        problems.Add($"{where}: {command.Extent.Text}");
                }
            }
        }

        Assert.True(targets.Count >= 99 + 6, $"{targets.Count} commands with a hidden or no -InputObject");
        Assert.True(snippets.Count > 1000, $"{snippets.Count} snippets read");
        Assert.Empty(problems);
    }

    // A fenced Markdown code block's text, and an inline code span's (one backtick, one line).
    [GeneratedRegex(@"^ *```[^\n]*\n(.*?)^ *```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex FencedCode();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex InlineCode();

    private static bool IsSentence(string remark)
    {
        string text = remark.Trim();
        return text.Length > 1 && (char.IsUpper(text[0]) || text[0] is '-' or '$') && text[^1] is '.' or '!' or '?';
    }

    private static string Shorten(string text) => text.Length <= 90 ? text : text[..90] + "...";

    // Every command of the module's built MAML: its name, synopsis, description and examples.
    private static IEnumerable<(string Name, string Synopsis, string Description, IReadOnlyList<(string Title, string Code, string Remarks)> Examples)> Commands(string module)
    {
        foreach (XElement entry in XDocument.Load(ModuleUnderTest.Named(module).HelpFile).Descendants(Command + "command"))
        {
            XElement details = entry.Element(Command + "details")!;
            string synopsis = string.Join(' ', details.Element(Maml + "description")!.Elements(Maml + "para").Select(p => p.Value.Trim()));
            string description = string.Join(' ', entry.Element(Maml + "description")!.Elements(Maml + "para").Select(p => p.Value.Trim()));
            // The numbered examples: the setup and clean-up entries around them are not examples of the command.
            IReadOnlyList<(string, string, string)> examples = [.. entry.Element(Command + "examples")!.Elements(Command + "example")
                .Where(example => HelpExampleEntries.IsExample(example.Element(Maml + "title")!.Value)).Select(example => (
                HelpExampleEntries.ExampleTitle(example.Element(Maml + "title")!.Value),
                example.Element(Dev + "code")!.Value,
                string.Join('\n', example.Element(Dev + "remarks")!.Elements(Maml + "para").Select(p => p.Value))))];
            yield return (details.Element(Command + "name")!.Value, synopsis, description, examples);
        }
    }
}
