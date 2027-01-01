// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// Provides the disclosure decision every command that can emit plaintext secrets shares, made by its switches alone:
/// redacted by default, with a warning that says how many and how to include them, and included with <c>-Unredacted</c>.
/// Never a prompt: confirmation is the engine's, for a change (decisions.md, "confirmation is the engine's"), and a host
/// that cannot prompt (a CI runner, a background job) gets the same answer as one that can.
/// </summary>
internal static class ZabbixSecretDisclosure
{
    public static bool ShouldDisclose(PSCmdlet cmdlet, int plaintextCount, bool includeSecrets)
    {
        ArgumentNullException.ThrowIfNull(cmdlet);
        if (plaintextCount == 0 || includeSecrets) return true;
        cmdlet.WriteWarning(
            $"{plaintextCount} plaintext credential(s) (passwords, passphrases, client secrets) were found and are redacted by default. " +
            "Pass -Unredacted to include them.");
        return false;
    }
}
