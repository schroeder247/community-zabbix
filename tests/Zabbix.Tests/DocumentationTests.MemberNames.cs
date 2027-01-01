// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

public sealed partial class DocumentationTests
{
    // Names the SDK had and removed: a guide that still names one sends a reader to a member that isn't there.
    private static readonly string[] s_removedNames = ["UseSocketTransport", "TryCreate"];

    // Words a guide spells like an SDK name that aren't one: the PowerShell modules' error ids, `ZabbixApi.Validation`, and the
    // project property that names the server's version.
    private static readonly string[] s_notTypeNames = ["ZabbixApi", "ZabbixServerVersion"];

    [Fact]
    public void Every_SDK_name_a_guide_puts_in_backticks_is_in_the_public_API()
    {
        string root = Repository.Root;
        HashSet<string> names = [.. Directory.EnumerateFiles(Path.Combine(root, "src"), "PublicAPI.*.txt", SearchOption.AllDirectories)
            .SelectMany(file => Identifier().Matches(File.ReadAllText(file)).Select(match => match.Value))];

        List<string> unknown = [];
        foreach (string guide in new[] { "sdk", "guides", "start", "reference", "wiki" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, "docs", folder), "*.md")))
        {
            string prose = Fence().Replace(File.ReadAllText(guide), string.Empty);
            foreach (Match code in InlineCode().Matches(prose))
            {
                Match name = LeadingName().Match(code.Groups[1].Value);
                if (!name.Success) continue;
                string first = name.Groups[1].Value;
                bool sdk = (first.StartsWith("Zabbix", StringComparison.Ordinal) || first.StartsWith("IZabbix", StringComparison.Ordinal)) && !s_notTypeNames.Contains(first);
                if ((sdk && !names.Contains(first)) || s_removedNames.Contains(first))
                    unknown.Add($"{Path.GetFileName(guide)}: `{code.Groups[1].Value}`");
            }
        }

        Assert.Empty(unknown);
    }

    // Names a guide writes like a type and its member that are neither: a telemetry pipeline's name, `{component}.{role}`.
    private static readonly string[] s_notMembers = ["ZabbixWireClient.Request", "ZabbixActiveAgent.Config", "ZabbixActiveProxy.Upload"];

    /// <summary>
    /// Two wrong member names reached readers in tables, <c>Time</c> for <c>Clock</c> and <c>Stored</c> for
    /// <c>Timestamp</c>, where the check above saw only that the type was there. A member named with its type, and a
    /// member in the first cell of a Member or Option table whose introduction names the type, is looked up on the type.
    /// </summary>
    [Fact]
    public void Every_member_a_guide_names_with_its_type_is_on_the_type()
    {
        List<string> unknown = [];
        foreach (string guide in new[] { "sdk", "guides", "start", "reference", "wiki" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Repository.Root, "docs", folder), "*.md")))
        {
            unknown.AddRange(DocumentMembers.Unknown(File.ReadAllText(guide), s_references.Value)
                .Where(name => !s_notMembers.Contains(name))
                .Select(name => $"{Path.GetFileName(guide)}: `{name}`"));
        }

        DesignConformanceTests.AssertNone(unknown);
    }

    [Fact]
    public void The_member_check_finds_a_member_the_type_does_not_have()
    {
        const string Table = """
            Every read and watch yields a `ZabbixValue`, with these members:

            | Member | What it holds |
            | --- | --- |
            | `HostName` | The host's technical name. |
            | `{0}` | A `DateTimeOffset`. |

            """;

        Assert.Empty(Members("A `ZabbixValue.Clock`, a `ZabbixStoreEntry<T>.Timestamp`, a `ZabbixPushAgent.Status.Held` and `ZabbixClient.CreateBuilder().WithToken(token)`."));
        Assert.Equal(["ZabbixValue.Time"], Members("A `ZabbixValue.Time`."));
        Assert.Equal(["ZabbixStoreEntry<T>.Stored"], Members("A `ZabbixStoreEntry<T>.Stored`."));
        Assert.Equal(["ZabbixPushAgent.Status.Hold"], Members("A `ZabbixPushAgent.Status.Hold`."));
        Assert.Empty(Members("The application's own `Orders.Count`, which is no type of the libraries."));
        Assert.Empty(Members(Table.Replace("{0}", "Clock", StringComparison.Ordinal)));
        Assert.Single(Members(Table.Replace("{0}", "Time", StringComparison.Ordinal)), name => name.StartsWith("Time ", StringComparison.Ordinal));

        static IReadOnlyList<string> Members(string text) => DocumentMembers.Unknown(text, s_references.Value);
    }

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"^```.*?^```", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Fence();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex InlineCode();

    // A name as code writes it: an identifier, then perhaps type arguments, a call's arguments, or a member.
    [GeneratedRegex(@"^([A-Z][A-Za-z0-9]*)(?:<[^>]*>)?(?:\(.*\))?(?:\..*)?$")]
    private static partial Regex LeadingName();
}
