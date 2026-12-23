// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.PowerShell.HelpGen;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The reference pages' folder as the help build leaves it (<see cref="GeneratedFile.WriteFolder"/>): a page per command
/// and nothing else, on the file system of the system the tests run on. Windows' and macOS's ignore case, so a page and
/// its stale old spelling are one file there.
/// </summary>
// Not Scope=Repository: the file system is the system's, so each of CI's three legs runs it.
public sealed class HelpGenReferenceFolderTests
{
    private const string Page = "# Get-ZbxHANode\n";

    [Theory]
    [InlineData("# Get-ZbxHaNode\n")]
    [InlineData(Page)]
    public void A_command_renamed_only_in_case_keeps_its_page_under_the_new_name(string before)
    {
        // Get-ZbxHaNode became Get-ZbxHANode: the first build after must leave Get-ZbxHANode.md, the page the index and
        // Get-Help -Online link to, whether the page's text changed or not, and still delete the page of a command that is
        // gone.
        string folder = Directory.CreateTempSubdirectory("zbx-reference-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "Get-ZbxHaNode.md"), before);
            File.WriteAllText(Path.Combine(folder, "Get-ZbxGone.md"), "# Get-ZbxGone\n");

            int pages = GeneratedFile.WriteFolder(folder, "*.md", [("README.md", "# Index\n"), ("Get-ZbxHANode.md", Page)]);

            Assert.Equal(2, pages);
            Assert.Equal(["Get-ZbxHANode.md", "README.md"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal(Page, File.ReadAllText(Path.Combine(folder, "Get-ZbxHANode.md")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
