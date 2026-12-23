// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.RegularExpressions;

namespace Community.Zabbix.Tests;

/// <summary>
/// The libraries use the BCL's own forms where C# 13 and .NET 9 gave one (the <c>lock</c> statement's reference, and the
/// .NET 9 libraries' notes): a <c>lock</c> takes a <see cref="Lock"/>, which the statement enters through its scope and
/// which no other code can take by accident, never a list or a local that happens to be shared; and a constant reply is
/// a UTF-8 literal (<c>"…"u8</c>), encoded by the compiler, not by <c>Encoding.UTF8.GetBytes</c> at run time.
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void Every_lock_in_the_libraries_takes_a_lock_object()
    {
        string[] files = [.. LibrarySources()];
        string all = string.Join('\n', files.Select(File.ReadAllText));
        List<string> offenders = [];
        foreach (string file in files)
        {
            foreach ((string line, int number) in File.ReadLines(file).Select((line, index) => (line, index + 1)).Where(pair => !pair.line.TrimStart().StartsWith("//", StringComparison.Ordinal)))
            {
                foreach (Match locked in LockStatement().Matches(line))
                {
                    string name = locked.Groups["target"].Value.Split('.')[^1];
                    if (!Regex.IsMatch(all, $@"\bLock\s+{Regex.Escape(name)}\b", RegexOptions.None, TimeSpan.FromSeconds(5)))
                        offenders.Add($"{Path.GetRelativePath(Repository.Root, file)}:{number}: lock ({locked.Groups["target"].Value}) takes no Lock");
                }
            }
        }

        AssertNone(offenders);
    }

    [Fact]
    public void No_library_encodes_a_literal_at_run_time()
        => AssertNone(LibrarySources()
            .SelectMany(file => EncodedLiteral().Matches(File.ReadAllText(file)).Select(found => $"{Path.GetRelativePath(Repository.Root, file)}: {found.Value.Split('\n')[0]}")));

    // The libraries' own sources: not the generator, which targets netstandard2.0 and has no Lock, and not build output.
    private static IEnumerable<string> LibrarySources()
        => Directory.EnumerateFiles(Path.Combine(Repository.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}Zabbix.Generator{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [GeneratedRegex(@"(?<![\w.])lock \((?<target>[\w.]+)\)")]
    private static partial Regex LockStatement();

    [GeneratedRegex(@"Encoding\.UTF8\.GetBytes\(\s*(?:""""""[\s\S]*?""""""|""(?:[^""\\\n]|\\.)*"")\s*\)")]
    private static partial Regex EncodedLiteral();
}
