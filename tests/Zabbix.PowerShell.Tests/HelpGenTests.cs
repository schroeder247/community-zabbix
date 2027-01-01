// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Xml.Linq;
using Community.Zabbix.PowerShell.HelpGen;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The help generator's source reader (<see cref="CommandSourceParser"/>) and MAML writer (<see cref="MamlWriter"/>)
/// on fixed input, without MSBuild: a golden MAML file for a checked-in sample, and the reader's boundaries — where a
/// class, an attribute and a doc comment end — each pinned by the smallest source that moves one.
/// </summary>
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed class HelpGenTests
{
    private static readonly string SampleDirectory = Path.Combine(AppContext.BaseDirectory, "HelpGenSample");
    private static readonly XNamespace Command = "http://schemas.microsoft.com/maml/dev/command/2004/10";
    private static readonly XNamespace Dev = "http://schemas.microsoft.com/maml/dev/2004/10";
    private static readonly XNamespace Maml = "http://schemas.microsoft.com/maml/2004/10";

    [Fact]
    public void The_MAML_of_the_sample_commands_is_the_checked_in_golden_file()
    {
        // On a deliberate change, the run leaves the MAML it built beside the golden file in the test output
        // (SampleCommands.maml.actual.xml); copy it over HelpGenSample/SampleCommands.maml.xml.
        IReadOnlyList<CmdletDoc> cmdlets = SampleWithHelpScript();

        string actual = MamlWriter.Build(cmdlets, "https://example.test/reference/Sample/", new Dictionary<string, string>()).ToString() + "\n";

        File.WriteAllText(Path.Combine(SampleDirectory, "SampleCommands.maml.actual.xml"), actual);
        Assert.Equal(File.ReadAllText(Path.Combine(SampleDirectory, "SampleCommands.maml.xml")).ReplaceLineEndings("\n"), actual.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("100", "100")]
    [InlineData("\"0.0.0.0\"", "0.0.0.0")]
    [InlineData("TimeSpan.FromSeconds(60)", "60 seconds")]
    [InlineData("TimeSpan.FromMinutes(2)", "2 minutes")]
    [InlineData("ZabbixConfigurationFormat.Json", "Json")]
    [InlineData("Environment.MachineName", "[Environment]::MachineName")]
    [InlineData("new ZabbixActiveAgentOptions().HostName", "The machine's host name")]
    [InlineData("[\"127.0.0.1\", \"::1\"]", "127.0.0.1, ::1")]
    [InlineData("new global::System.Management.Automation.SwitchParameter(true)", "True")]
    [InlineData("null!", null)]
    [InlineData("string.Empty", null)]
    [InlineData("[]", null)]
    [InlineData("ZabbixServerNode.DefaultPort", null)]
    public void A_parameter_s_initializer_is_its_help_default_value_where_it_says_one(string initializer, string? expected)
    {
        // dev:defaultValue: what the parameter is when it is not given, as a reader reads it; a constant declared outside
        // the module's sources has no value here, and its summary states it instead.
        Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax expression = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseExpression(initializer);

        Assert.Equal(expected, CommandSourceParser.DefaultValue(expression));
    }

    [Fact]
    public void The_MAML_writes_a_default_value_only_where_the_initializer_says_one()
    {
        IReadOnlyList<CmdletDoc> cmdlets = SampleWithHelpScript();

        System.Xml.Linq.XDocument maml = MamlWriter.Build(cmdlets, "https://example.test/reference/Sample/", new Dictionary<string, string>());

        System.Xml.Linq.XNamespace dev = "http://schemas.microsoft.com/maml/dev/2004/10";
        Assert.Equal(["100"], maml.Descendants(dev + "defaultValue").Select(value => value.Value));
    }

    [Fact]
    public void An_undecorated_base_between_two_cmdlets_lends_its_parameters_only_to_the_cmdlet_that_derives_it()
    {
        // A cmdlet is bounded by its class, not by the next [Cmdlet] attribute: otherwise New-ZbxAgentHandler's
        // help would carry the Name/Binding/PassThru of the abstract base declared after it.
        IReadOnlyList<CmdletDoc> cmdlets = Read("""
            [Cmdlet(VerbsCommon.New, "Handler")]
            public sealed class NewHandlerCommand : PSCmdlet
            {
                [Parameter] public string? Template { get; set; }
            }

            public abstract class HandlerCommand : PSCmdlet
            {
                [Parameter] public string? Name { get; set; }
            }

            [Cmdlet(VerbsLifecycle.Register, "Handler")]
            public sealed class RegisterHandlerCommand : HandlerCommand
            {
                [Parameter] public SwitchParameter PassThru { get; set; }
            }
            """);

        Assert.Equal(["New-Handler: Template", "Register-Handler: PassThru, Name"], cmdlets.Select(c => $"{c.Name}: {string.Join(", ", c.Parameters.Select(p => p.Name))}"));
    }

    [Fact]
    public void A_hand_written_part_of_a_partial_cmdlet_adds_its_parameters_to_the_help()
    {
        // New-ZbxToken -Generate is declared in a hand-written part of the generated class; the help includes it.
        IReadOnlyList<CmdletDoc> cmdlets = CommandSourceParser.Cmdlets(
        [
            CommandSourceParser.Parse("""
                using System.Management.Automation;
                [Cmdlet(VerbsCommon.New, "Token")]
                public sealed partial class NewTokenCommand : PSCmdlet
                {
                    [Parameter] public string? Name { get; set; }
                }
                """),
            CommandSourceParser.Parse("""
                using System.Management.Automation;
                public sealed partial class NewTokenCommand
                {
                    /// <summary>Also generates the secret.</summary>
                    [Parameter] public SwitchParameter Generate { get; set; }
                }
                """),
        ], []);

        CmdletDoc cmdlet = Assert.Single(cmdlets);
        Assert.Equal(["Name", "Generate"], cmdlet.Parameters.Select(p => p.Name));
        Assert.Equal("Also generates the secret.", cmdlet.Parameters[1].Description);
    }

    [Fact]
    public void An_OutputType_that_names_an_ETS_type_is_the_commands_output()
    {
        CmdletDoc cmdlet = Assert.Single(Read("""
            [Cmdlet(VerbsCommon.Get, "Info")]
            [OutputType("Community.Zabbix.PowerShell.ServerInfo", ParameterSetName = new[] { "Default" })]
            public sealed class GetInfoCommand : PSCmdlet
            {
            }
            """));

        Assert.Equal(["Community.Zabbix.PowerShell.ServerInfo"], cmdlet.OutputTypes);
    }

    [Fact]
    public void An_array_initializer_in_an_OutputType_attribute_does_not_hide_the_cmdlets_own_parameters()
    {
        // The class body starts at the class's own '{', not the first '{' after [Cmdlet]: otherwise Get-ZbxQueue's -Server,
        // -ByProxy, -Details and -First go undocumented behind OutputType's "new[] { ... }".
        CmdletDoc cmdlet = Assert.Single(Read("""
            [Cmdlet(VerbsCommon.Get, "Queue", DefaultParameterSetName = "Overview")]
            [OutputType(typeof(QueueOverview), ParameterSetName = new[] { "Overview" })]
            [OutputType(typeof(Global.QueueItem), ParameterSetName = new[] { "Details" })]
            public sealed class GetQueueCommand : PSCmdlet
            {
                [Parameter] public string? Server { get; set; }
                [Parameter(ParameterSetName = "Details")] public int Limit { get; set; }
            }
            """));

        Assert.Equal(["Server", "Limit"], cmdlet.Parameters.Select(p => p.Name));
        Assert.Equal(["QueueOverview", "QueueItem"], cmdlet.OutputTypes);
    }

    [Fact]
    public void An_attribute_ahead_of_Parameter_still_documents_the_property_it_decorates()
    {
        // The doc comment and the [Alias] are the property's wherever its [Parameter] sits in the attribute lists.
        ParameterDoc parameter = Assert.Single(Assert.Single(Read("""
            [Cmdlet(VerbsCommon.Get, "Thing")]
            public sealed class GetThingCommand : PSCmdlet
            {
                /// <summary>The thing's name.</summary>
                [Alias("ThingName"), SupportsWildcards]
                [Parameter(Mandatory = true, Position = 0)]
                public virtual string Name { get; set; } = "";
            }
            """)).Parameters);

        Assert.Equal(("The thing's name.", "string", "ThingName", true, true, 0), (parameter.Description, parameter.TypeText, string.Join(", ", parameter.Aliases), parameter.Wildcards, parameter.Mandatory, parameter.Uses[0].Position));
    }

    [Fact]
    public void An_attribute_quoted_in_a_comment_or_a_string_is_not_read()
    {
        IReadOnlyList<CmdletDoc> cmdlets = Read("""
            /// <summary>Declare it with <c>[Cmdlet(VerbsCommon.Get, "Ghost")]</c>.</summary>
            public abstract class GhostBase : PSCmdlet
            {
                // [Parameter] public string? Commented { get; set; }
                public string Text { get; set; } = "[Parameter] public string? Quoted { get; set; }";
            }

            [Cmdlet("Get", "Real")]
            public sealed class GetRealCommand : GhostBase
            {
                /// <summary>Quoted as <c>[Parameter(Mandatory = true)]</c> in prose.</summary>
                [Parameter] public string? Name { get; set; }
            }
            """);

        CmdletDoc cmdlet = Assert.Single(cmdlets);
        Assert.Equal(("Get-Real", "Name", false), (cmdlet.Name, Assert.Single(cmdlet.Parameters).Name, cmdlet.Parameters[0].Mandatory));
    }

    [Fact]
    public void A_commands_own_alias_is_the_commands_and_a_parameters_alias_is_the_parameters()
    {
        // The manifest's AliasesToExport is every command's own [Alias]; a parameter's never joins it.
        CmdletDoc cmdlet = Assert.Single(Read("""
            [global::System.Management.Automation.Cmdlet(global::System.Management.Automation.VerbsCommon.Get, "Item")]
            [global::System.Management.Automation.Alias("gi2", "getitem")]
            public sealed class GetItemCommand : PSCmdlet
            {
                [global::System.Management.Automation.Parameter, global::System.Management.Automation.Alias("Key")]
                public string? Name { get; set; }
            }
            """));

        Assert.Equal(("gi2, getitem", "Key"), (string.Join(", ", cmdlet.Aliases), string.Join(", ", cmdlet.Parameters[0].Aliases)));
    }

    [Fact]
    public void A_parameter_hidden_in_any_set_is_in_no_syntax_line_parameter_entry_or_input_type()
    {
        // DontShow hides a parameter from the user in every set, even one whose attribute doesn't say it (Learn, "Parameter
        // Attribute Declaration"), such as the -InputObject a Get- takes piped ids and names through: neither the MAML nor
        // the reference page documents it, and the sets keep their syntax lines.
        IReadOnlyList<CmdletDoc> cmdlets = Read("""
            [Cmdlet(VerbsCommon.Get, "Thing", DefaultParameterSetName = "ByName")]
            public sealed class GetThingCommand : PSCmdlet
            {
                /// <summary>The thing's name.</summary>
                [Parameter(ParameterSetName = "ByName", Position = 0)]
                public string[]? Name { get; set; }

                /// <summary>The thing's id.</summary>
                [Parameter(Mandatory = true, ParameterSetName = "ById", ValueFromPipelineByPropertyName = true)]
                public long[]? Id { get; set; }

                /// <summary>A piped id or name.</summary>
                [Parameter(ValueFromPipeline = true, DontShow = true)]
                public PSObject? InputObject { get; set; }

                /// <summary>A record, hidden in one set and so in both.</summary>
                [Parameter(ParameterSetName = "ByName", ValueFromPipelineByPropertyName = true, DontShow = true)]
                [Parameter(ParameterSetName = "ById")]
                public PSObject? Record { get; set; }
            }
            """);

        System.Xml.Linq.XDocument maml = MamlWriter.Build(cmdlets, "https://example.test/reference/Sample/", new Dictionary<string, string>());
        string page = MarkdownWriter.Build(cmdlets, "https://example.test/reference/Sample/", "Sample", new Dictionary<string, string>()).Single(p => p.Name == "Get-Thing.md").Text;

        System.Xml.Linq.XNamespace command = "http://schemas.microsoft.com/maml/dev/command/2004/10";
        System.Xml.Linq.XNamespace dev = "http://schemas.microsoft.com/maml/dev/2004/10";
        System.Xml.Linq.XNamespace text = "http://schemas.microsoft.com/maml/2004/10";
        Assert.True(Assert.Single(cmdlets).Parameters.Single(p => p.Name == "InputObject").Hidden);
        Assert.True(Assert.Single(cmdlets).Parameters.Single(p => p.Name == "Record").Hidden);
        Assert.Equal(
            ["Name", "Id"],
            maml.Descendants(command + "syntaxItem").Select(item => string.Join(", ", item.Elements(command + "parameter").Select(p => p.Element(text + "name")!.Value))));
        Assert.Equal(["Name", "Id"], maml.Descendants(command + "parameters").SelectMany(list => list.Elements(command + "parameter")).Select(p => p.Element(text + "name")!.Value));
        Assert.Equal(["long[]"], maml.Descendants(command + "inputType").Select(input => input.Element(dev + "type")!.Element(text + "name")!.Value));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(page, "^### By(Name|Id)", System.Text.RegularExpressions.RegexOptions.Multiline));
        Assert.DoesNotContain("InputObject", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Record", page, StringComparison.Ordinal);
        Assert.DoesNotContain("PSObject", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hidden_router_lists_the_types_it_takes_by_name_never_PSObject()
    {
        // Az's and the cmdlet guidelines' INPUTS name types a reader can pipe: a Remove-'s router takes the object a Get-
        // wrote, its id, a name and a CSV row (ZabbixTargetCmdlet.Route), so those are its entries.
        IReadOnlyList<CmdletDoc> cmdlets = Read("""
            [Cmdlet(VerbsCommon.Remove, "Thing", DefaultParameterSetName = "ById")]
            public sealed class RemoveThingCommand : PSCmdlet
            {
                /// <summary>The things' names.</summary>
                [Parameter(Mandatory = true, ParameterSetName = "ByName", Position = 0)]
                public string[]? Name { get; set; }

                /// <summary>The things' ids.</summary>
                [Parameter(Mandatory = true, ParameterSetName = "ById")]
                public ZabbixThingId[]? Id { get; set; }

                /// <summary>The objects to act on, from the pipeline.</summary>
                [Parameter(ValueFromPipeline = true, ParameterSetName = "ByInput", DontShow = true)]
                public PSObject[]? InputObject { get; set; }
            }
            """);

        System.Xml.Linq.XDocument maml = MamlWriter.Build(cmdlets, "https://example.test/reference/Sample/", new Dictionary<string, string>());
        System.Xml.Linq.XNamespace command = "http://schemas.microsoft.com/maml/dev/command/2004/10";
        System.Xml.Linq.XNamespace dev = "http://schemas.microsoft.com/maml/dev/2004/10";
        System.Xml.Linq.XNamespace text = "http://schemas.microsoft.com/maml/2004/10";
        Assert.Equal(
            ["ZabbixThing", "ZabbixThingId", "string", "PSCustomObject"],
            maml.Descendants(command + "inputType").Select(input => input.Element(dev + "type")!.Element(text + "name")!.Value));
    }

    [Fact]
    public void A_Get_s_router_lists_the_id_and_the_name_it_takes()
    {
        IReadOnlyList<CmdletDoc> cmdlets = Read("""
            [Cmdlet(VerbsCommon.Get, "Thing")]
            public sealed class GetThingCommand : PSCmdlet
            {
                /// <summary>The things' names.</summary>
                [Parameter(Position = 0)]
                public string[]? Name { get; set; }

                /// <summary>The things' ids.</summary>
                [Parameter(ValueFromPipelineByPropertyName = true)]
                public ZabbixThingId[]? Id { get; set; }

                /// <summary>The names or ids to read, from the pipeline.</summary>
                [Parameter(ValueFromPipeline = true, DontShow = true)]
                public PSObject? InputObject { get; set; }
            }
            """);

        XNamespace dev = "http://schemas.microsoft.com/maml/dev/2004/10";
        Assert.Equal(
            ["ZabbixThingId", "string", "ZabbixThingId[]"],
            MamlWriter.Build(cmdlets, "https://example.test/reference/Sample/", new Dictionary<string, string>())
                .Descendants(Command + "inputType").Select(input => input.Element(dev + "type")!.Element(Maml + "name")!.Value));
    }

    [Theory]
    [InlineData("global::System.Security.SecureString?", "SecureString")]
    [InlineData("string[]?", "string[]")]
    [InlineData("global::Community.Zabbix.PowerShell.ZabbixReference<global::Community.Zabbix.Api.ZabbixHost>[]", "ZabbixReference<ZabbixHost>[]")]
    [InlineData("System.Collections.Generic.Dictionary<string, int?>", "Dictionary<string, int>")]
    public void A_type_is_displayed_without_namespaces_or_nullable_markers(string written, string displayed)
        => Assert.Equal(displayed, ParameterDoc.DisplayTypeOf(written));

    [Fact]
    public void A_types_summary_reaches_INPUTS_and_OUTPUTS_in_a_shell_readers_words()
    {
        // A type's summary is written for the SDK's readers. The help keeps what the type is: the first sentence without
        // its "Represents", its parentheses and what follows a colon. Of two types of one simple name, the command's
        // source says which it means, as the compiler reads it: the namespace it writes, else the command's own
        // namespace outwards, else the one nearest the root.
        string directory = Directory.CreateTempSubdirectory("helpgen-types-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "A.Module.xml"), """
                <doc><members>
                  <member name="T:Sample.Module.Widget"><summary>Manages the module's lifetime.</summary></member>
                  <member name="T:Sample.Module.Session"><summary>Represents a widget store kept open as a session: the SDK's <see cref="T:Sample.Store"/>, built with <c>CreateBuilder</c>. More.</summary></member>
                  <member name="T:Sample.Module.WidgetId"><summary>The id of a widget (a number): typed so that another id doesn't compile here.</summary></member>
                </members></doc>
                """);
            File.WriteAllText(Path.Combine(directory, "B.Sdk.xml"), """
                <doc><members>
                  <member name="T:Sample.Widget"><summary>Represents a widget of the store.</summary></member>
                  <member name="T:Sample.Stores.Session"><summary>One store's data session.</summary></member>
                  <member name="T:Sample.Reference`1"><summary>Represents a reference: one parameter, three spellings.</summary></member>
                </members></doc>
                """);

            Dictionary<string, string> types = TypeSummaries.Load(Directory.GetFiles(directory));

            Assert.Equal("A widget of the store.", TypeSummaries.Of(types, "global::Sample.Widget[]?", "Sample.Module.Commands"));
            Assert.Equal("Manages the module's lifetime.", TypeSummaries.Of(types, "Widget", "Sample.Module.Commands"));
            Assert.Equal("A widget of the store.", TypeSummaries.Of(types, "Widget", "Sample.Commands"));
            Assert.Equal("A widget of the store.", TypeSummaries.Of(types, "Widget"));
            Assert.Equal("A widget store kept open as a session.", TypeSummaries.Of(types, "Session", "Sample.Module.Commands"));
            Assert.Equal("One store's data session.", TypeSummaries.Of(types, "Stores.Session", "Sample.Module.Commands"));
            Assert.Equal("The id of a widget.", TypeSummaries.Of(types, "WidgetId[]", "Sample.Module"));
            Assert.Equal("A reference.", TypeSummaries.Of(types, "Reference<Widget>", "Sample.Module"));
            Assert.Equal("A name, an id, or the object itself: a ZabbixHostGroup that a Get- command wrote.", TypeSummaries.Of(types, "global::Community.Zabbix.PowerShell.ZabbixReference<global::Community.Zabbix.ZabbixHostGroup>[]?"));
            Assert.Equal("Text.", TypeSummaries.Of(types, "string[]"));
            Assert.Null(TypeSummaries.Of(types, "Unknown", "Sample.Module"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("Creates without asking; <c>-WhatIf</c> still applies\n    (<see cref=\"ZabbixCmdlet.ShouldProcessUnlessForced\"/>).", "Creates without asking; -WhatIf still applies.")]
    [InlineData("The hosts to select. Wire field <c>hostids</c>.", "The hosts to select. API name: hostids.")]
    [InlineData("Returns the <see cref=\"T:Sample.Widget\"/> (a <see cref=\"T:Sample.Gear\"/> too) when <see langword=\"null\"/>.", "Returns the Widget (a Gear too) when $null.")]
    public void A_doc_comment_becomes_help_text_without_the_notes_to_the_codes_readers(string comment, string help)
        => Assert.Equal(help, CommandSourceParser.PlainText(comment));

    [Fact]
    public void A_generated_example_keeps_its_code_lines_and_its_remark_paragraphs()
    {
        // The generator writes a generated command's examples as <example> doc comments: the code keeps its lines (an
        // indented continuation too) and its entities decoded, and each <para> is one remark paragraph.
        CmdletDoc get = SampleWithHelpScript().Single(c => c.Name == "Get-SmpWidget");

        Assert.Equal(
            [
                new ExampleDoc("Get a widget by name", "Get-SmpWidget -Name 'gear & sprocket'", "Gets the widget named gear & sprocket."),
                new ExampleDoc("Count the widgets of a pipeline", "Get-SmpWidget |\n    Measure-Object", "Gets every widget and counts them.\nA second paragraph is a second remark."),
            ],
            get.Examples);
    }

    [Fact]
    public void A_help_script_replaces_the_synopsis_and_the_description_and_gives_the_examples()
    {
        // Examples/<Verb-Noun>.ps1's comment-based help block: .SYNOPSIS and .DESCRIPTION replace the class's paragraphs
        // (a wrapped section is one paragraph); each region is an example, its wrapped comment lines one remark
        // paragraph and a bare '#' line the start of the next.
        CmdletDoc remove = SampleWithHelpScript().Single(c => c.Name == "Remove-SmpWidget");

        Assert.Equal("Removes widgets from the store.", remove.Synopsis);
        Assert.Equal("The Remove-SmpWidget cmdlet deletes the widget given to -InputObject. It asks first unless -Force is given.", remove.Description);
        Assert.Equal(
            [
                new ExampleDoc("Remove a widget", "$widget | Remove-SmpWidget -Force", "The widget comes from the pipeline; -Force skips the prompt.\nA bare comment line starts a second paragraph."),
                new ExampleDoc("Remove widgets in batches", "$spare | Remove-SmpWidget -BatchSize 10 -ThrottleLimit 2", "-BatchSize adds -ThrottleLimit.") { Setup = "$spare = New-SmpWidget -Name 'spare'" },
            ],
            remove.Examples);
    }

    [Fact]
    public void The_code_around_a_help_scripts_regions_is_what_the_examples_need_and_the_help_shows_it()
    {
        // A reader runs an example from the page: the code ahead of the first region (what every example needs), between
        // two regions (what the next one needs) and after the last (the clean-up) is in the help, never only in the
        // file the live run executes. The licence header and the note to maintainers that open the file are not setup.
        CmdletDoc remove = SampleWithHelpScript().Single(c => c.Name == "Remove-SmpWidget");

        Assert.NotNull(remove.Setup);
        Assert.Equal("# The widget the first example removes.\n$widget = Get-SmpWidget -Name 'gear'", remove.Setup.Code);
        Assert.Equal("Remove-SmpWidget -Name 'gear*' -Force", remove.Setup.Cleanup);
        Assert.True(remove.Setup.HasPrerequisites);

        XElement[] entries = [.. MamlWriter.Build([remove], "https://example.test/reference/Sample/", new Dictionary<string, string>()).Descendants(Command + "example")];
        Assert.Equal(
            ["Before you run the examples", "Example 1: Remove a widget", "Example 2: Remove widgets in batches", "Clean up"],
            entries.Select(entry => entry.Element(Maml + "title")!.Value.Trim('-', ' ')));
        Assert.Equal(remove.Setup.Code, entries[0].Element(Dev + "code")!.Value);
        Assert.Equal("# Before this example, run:\n$spare = New-SmpWidget -Name 'spare'\n\n# The example:\n$spare | Remove-SmpWidget -BatchSize 10 -ThrottleLimit 2", entries[2].Element(Dev + "code")!.Value);
        Assert.Equal("Remove-SmpWidget -Name 'gear*' -Force", entries[3].Element(Dev + "code")!.Value);

        string page = MarkdownWriter.Build([remove], "https://example.test/reference/Sample/", "Sample", new Dictionary<string, string>()).Single(p => p.Name == "Remove-SmpWidget.md").Text;
        Assert.Contains("### Before you run the examples", page, StringComparison.Ordinal);
        Assert.Contains("Before this example, run:", page, StringComparison.Ordinal);
        Assert.Contains("### Clean up", page, StringComparison.Ordinal);
        Assert.True(page.IndexOf("### Before you run the examples", StringComparison.Ordinal) < page.IndexOf("### Example 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Both_help_formats_explain_the_builder_pipeline_routing_and_progress()
    {
        IReadOnlyList<CmdletDoc> commands = CommandGuidance.Apply(Read("""
            /// <summary><para type="synopsis">Builds a part for the -Part of Set-Thing.</para></summary>
            [Cmdlet(VerbsCommon.New, "Part")]
            [OutputType(typeof(PartRequest))]
            public sealed class NewPartCommand : PSCmdlet { }

            [Cmdlet(VerbsCommon.Set, "Thing", SupportsShouldProcess = true)]
            public sealed class SetThingCommand : PSCmdlet
            {
                /// <summary>One or more parts.</summary>
                [Parameter]
                public PartRequest[]? Part { get; set; }
                /// <summary>A piped name selects the same way.</summary>
                [Parameter]
                public string? Name { get; set; }
                /// <summary>Objects from the pipeline.</summary>
                [Parameter(ValueFromPipeline = true, DontShow = true)]
                public PSObject[]? InputObject { get; set; }
            }
            """));
        var types = new Dictionary<string, string>();
        XDocument maml = MamlWriter.Build(commands, "https://example.test/", types);
        XElement change = maml.Descendants(Command + "command").Single(node => node.Element(Command + "details")!.Element(Command + "name")!.Value == "Set-Thing");
        string page = MarkdownWriter.Build(commands, "https://example.test/", "Sample", types).Single(entry => entry.Name == "Set-Thing.md").Text;
        foreach (string text in new[] { "Use New-Part", "directly to -Name", "-ProgressAction SilentlyContinue", "-WhatIf", "about_Community.Zabbix_Pipeline" })
        {
            Assert.Contains(text, change.Value, StringComparison.Ordinal);
            Assert.Contains(text, page, StringComparison.Ordinal);
        }
        Assert.Contains("-ProgressAction SilentlyContinue", change.Element(Maml + "alertSet")!.Value, StringComparison.Ordinal);
        Assert.Contains("## NOTES", page, StringComparison.Ordinal);
        Assert.Contains("[New-Part](New-Part.md)", page, StringComparison.Ordinal);
        Assert.Contains("| Pipeline input | False |", page, StringComparison.Ordinal);
        Assert.Contains("A part for the -Part of Set-Thing.", maml.Descendants(Command + "returnValue").First().Value, StringComparison.Ordinal);
    }

    [Fact]
    public void The_related_links_name_the_modules_other_commands_on_the_same_noun()
    {
        // Get-Help's RELATED LINKS and the page's lead from a command to the ones that read, create, change or delete
        // the same object, after the online page (the first link is what -Online opens) and before the concept topic.
        IReadOnlyList<CmdletDoc> cmdlets = SampleWithHelpScript();

        XElement get = MamlWriter.Build(cmdlets, "https://example.test/reference/Sample/", new Dictionary<string, string>()).Descendants(Command + "command")
            .Single(command => command.Element(Command + "details")!.Element(Command + "name")!.Value == "Get-SmpWidget");
        Assert.Equal(["Online Version:", "Remove-SmpWidget", "about_Community.Zabbix"], get.Descendants(Maml + "linkText").Select(link => link.Value));

        string page = MarkdownWriter.Build(cmdlets, "https://example.test/reference/Sample/", "Sample", new Dictionary<string, string>()).Single(p => p.Name == "Remove-SmpWidget.md").Text;
        Assert.Contains("- [Get-SmpWidget](Get-SmpWidget.md)\n- `Get-Help about_Community.Zabbix`", page.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_whose_examples_need_nothing_has_no_setup_entry()
    {
        CmdletDoc get = SampleWithHelpScript().Single(c => c.Name == "Get-SmpWidget");

        Assert.False(get.Setup!.HasPrerequisites);
        Assert.All(
            MamlWriter.Build([get], "https://example.test/reference/Sample/", new Dictionary<string, string>()).Descendants(Command + "example"),
            entry => Assert.StartsWith("Example ", entry.Element(Maml + "title")!.Value.Trim('-', ' '), StringComparison.Ordinal));
    }

    [Fact]
    public void A_dynamic_parameter_is_in_the_help_with_the_parameter_that_adds_it()
    {
        // The engine lists a dynamic parameter only on a command line that meets its condition, so Get-Help and the
        // reference page are where a reader finds it: its type from typeof(...), its description from the summary of
        // the member of its name, the parameter its condition reads as the one that adds it, and its place in the
        // syntax line right after that one.
        CmdletDoc remove = SampleWithHelpScript().Single(c => c.Name == "Remove-SmpWidget");

        ParameterDoc throttle = Assert.Single(remove.Parameters, p => p.IsDynamic);
        Assert.Equal("ThrottleLimit", throttle.Name);
        Assert.Equal("int", throttle.DisplayType);
        Assert.Equal(["BatchSize"], throttle.AddedBy);
        Assert.Equal("The most calls in flight at once. This is a dynamic parameter: the command has it only when -BatchSize is given on the command line.", throttle.HelpText);
        Assert.Empty(remove.DynamicParameterProblems());
        Assert.Equal(["InputObject", "Force", "BatchSize", "ThrottleLimit"], remove.In(remove.ParameterSets()[0]).Select(member => member.Parameter.Name));

        XDocument maml = MamlWriter.Build([remove], "https://example.test/reference/Sample/", new Dictionary<string, string>());
        XElement documented = Assert.Single(maml.Descendants(Command + "parameters").Elements(Command + "parameter"), p => p.Element(Maml + "name")!.Value == "ThrottleLimit");
        Assert.Equal("false", documented.Attribute("required")!.Value);
        Assert.Equal("named", documented.Attribute("position")!.Value);
        Assert.Contains("only when -BatchSize is given", documented.Element(Maml + "description")!.Value, StringComparison.Ordinal);
        Assert.Contains(maml.Descendants(Command + "syntaxItem").Elements(Command + "parameter"), p => p.Element(Maml + "name")!.Value == "ThrottleLimit");

        string page = MarkdownWriter.Build([remove], "https://example.test/reference/Sample/", "Sample", new Dictionary<string, string>()).Single(p => p.Name == "Remove-SmpWidget.md").Text;
        Assert.Contains("   [-BatchSize <int>]\n   [-ThrottleLimit <int>]", page.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("| Dynamic | True (with `-BatchSize`) |", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mandatory_dynamic_parameter_is_optional_in_the_syntax_since_only_its_trigger_adds_it()
    {
        // As -BufferPath is, which Start-ZbxActiveAgent has only with a -BufferMode that keeps a file.
        IReadOnlyList<CmdletDoc> cmdlets = Read("""
            [Cmdlet(VerbsLifecycle.Start, "Thing")]
            public sealed class StartThingCommand : PSCmdlet, IDynamicParameters
            {
                /// <summary>How the thing keeps what it can't send.</summary>
                [Parameter]
                public string? Mode { get; set; }

                /// <summary>The file it keeps.</summary>
                private string? StorePath => DynamicValue("StorePath") as string;

                public object? GetDynamicParameters()
                {
                    var dynamic = new RuntimeDefinedParameterDictionary();
                    if (Mode is "Disk") dynamic.Add("StorePath", DynamicParameter("StorePath", typeof(string), mandatory: true));
                    return dynamic;
                }
            }
            """);

        CmdletDoc start = Assert.Single(cmdlets);
        ParameterDoc path = Assert.Single(start.Parameters, p => p.IsDynamic);
        Assert.Contains(path.Uses, use => use.Mandatory);
        Assert.False(Assert.Single(start.In(start.ParameterSets()[0]), member => member.Parameter.IsDynamic).Use.Mandatory);
    }

    [Fact]
    public void A_dynamic_parameter_the_help_cannot_describe_is_a_build_error()
    {
        // No member of the parameter's name to take the description from, and a condition that reads no parameter of the
        // command: the build names both rather than write a parameter without a description or without its condition.
        CmdletDoc cmdlet = Read("""
            [Cmdlet(VerbsCommon.Set, "Thing")]
            public sealed class SetThingCommand : PSCmdlet, IDynamicParameters
            {
                /// <summary>The thing's name.</summary>
                [Parameter]
                public string? Name { get; set; }

                public object? GetDynamicParameters()
                {
                    var dynamic = new RuntimeDefinedParameterDictionary();
                    if (Environment.ProcessorCount > 1) dynamic.Add("Parallel", DynamicParameter("Parallel", typeof(SwitchParameter)));
                    return dynamic;
                }
            }
            """).Single();

        Assert.Equal(
            [
                "Set-Thing -Parallel: a dynamic parameter is described by the <summary> of the member named Parallel in the class that adds it, and there is none.",
                "Set-Thing -Parallel: the condition that adds the dynamic parameter reads no parameter of the command, so its help cannot say when it exists.",
            ],
            cmdlet.DynamicParameterProblems());
    }

    [Fact]
    public void The_reference_index_lists_every_command_under_a_task_and_from_A_to_Z()
    {
        List<string> errors = [];
        IReadOnlyList<CommandGroup> groups = CommandGroups.Read("""
            { "groups": [
              { "title": "Read widgets", "summary": "Find the widgets of a store.", "nouns": ["SmpWidget"] },
              { "title": "Remove widgets", "summary": "Delete widgets.", "commands": ["Remove-SmpWidget"] } ] }
            """, errors);
        IReadOnlyList<CmdletDoc> cmdlets = CommandGroups.Assign(SampleWithHelpScript(), groups, errors);

        Assert.Empty(errors);
        // A command named in a group wins over its noun's group.
        Assert.Equal(["Read widgets", "Remove widgets"], cmdlets.Select(cmdlet => cmdlet.Group));
        string index = MarkdownWriter.Build(cmdlets, new MarkdownWriter.Options("https://example.test/reference/Sample/", "Sample", new Dictionary<string, string>()) { Groups = groups })
            .Single(p => p.Name == "README.md").Text;
        int byTask = index.IndexOf("## Commands by task", StringComparison.Ordinal);
        int read = index.IndexOf("### Read widgets", StringComparison.Ordinal);
        int remove = index.IndexOf("### Remove widgets", StringComparison.Ordinal);
        int alphabetical = index.IndexOf("## Commands from A to Z", StringComparison.Ordinal);
        Assert.True(byTask >= 0 && byTask < read && read < remove && remove < alphabetical, index);
        Assert.Contains("Find the widgets of a store.", index, StringComparison.Ordinal);
        Assert.Contains("[Get-SmpWidget](Get-SmpWidget.md)", index[read..remove], StringComparison.Ordinal);
        Assert.Contains("[Remove-SmpWidget](Remove-SmpWidget.md)", index[remove..alphabetical], StringComparison.Ordinal);
        Assert.Contains("[Remove-SmpWidget](Remove-SmpWidget.md)", index[alphabetical..], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "groups": [ { "title": "Read widgets", "summary": "Find widgets.", "commands": ["Get-SmpWidget"] } ] }""", "Remove-SmpWidget is in no group")]
    [InlineData("""{ "groups": [ { "title": "Widgets", "summary": "All of them.", "nouns": ["SmpWidget", "SmpGadget"] } ] }""", "names the noun SmpGadget, which no command of this module has")]
    [InlineData("""{ "groups": [ { "title": "Widgets", "summary": "All of them.", "nouns": ["SmpWidget"], "commands": ["Get-SmpGadget"] } ] }""", "names Get-SmpGadget, which is not a command of this module")]
    [InlineData("""{ "groups": [ { "title": "A", "summary": "One.", "nouns": ["SmpWidget"] }, { "title": "B", "summary": "Two.", "nouns": ["SmpWidget"] } ] }""", "the noun SmpWidget is in two groups")]
    [InlineData("""{ "groups": [ { "title": "Widgets", "nouns": ["SmpWidget"] } ] }""", "a group needs a title and a summary")]
    [InlineData("""{ "sections": [] }""", "not a { \"groups\"")]
    public void A_command_without_a_group_or_a_group_entry_without_a_command_is_a_build_error(string json, string reason)
    {
        // A new command reaches the index only under a task, so a command no group lists fails the help build, and so
        // does a group that names what the module no longer has.
        List<string> errors = [];

        CommandGroups.Assign(SampleWithHelpScript(), CommandGroups.Read(json, errors), errors);

        Assert.Contains(errors, error => error.Contains(reason, StringComparison.Ordinal));
    }

    [Fact]
    public void The_generated_examples_are_written_for_the_live_run_each_marked_shown_or_replaced_by_a_help_script()
    {
        // tools/Test-ZbxHelpExamples.ps1 runs every shown generated example and uses a replaced one only to set up the
        // object a shown one works on.
        IReadOnlyList<CmdletDoc> generated = CommandSourceParser.Cmdlets([CommandSourceParser.Parse(File.ReadAllText(Path.Combine(SampleDirectory, "SampleCommands.cs.txt")))], []);

        using JsonDocument written = JsonDocument.Parse(GeneratedExamples.Build(generated, new HashSet<string>(["Get-SmpWidget"], StringComparer.OrdinalIgnoreCase)));

        JsonElement[] entries = [.. written.RootElement.EnumerateArray()];
        Assert.Equal(2, entries.Length);
        Assert.All(entries, entry => Assert.Equal("Get-SmpWidget", entry.GetProperty("Cmdlet").GetString()));
        Assert.Equal("Get-SmpWidget -Name 'gear & sprocket'", entries[0].GetProperty("Code").GetString());
        Assert.Equal("Count the widgets of a pipeline", entries[1].GetProperty("Title").GetString());
        Assert.All(entries, entry => Assert.False(entry.GetProperty("Shown").GetBoolean()));
        Assert.True(JsonElement.Parse(GeneratedExamples.Build(generated, new HashSet<string>()))[0].GetProperty("Shown").GetBoolean());
    }

    [Theory]
    [InlineData("<#\n.EXAMPLE\nGet-Thing\n#>\n#region A\nGet-Thing\n#endregion", ".EXAMPLE is not read")]
    [InlineData("<#\n.SYNOPSIS\nOne.\n.SYNOPSIS\nTwo.\n#>\n#region A\nGet-Thing\n#endregion", ".SYNOPSIS is given twice")]
    [InlineData("<#\n.DESCRIPTION\n#>\n#region A\nGet-Thing\n#endregion", ".DESCRIPTION is empty")]
    [InlineData("<#\n.SYNOPSIS\nOne.\n#region A\nGet-Thing\n#endregion", "the help block is never closed")]
    [InlineData("<#\nloose text\n.SYNOPSIS\nOne.\n#>\n#region A\nGet-Thing\n#endregion", "text outside a .SYNOPSIS or .DESCRIPTION section")]
    [InlineData("#region A\n# only a remark\n#endregion", "the region 'A' has no code")]
    public void A_malformed_help_script_is_refused_with_the_reason(string script, string reason)
    {
        List<string> errors = [];

        HelpScriptParser.Parse(script, errors);

        Assert.Contains(errors, error => error.Contains(reason, StringComparison.Ordinal));
    }

    // The sample commands, Remove-SmpWidget with its help script applied as the help build applies it.
    private static IReadOnlyList<CmdletDoc> SampleWithHelpScript()
    {
        List<string> errors = [];
        HelpScript script = HelpScriptParser.Parse(File.ReadAllText(Path.Combine(SampleDirectory, "Remove-SmpWidget.ps1")), errors);
        Assert.Empty(errors);
        IReadOnlyList<CmdletDoc> cmdlets = [.. CommandSourceParser.Cmdlets([CommandSourceParser.Parse(File.ReadAllText(Path.Combine(SampleDirectory, "SampleCommands.cs.txt")))], [])
            .Select(cmdlet => cmdlet.Name == "Remove-SmpWidget" ? cmdlet.With(script) : cmdlet)];
        return ExampleSetups.Apply(cmdlets, new Dictionary<string, HelpScript>(StringComparer.OrdinalIgnoreCase) { ["Remove-SmpWidget"] = script }, ExampleObjects.None, ExampleSamples.None);
    }

    private static IReadOnlyList<CmdletDoc> Read(string source)
        => CommandSourceParser.Cmdlets([CommandSourceParser.Parse("using System.Management.Automation;\n" + source)], []);
}
