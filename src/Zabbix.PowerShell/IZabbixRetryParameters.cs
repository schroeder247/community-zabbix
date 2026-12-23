// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// The retry words of a command that calls a server once, as <c>Invoke-RestMethod</c> takes them: how many times a call
/// that failed is sent again (none unless asked) and how long each retry waits. <c>Connect-ZbxServer</c> takes them for its
/// API requests and every wire command for its own call; <see cref="ZabbixRetryParameters"/> applies them.
/// </summary>
internal interface IZabbixRetryParameters
{
    /// <summary>How many times a call that failed is sent again (<c>-MaximumRetryCount</c>); 0, the default, sends it once.</summary>
    int MaximumRetryCount { get; }

    /// <summary>How long, in seconds, each retry waits after the failed try (<c>-RetryIntervalSec</c>).</summary>
    int RetryIntervalSec { get; }
}
