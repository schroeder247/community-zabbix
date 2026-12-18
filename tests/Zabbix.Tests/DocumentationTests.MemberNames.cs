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

    // Words a guide spells like an SDK name that aren't one: the PowerShell modules' error ids, `ZabbixApi.Validation`.
    private static readonly string[] s_notTypeNames = ["ZabbixApi"];

    [Fact]
    public void Every_SDK_name_a_guide_puts_in_backticks_is_in_the_public_API()
    {
        string root = Repository.Root;
        HashSet<string> names = [.. Directory.EnumerateFiles(Path.Combine(root, "src"), "PublicAPI.*.txt", SearchOption.AllDirectories)
            .SelectMany(file => Identifier().Matches(File.ReadAllText(file)).Select(match => match.Value))];

        List<string> unknown = [];
        foreach (string guide in new[] { "sdk", "start", "reference", "wiki" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, "docs", folder), "*.md")))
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
