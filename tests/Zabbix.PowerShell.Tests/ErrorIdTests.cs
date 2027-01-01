// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// Every error id the modules write is in one of their about topics: a script branches on
/// <c>FullyQualifiedErrorId</c>, so a reader has to be able to look each one up with <c>Get-Help</c>.
/// </summary>
// Reads only the repository: the same on every system, so CI runs it once, on Linux (docs/TESTING.md, "Traits").
[Trait("Scope", "Repository")]
public sealed partial class ErrorIdTests
{
    // Where an id is written: the first argument of a ZabbixParameterException (in the generator, inside a string), the
    // argument before an ErrorRecord's category (one id, or a choice of two), and the constants and the typed failure
    // that ZabbixErrors reads an id from.
    [GeneratedRegex("""ZabbixParameterException\(\s*\\?"(?<id>Zabbix[A-Za-z]+)|"(?<id>Zabbix[A-Za-z]+)"\s*(?::\s*"(?<id>Zabbix[A-Za-z]+)"\s*)?,\s*(?:ErrorCategory\.|CategoryOf\(|category\b)|const string (?:ErrorId|NotFound) = "(?<id>Zabbix[A-Za-z]+)|ErrorType => "(?<id>Zabbix[A-Za-z]+)""")]
    private static partial Regex WrittenId();

    [GeneratedRegex(@"\bZabbix[A-Za-z]+\b")]
    private static partial Regex Word();

    [Fact]
    public void Every_error_id_the_modules_write_is_in_an_about_topic()
    {
        string source = Path.Combine(ModuleUnderTest.RepositoryRoot, "src");
        string[] modules = [.. Directory.EnumerateDirectories(source, "Zabbix.PowerShell*")];
        string[] ids = [.. modules.Append(Path.Combine(source, "Zabbix.Generator"))
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => WrittenId().Matches(Code(path)))
            .SelectMany(match => match.Groups["id"].Captures)
            .Select(id => id.Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
        HashSet<string> documented = [.. modules.Select(module => Path.Combine(module, "en-US"))
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "about_*.help.txt"))
            .SelectMany(topic => Word().Matches(File.ReadAllText(topic)))
            .Select(word => word.Value)];
        string[] missing = [.. ids.Where(id => !documented.Contains(id))];

        Assert.True(ids.Length > 60, $"found only {ids.Length} error ids: the pattern no longer matches the sources");
        Assert.True(missing.Length == 0, $"no about topic names these error ids: {string.Join(", ", missing)}");
    }

    // A file's text without its comment lines, which name ids they do not write.
    private static string Code(string path)
        => string.Join('\n', File.ReadLines(path).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
}
