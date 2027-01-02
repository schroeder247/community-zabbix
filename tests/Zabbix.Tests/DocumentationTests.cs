// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Community.Zabbix.Tests;

/// <summary>
/// What a reader copies from the documents stays true: every C# sample compiles as the reader's project compiles it
/// (<see cref="DocumentSamples"/> has the rules, which docs/sdk/README.md states to the reader), as the Azure SDK's
/// documentation guidelines ask of snippets; every member a guide names with its type is on the type
/// (<see cref="DocumentMembers"/>); and every link to another document and its heading resolves, so a renamed page or
/// heading fails here rather than in front of a reader.
/// </summary>
/// <remarks>Compiling allocates, so these run in the probes' collection, as the trademark rule's do.</remarks>
[Collection(nameof(ChannelsProbeTests))]
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed partial class DocumentationTests
{
    private const string RepositoryUrl = "https://github.com/schroeder247/community-zabbix/";

    // What a reader's project can reference: the assemblies the test process runs on, less the test's own, and the
    // packages a sample names that no test uses, which the project file downloads for this (DocumentSamplePackages:
    // the package folder, the version, the packages' names, and their folders' names, which NuGet writes in lower case).
    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_references = new(() =>
    {
        string[] packages = typeof(DocumentationTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "DocumentSamplePackages").Value!.Split('|');
        return
        [
            .. MetadataReferences.Platform(path => !Path.GetFileName(path).StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(path).Contains("Zabbix.Tests", StringComparison.Ordinal)),
            .. packages[2].Split(';').Zip(packages[3].Split(';'), (package, folder) => MetadataReferences.Shared(
                Path.Combine(packages[0], folder, packages[1], "lib", "net10.0", package + ".dll"))),
        ];
    });

    /// <summary>What a reader follows: the pages with samples to copy, and the samples' own pages.</summary>
    private static IEnumerable<string> ReaderPages()
    {
        string root = Repository.Root;
        IEnumerable<string> pages = [Path.Combine(root, "README.md"), Path.Combine(root, "index.md"), Path.Combine(root, "samples", "README.md")];
        return pages
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "start"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "sdk"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "guides"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "powershell"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "reference"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "wiki"), "*.md"))
            .Concat(Directory.EnumerateDirectories(Path.Combine(root, "src")).Select(project => Path.Combine(project, "README.md")).Where(File.Exists))
            .Concat(Directory.EnumerateDirectories(Path.Combine(root, "samples")).Select(sample => Path.Combine(sample, "README.md")).Where(File.Exists));
    }

    /// <summary>Every page a link can break in: the reader's, and the design records and the top-level files.</summary>
    private static IEnumerable<string> AllPages()
    {
        string root = Repository.Root;
        return ReaderPages()
            .Concat(Directory.EnumerateFiles(root, "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "design"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "adr"), "*.md"))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs", "specs"), "*.md"))
            .Distinct(StringComparer.Ordinal);
    }

    [Fact]
    public void Every_csharp_sample_in_the_documents_compiles()
    {
        List<string> problems = [];
        int samples = 0, programs = 0, solutions = 0;
        foreach (string page in ReaderPages())
        {
            IReadOnlyList<DocumentSample> read = DocumentSamples.Read(page, File.ReadAllText(page));
            samples += read.Count;
            programs += read.Count(sample => DocumentSamples.IsProgram(sample, TestContext.Current.CancellationToken));
            solutions += read.Count(sample => sample.IsSolution);
            foreach (string problem in DocumentSamples.Problems(read, s_references.Value, TestContext.Current.CancellationToken))
                problems.Add($"{Path.GetRelativePath(Repository.Root, page)}:{problem}");
        }

        Assert.True(samples > 200, $"found only {samples} samples: the fence pattern no longer matches the documents");
        Assert.True(programs > 100, $"found only {programs} whole programs among the samples: the test no longer tells a program from a fragment");
        Assert.True(solutions > 20, $"found only {solutions} solution samples: the test no longer finds the exercises' solutions");
        DesignConformanceTests.AssertNone(problems);
    }

    /// <summary>
    /// A sample is read before it is run, so each one, on a page or in an API's documentation comment, is laid out as
    /// Microsoft's C# conventions have it (<see cref="DocumentFormat"/>).
    /// </summary>
    [Fact]
    public void Every_csharp_sample_is_laid_out_by_the_C_sharp_conventions()
    {
        List<string> problems = [];
        foreach (string page in AllPages())
        {
            string text = File.ReadAllText(page);
            foreach (Match sample in AnyCSharpFence().Matches(text))
            {
                int line = text.AsSpan(0, sample.Groups["code"].Index).Count('\n') + 1;
                string indent = sample.Groups["indent"].Value;
                string code = string.Join('\n', sample.Groups["code"].Value.Split('\n').Select(content => content.StartsWith(indent, StringComparison.Ordinal) ? content[indent.Length..] : content));
                problems.AddRange(DocumentFormat.Problems(code, line, TestContext.Current.CancellationToken).Select(problem => $"{Path.GetRelativePath(Repository.Root, page)}:{problem}"));
            }
        }

        // A page sends its reader to the whole programs, which are laid out as its samples are.
        string[] programs = [.. Directory.EnumerateFiles(Path.Combine(Repository.Root, "samples"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(Repository.Root, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))];
        Assert.True(programs.Length > 50, $"found only {programs.Length} files of programs: the test no longer reads them");
        foreach (string program in programs)
            problems.AddRange(DocumentFormat.Problems(File.ReadAllText(program), 1, TestContext.Current.CancellationToken).Select(problem => $"{Path.GetRelativePath(Repository.Root, program)}:{problem}"));

        // The documentation files hold the generated calls' examples too, which no source file has.
        int examples = 0;
        foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory, "Community.Zabbix.*.xml"))
        {
            foreach (XElement sample in XDocument.Load(file, LoadOptions.PreserveWhitespace).Descendants("code").Where(code => (string?)code.Attribute("language") == "csharp"))
            {
                examples++;
                string member = (string?)sample.Ancestors("member").First().Attribute("name") ?? file;
                string[] lines = sample.Value.Trim('\n').Split('\n');
                int indent = lines.Where(line => !string.IsNullOrWhiteSpace(line)).Min(line => line.Length - line.TrimStart().Length);
                string code = string.Join('\n', lines.Select(line => line.Length > indent ? line[indent..].TrimEnd() : string.Empty));
                problems.AddRange(DocumentFormat.Problems(code, 1, TestContext.Current.CancellationToken).Select(problem => $"{member}, line {problem}"));
            }
        }

        Assert.True(examples > 500, $"found only {examples} examples in the documentation files: the test no longer reads them");
        DesignConformanceTests.AssertNone(problems);
    }

    [Theory]
    [InlineData("int a = 1; int b = 2;", "shares its line")]
    [InlineData("if (ready) return;", "what a statement runs")]
    [InlineData("foreach (int x in a\n    .Where(x => x > 1))\n    Use(x);", "without braces")]
    [InlineData("zabbix.Configure(o => { o.A = 1; });", "a brace shares")]
    [InlineData("var x = new Options { A = 1, B = 2, C = 3 };", "a brace shares")]
    [InlineData("class C { int A; }", "a brace shares")]
    [InlineData("var hosts = zabbix.Hosts.Where(h => h.A).Take(1)\n    .ToList();", "some of a chain's calls")]
    [InlineData("Send(1, 2,\n    3);", "some of a list's arguments")]
    [InlineData("Send(aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb);", "more than 100")]
    public void The_layout_check_finds_what_the_conventions_refuse(string code, string problem)
        => Assert.Contains(DocumentFormat.Problems(code, 1, TestContext.Current.CancellationToken), found => found.Contains(problem, StringComparison.Ordinal));

    [Theory]
    [InlineData("var hosts = await zabbix.Hosts\n    .Where(h => h.A)\n    .Take(1)\n    .ToListAsync();")]
    [InlineData("await using var agent = Agent.CreateBuilder(\"web-01\")\n    .AddPoll(\n        key,\n        () => 1)\n    .Build();")]
    [InlineData("await zabbix.Hosts.CreateAsync(\"web-01\", h =>\n{\n    h.A = 1;\n});")]
    [InlineData("var x = new Options { A = 1, B = 2 };\ntry\n{\n    Run();\n}\ncatch (IOException) { }")]
    [InlineData("public string Name { get; set; }")]
    public void The_layout_check_spares_what_the_conventions_write(string code)
        => Assert.Empty(DocumentFormat.Problems(code, 1, TestContext.Current.CancellationToken));

    [Fact]
    public void The_sample_check_finds_what_the_SDK_does_not_have_and_spares_what_the_application_owns()
    {
        Assert.NotEmpty(Fragment("using var wire = new ZabbixWireClient(); wire.NoSuchMethod();"));
        Assert.NotEmpty(Fragment("var missing = new ZabbixNoSuchClient();"));
        Assert.NotEmpty(Fragment("var hosts = await zabbix.Hosts.ListAsync(q => q.NoSuchOption = 1);"));
        Assert.Empty(Fragment("ZabbixHost host = await zabbix.Hosts.ByName(hostName).GetAsync(cancellationToken);"));
        Assert.Empty(Fragment("await zabbix.Hosts.DeleteAsync(hostIds, cancellationToken);"));
    }

    /// <summary>
    /// The defect this check exists for: a sample a reader pastes into a new project and can't build. A whole program lists
    /// every <c>using</c> line it needs, <c>using Community.Zabbix;</c> among them, and nothing but the SDK's implicit ones
    /// is given to it.
    /// </summary>
    [Fact]
    public void A_whole_program_compiles_as_dotnet_new_console_would_compile_it()
    {
        const string Client = """await using var zabbix = new ZabbixClient("https://zabbix.example/", token);""";
        const string Agent = """await using ZabbixPushAgent agent = ZabbixPushAgent.CreateBuilder("web-01").AddServerActive("zbx-server-01").Build();""";
        const string Host = "HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);\nbuilder.AddZabbixClient();";

        Assert.Contains(Page(Client), problem => problem.Contains("CS0246", StringComparison.Ordinal) && problem.Contains("ZabbixClient", StringComparison.Ordinal));
        Assert.Empty(Page("using Community.Zabbix;\n" + Client));
        Assert.Contains(Page(Agent), problem => problem.Contains("ZabbixPushAgent", StringComparison.Ordinal));
        Assert.Empty(Page("using Community.Zabbix;\n" + Agent));
        Assert.Contains(Page("using Community.Zabbix;\n" + Host), problem => problem.Contains("HostApplicationBuilder", StringComparison.Ordinal));
        Assert.Empty(Page("using Microsoft.Extensions.Hosting;\nusing Community.Zabbix;\n" + Host));

        // A name of the reader's own doesn't hide the using line its statement needs.
        Assert.Contains(Page("await using var zabbix = ZabbixClient.CreateBuilder().WithToken(token).Build();"), problem => problem.Contains("ZabbixClient", StringComparison.Ordinal));
        // A web application's program has the web SDK's implicit usings.
        Assert.Empty(Page("using Community.Zabbix;\nvar builder = WebApplication.CreateBuilder(args);\nbuilder.AddZabbixClient();\nbuilder.Build().MapGet(\"/\", () => \"ok\");"));
    }

    /// <summary>
    /// A fragment continues the page's first program, with its <c>using</c> lines and its variables, and what it names
    /// beyond them must be there: the name of a type from another namespace fails whatever library it is from, where the
    /// check once looked at SDK names alone.
    /// </summary>
    [Fact]
    public void A_fragment_continues_the_page_s_first_program_and_names_nothing_else_unknown()
    {
        const string First = """
            using System.Net;
            using Community.Zabbix;

            await using var wire = new ZabbixWireClient("zabbix.example");
            """;

        Assert.Empty(Page(First, """await wire.GetAgentItemAsync("web-01", "agent.ping"); _ = IPAddress.Loopback;"""));
        Assert.Contains(Page(First, "await wire.NoSuchMethodAsync();"), problem => problem.Contains("CS1061", StringComparison.Ordinal));
        Assert.Contains(Fragment("_ = IPAddress.Loopback;"), problem => problem.Contains("IPAddress", StringComparison.Ordinal));
        Assert.Contains(Fragment("Meter meter = new(\"Orders\");"), problem => problem.Contains("Meter", StringComparison.Ordinal));
        Assert.Empty(Fragment("using System.Diagnostics.Metrics;\n\nMeter meter = new(\"Orders\");"));
        Assert.Contains(Fragment("ZabbixSample<long> sample = null!; Console.WriteLine(sample.Time);"), problem => problem.Contains("Time", StringComparison.Ordinal));

        // A type an earlier sample declares is a file of the reader's project.
        Assert.Empty(Page("internal sealed record Site(string Name);", "Site site = new(\"example\"); Console.WriteLine(site.Name);"));
        Assert.NotEmpty(Fragment("Site site = new(\"example\");"));
    }

    /// <summary>
    /// A solution is what a reader who is stuck copies, so it assumes nothing of the reader's own: a block that creates
    /// its client is a whole program, a block that doesn't continues only the quickstart's program and the solution's
    /// earlier blocks, and an undeclared name fails.
    /// </summary>
    [Fact]
    public void An_exercise_s_solution_assumes_nothing_of_the_reader_s_own()
    {
        const string Page = """
            **Exercise 1.1: Try.** Do it.

            <details>
            <summary>Solution</summary>

            ```csharp
            {0}
            ```

            Then:

            ```csharp
            {1}
            ```

            </details>
            """;

        Assert.Empty(Solution("using System.Net;\n\nvar address = IPAddress.Loopback;", "Console.WriteLine(address);\nawait zabbix.Hosts.ByName(\"web-01\").GetAsync();"));
        Assert.Contains(Solution("var address = IPAddress.Loopback;", "Console.WriteLine(address);"), problem => problem.Contains("IPAddress", StringComparison.Ordinal));
        Assert.Contains(Solution("Console.WriteLine(token);", "Console.WriteLine(1);"), problem => problem.Contains("token", StringComparison.Ordinal));
        Assert.Contains(Solution("await using var zabbix = new ZabbixClient(\"https://zabbix.example/\", \"t\");", "Console.WriteLine(1);"), problem => problem.Contains("ZabbixClient", StringComparison.Ordinal));

        static IReadOnlyList<string> Solution(string first, string second)
        {
            IReadOnlyList<DocumentSample> samples = DocumentSamples.Read("page.md", Page.Replace("{0}", first, StringComparison.Ordinal).Replace("{1}", second, StringComparison.Ordinal));
            Assert.All(samples, sample => Assert.True(sample.IsSolution));
            Assert.All(samples, sample => Assert.Equal("1.1", sample.Exercise));
            return DocumentSamples.Problems(samples, s_references.Value, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>The blocks a page builds one program from compile as that program: a second <c>using</c> line in a later block doesn't.</summary>
    [Fact]
    public void Blocks_that_add_to_one_program_compile_as_that_program()
    {
        const string Page = """
            The sections up to [Run it](#run-it) each add to it, in order.

            ```csharp
            using Community.Zabbix;

            string host = "web-01";
            ```

            Add this:

            ```csharp
            {0}await using var wire = new ZabbixWireClient("zabbix.example");
            await wire.SendAsync(host, new ZabbixItemKey<long>("app.requests"), 42);
            ```

            ## Run it

            ```csharp
            using Community.Zabbix;

            await using var other = new ZabbixWireClient("zabbix.example");
            ```
            """;

        Assert.Empty(Problems(""));
        Assert.StartsWith("12: CS1529", Assert.Single(Problems("using Community.Zabbix;\n")), StringComparison.Ordinal);

        static IReadOnlyList<string> Problems(string added)
            => DocumentSamples.Problems(DocumentSamples.Read("page.md", Page.Replace("{0}", added, StringComparison.Ordinal)), s_references.Value, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// The requests, parameters, filters and searches are in <c>Community.Zabbix.Requests</c> (ADR 0021): a call that
    /// reaches one through a lambda or a target-typed <c>new</c> compiles with <c>using Community.Zabbix;</c> alone, and
    /// only code that names one needs the second <c>using</c>.
    /// </summary>
    [Fact]
    public void A_call_through_a_lambda_or_a_target_typed_new_needs_no_using_for_the_requests()
    {
        const string Calls = """
            using System.Net;

            var hosts = await zabbix.Hosts.ListAsync(q =>
            {
                q.Filter.Status = [ZabbixHostStatus.Enabled];
                q.Search.VisibleName = "web";
                q.Output = [ZabbixHostFields.HostId];
            });
            ZabbixHostGroupId linux = await zabbix.HostGroups.CreateAsync("Linux servers");
            ZabbixHostId id = await zabbix.Hosts.CreateAsync("web-02", [linux], h =>
            {
                h.Interfaces = [ZabbixInterface.Agent(IPAddress.Parse("10.0.0.2")), new() { Type = ZabbixInterfaceType.Snmp, IP = "10.0.0.2" }];
                h.Tags = [("env", "prod")];
            });
            await zabbix.Hosts.ByName("web-02").UpdateAsync(h => h.Status = ZabbixHostStatus.Disabled);
            """;
        const string Named = "ZabbixHostGetParameters parameters = new() { Limit = 1 };";

        Assert.Empty(Fragment(Calls));
        Assert.Contains(Fragment(Named), problem => problem.Contains("CS0246", StringComparison.Ordinal));
        Assert.Empty(Fragment("using Community.Zabbix.Requests;\n" + Named));
    }

    [Fact]
    public void Every_link_to_another_document_and_its_heading_resolves()
    {
        List<string> broken = [];
        Dictionary<string, HashSet<string>> headings = new(StringComparer.Ordinal);
        foreach (string page in AllPages())
        {
            string text = AnyFence().Replace(File.ReadAllText(page), string.Empty);
            foreach (Match link in Link().Matches(text))
            {
                if (Target(page, link.Groups["target"].Value) is not { } target) continue;
                string relative = Path.GetRelativePath(Repository.Root, page);
                if (!File.Exists(target.Path) && !Directory.Exists(target.Path))
                    broken.Add($"{relative}: {link.Groups["target"].Value}: no such file");
                else if (target.Anchor is { } anchor && target.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    && !HeadingsOf(target.Path, headings).Contains(anchor))
                    broken.Add($"{relative}: {link.Groups["target"].Value}: no such heading");
            }
        }

        DesignConformanceTests.AssertNone(broken);
    }

    [Theory]
    [InlineData("Read an agent's item", "read-an-agents-item")]
    [InlineData("`ZabbixClient` and `ZabbixWireClient`: the two clients", "zabbixclient-and-zabbixwireclient-the-two-clients")]
    [InlineData("Status, statistics, queue", "status-statistics-queue")]
    public void A_heading_s_anchor_is_the_one_GitHub_makes(string heading, string anchor)
        => Assert.Equal(anchor, Slug(heading));

    // One fragment on a page with no program of its own: it continues the quickstart's.
    private static IReadOnlyList<string> Fragment(string code) => Page(code);

    // A page whose samples are these, in order.
    private static IReadOnlyList<string> Page(params string[] samples)
        => DocumentSamples.Problems([.. samples.Select((code, index) => new DocumentSample("page.md", index * 1000, code))], s_references.Value, TestContext.Current.CancellationToken);

    private static (string Path, string? Anchor)? Target(string page, string link)
    {
        if (link.StartsWith(RepositoryUrl, StringComparison.Ordinal))
        {
            Match local = RepositoryLink().Match(link);
            if (!local.Success) return null;
            link = Path.GetRelativePath(Path.GetDirectoryName(page)!, Repository.Root).Replace('\\', '/') + "/" + local.Groups["path"].Value;
        }
        else if (link.Contains(':', StringComparison.Ordinal))
        {
            return null;     // another site, or mail
        }

        string[] parts = link.Split('#', 2);
        string path = parts[0].Length == 0 ? page : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(page)!, Uri.UnescapeDataString(parts[0])));
        return (path, parts.Length == 2 ? parts[1] : null);
    }

    private static HashSet<string> HeadingsOf(string page, Dictionary<string, HashSet<string>> known)
    {
        if (known.TryGetValue(page, out HashSet<string>? headings)) return headings;
        headings = new(StringComparer.Ordinal);
        foreach (Match heading in Heading().Matches(AnyFence().Replace(File.ReadAllText(page), string.Empty)))
        {
            string slug = Slug(heading.Groups["text"].Value);
            string unique = slug;
            for (int repeat = 1; !headings.Add(unique); repeat++) unique = $"{slug}-{repeat}";
        }

        known[page] = headings;
        return headings;
    }

    // GitHub's: lower case, punctuation gone, each space a hyphen. A link in a heading counts as its text.
    private static string Slug(string heading)
    {
        var slug = new StringBuilder();
        foreach (char character in LinkText().Replace(heading.Trim(), "${text}"))
        {
            if (char.IsLetterOrDigit(character) || character is '-' or '_') slug.Append(char.ToLowerInvariant(character));
            else if (character == ' ') slug.Append('-');
        }

        return slug.ToString();
    }

    [GeneratedRegex(@"^[ \t]*```.*?^[ \t]*```[ \t]*$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex AnyFence();

    [GeneratedRegex(@"^(?<indent>[ ]*)```csharp\r?\n(?<code>.*?)^[ ]*```", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex AnyCSharpFence();

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\[(?<text>[^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkText();

    [GeneratedRegex(@"^#{1,6} +(?<text>.+?) *$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^https://github\.com/schroeder247/community-zabbix/(?:blob|tree)/main/(?<path>.+)$")]
    private static partial Regex RepositoryLink();
}
