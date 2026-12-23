// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Reflection;

/// <summary>
/// What an application ran on, as tools/Test-ZbxPackages.ps1 reads it: a line per Community.Zabbix and Microsoft.Extensions
/// assembly it loaded, with the package version the assembly was built from and whether it came from the application's
/// folder or from a shared framework. A check that fails, or a Community.Zabbix assembly at another version than the one
/// packed, fails the run.
/// </summary>
internal static class Graph
{
    private static int s_failed;

    public static void Check(bool passed, string what)
    {
        Console.WriteLine($"{(passed ? "ok" : "FAILED")}: {what}");
        if (!passed) s_failed++;
    }

    public static int Report(string packed)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name is string name
                && (name.StartsWith("Community.Zabbix.", StringComparison.Ordinal) || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)))
            .OrderBy(assembly => assembly.GetName().Name, StringComparer.Ordinal))
        {
            string name = assembly.GetName().Name!;
            // The informational version is the package version and the commit, 10.0.0+abc123.
            string version = (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];
            string origin = assembly.Location.StartsWith(AppContext.BaseDirectory, StringComparison.Ordinal) ? "app" : "runtime";
            Console.WriteLine($"loaded {name} {version} {origin}");
            if (name.StartsWith("Community.Zabbix.", StringComparison.Ordinal))
                Check(version == packed && origin == "app", $"{name} is the packed {packed}, from the application's folder");
        }

        Console.WriteLine(s_failed == 0 ? "package smoke: ok" : $"package smoke: {s_failed} failed");
        return s_failed == 0 ? 0 : 1;
    }
}
