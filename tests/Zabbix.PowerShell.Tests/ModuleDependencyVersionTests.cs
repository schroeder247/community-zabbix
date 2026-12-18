// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The libraries' packages declare the lowest release that works, and the modules, which carry their dependencies in
/// their folders, ship the current release (docs/design/decisions.md, "Dependency floors move for a reason"). The root
/// <c>Directory.Packages.props</c> holds the floors; <c>src/Zabbix.PowerShell/Directory.Packages.props</c> holds the
/// modules' versions, which transitive pinning applies to what the modules take through the libraries. Every version here
/// is read from those files and from each module's <c>.deps.json</c>, the closure its build resolved, so a bump of either
/// file needs no change here: the folders follow the next build, and a floor that rises above a module's version fails
/// both the restore (NU1109) and the last test.
/// </summary>
public sealed class ModuleDependencyVersionTests
{
    private static readonly string Floors = Path.Combine(ModuleUnderTest.RepositoryRoot, "Directory.Packages.props");

    private static readonly string Pins = Path.Combine(ModuleUnderTest.RepositoryRoot, "src", "Zabbix.PowerShell", "Directory.Packages.props");

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void The_module_folder_carries_each_pinned_package_and_its_assemblies_at_the_pinned_version(string module)
    {
        ModuleUnderTest under = ModuleUnderTest.Named(module);
        Dictionary<string, string> pins = Versions(Pins);
        List<Carried> carried = [.. Closure(under).Where(package => pins.ContainsKey(package.Name))];

        // The packages every module takes through Zabbix.Sdk and Zabbix.Wire, so the comparison below is never empty.
        Assert.Contains(carried, package => package.Name == "BouncyCastle.Cryptography");
        Assert.Contains(carried, package => package.Name == "Microsoft.Extensions.Http.Resilience");
        Assert.Equal([], [.. carried.Where(package => package.Version != pins[package.Name]).Select(package => $"{package.Name} {package.Version}, pinned {pins[package.Name]}")]);
        Assert.Equal([], [.. carried.SelectMany(package => package.Assemblies)
            .Where(assembly => FileVersionInfo.GetVersionInfo(InFolder(under, assembly.File)).FileVersion != assembly.FileVersion)
            .Select(assembly => $"{assembly.File} is not file version {assembly.FileVersion}")]);
    }

    [Theory]
    [MemberData(nameof(ModuleUnderTest.Names), MemberType = typeof(ModuleUnderTest))]
    public void Every_package_the_module_carries_that_a_library_declares_a_floor_for_has_the_modules_own_version(string module)
    {
        // Without its own version a package the libraries reference would reach the module folder at the floor.
        Dictionary<string, string> floors = Versions(Floors);
        Dictionary<string, string> pins = Versions(Pins);

        Assert.Equal([], [.. Closure(ModuleUnderTest.Named(module))
            .Where(package => floors.ContainsKey(package.Name) && !pins.ContainsKey(package.Name))
            .Select(package => $"{package.Name} {package.Version}")]);
    }

    public static TheoryData<string> ModuleSideFiles =>
    [
        Path.Combine("src", "Zabbix.PowerShell", "Directory.Packages.props"),
        Path.Combine("tests", "Zabbix.PowerShell.Tests", "Directory.Packages.props"),
    ];

    [Theory]
    [MemberData(nameof(ModuleSideFiles))]
    public void Every_version_on_the_modules_side_is_at_or_above_the_libraries_floor_for_that_package(string file)
    {
        Dictionary<string, string> floors = Versions(Floors);
        // Every version the file sets, its per-target ones (an Update for one target framework) included.
        List<(string Name, string Version)> versions = [.. XDocument.Load(Path.Combine(ModuleUnderTest.RepositoryRoot, file)).Descendants("PackageVersion")
            .Select(item => ((string)(item.Attribute("Include") ?? item.Attribute("Update"))!, (string)item.Attribute("Version")!))];

        Assert.Contains(versions, version => floors.ContainsKey(version.Name));
        Assert.Equal([], [.. versions
            .Where(version => floors.TryGetValue(version.Name, out string? floor) && Release(version.Version) < Release(floor))
            .Select(version => $"{version.Name} {version.Version} is below the floor {floors[version.Name]}")]);
    }

    /// <summary>
    /// Where the module folder holds <paramref name="file"/>: beside the module assembly, or in the folder of the module's
    /// own load context (docs/adr/0028-module-load-context.md).
    /// </summary>
    private static string InFolder(ModuleUnderTest module, string file)
        => File.Exists(Path.Combine(module.BuildDirectory, file)) ? Path.Combine(module.BuildDirectory, file) : Path.Combine(module.BuildDirectory, "dependencies", file);

    /// <summary>
    /// The <c>PackageVersion</c> items one file declares itself (not those of a file it imports), without the versions it
    /// sets for one target framework (an <c>Update</c>).
    /// </summary>
    private static Dictionary<string, string> Versions(string file)
        => XDocument.Load(file).Descendants("PackageVersion").Where(item => item.Attribute("Include") is not null)
            .ToDictionary(item => (string)item.Attribute("Include")!, item => (string)item.Attribute("Version")!, StringComparer.OrdinalIgnoreCase);

    /// <summary>A release's numbers, so that 10.10.0 sorts above 10.0.12.</summary>
    private static Version Release(string version) => Version.Parse(version.Split('-', '+')[0]);

    /// <summary>
    /// The packages a module folder carries, from the module's <c>.deps.json</c>: each package's resolved release and the
    /// assemblies it puts beside the module (its runtime assets for every platform, by file name and file version).
    /// </summary>
    private static List<Carried> Closure(ModuleUnderTest module)
    {
        using JsonDocument dependencies = JsonDocument.Parse(File.ReadAllText(Path.Combine(module.BuildDirectory, module.AssemblyName + ".deps.json")));
        JsonElement target = dependencies.RootElement.GetProperty("targets").EnumerateObject().Single().Value;
        return [.. dependencies.RootElement.GetProperty("libraries").EnumerateObject()
            .Where(library => library.Value.GetProperty("type").GetString() == "package")
            .Select(library =>
            {
                string[] nameAndVersion = library.Name.Split('/');
                List<CarriedAssembly> assemblies = target.TryGetProperty(library.Name, out JsonElement entry) && entry.TryGetProperty("runtime", out JsonElement runtime)
                    ? [.. runtime.EnumerateObject()
                        .Where(asset => asset.Value.TryGetProperty("fileVersion", out _))
                        .Select(asset => new CarriedAssembly(Path.GetFileName(asset.Name), asset.Value.GetProperty("fileVersion").GetString()!))]
                    : [];
                return new Carried(nameAndVersion[0], nameAndVersion[1], assemblies);
            })];
    }

    private sealed record Carried(string Name, string Version, List<CarriedAssembly> Assemblies);

    private sealed record CarriedAssembly(string File, string FileVersion);
}
