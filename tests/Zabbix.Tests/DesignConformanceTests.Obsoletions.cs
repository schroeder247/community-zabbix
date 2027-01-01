// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
extern alias ZabbixGenerator;

using System.Xml.Linq;
using ZabbixGenerator::Community.Zabbix.Generator;

namespace Community.Zabbix.Tests;

/// <summary>
/// A suppression stays as narrow as its reason (the obsoletions overview: switch off one id where it is wanted). The generated
/// API's obsoletion ids are suppressed in System.Text.Json's generated serializer by the generator package's suppressor,
/// so no library switches them off for every file and a hand-written read of a deprecated member fails the build.
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void No_library_switches_the_generated_api_s_obsoletion_ids_off_for_every_file()
        => AssertNone(Directory.EnumerateFiles(Path.Combine(Repository.Root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(project => XDocument.Load(project).Descendants("NoWarn").Any(noWarn => noWarn.Value.Contains("ZBX1", StringComparison.Ordinal)))
            .Select(project => Path.GetRelativePath(Repository.Root, project)));

    [Fact]
    public void The_suppressor_covers_the_two_obsoletion_ids_in_the_json_generator_s_output_only()
    {
        var suppressor = new ZabbixGeneratedJsonSuppressor();

        Assert.Equal(["ZBX1001", "ZBX1002"], suppressor.SupportedSuppressions.Select(suppression => suppression.SuppressedDiagnosticId).Order(StringComparer.Ordinal));
    }
}
