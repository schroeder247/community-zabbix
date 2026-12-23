// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The entries of a command's examples in the MAML help: the numbered examples, and around them the two entries that
/// make the examples reproducible from <c>Get-Help -Examples</c>, what to run first and how to clean up.
/// </summary>
internal static partial class HelpExampleEntries
{
    /// <summary>The entry ahead of the examples: what they need.</summary>
    public const string Setup = "Before you run the examples";

    /// <summary>The entry after the examples: how to remove what they and the setup made.</summary>
    public const string CleanUp = "Clean up";

    // "-------------------------- Example 1: Get a host by name --------------------------" -> "Get a host by name".
    [GeneratedRegex(@"Example \d+: (.*?) -+$")]
    private static partial Regex Numbered();

    /// <summary>Whether the entry titled <paramref name="title"/> is a numbered example.</summary>
    public static bool IsExample(string title) => Numbered().IsMatch(title);

    /// <summary>A numbered example's own title, without its number and its rule; empty for another entry.</summary>
    public static string ExampleTitle(string title) => Numbered().Match(title).Groups[1].Value;

    /// <summary>An entry's title without its rule.</summary>
    public static string Heading(string title) => title.Trim('-', ' ');
}
