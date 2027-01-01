// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>The sentences both the reference page and <c>Get-Help</c> say ahead of a command's examples.</summary>
internal static class ExampleSetupText
{
    /// <summary>How the examples run: in order, in one session, connected where they need it, against a server that may change.</summary>
    /// <param name="setup">What the examples assume.</param>
    /// <param name="connect">How the text names the command that connects.</param>
    /// <param name="lab">How the text names the lab.</param>
    public static string Session(ExampleSetup setup, string connect, string lab)
        => "The examples run from top to bottom in one session" + (setup.Connected ? " that is connected to a server (" + connect + ")" : string.Empty)
            + ". Use a server you can afford to change, such as " + lab + ": the setup and some examples create, change and delete objects.";
}
