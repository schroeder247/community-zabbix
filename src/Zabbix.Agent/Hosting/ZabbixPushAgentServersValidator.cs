// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Hosting;

/// <summary>
/// <c>ServerActive</c> must parse, a typed poll or a meter needs a host to report for, and the store chosen must take the
/// full mode — checked at start, so a typo stops the host rather than the first send.
/// </summary>
internal sealed class ZabbixPushAgentServersValidator : IValidateOptions<ZabbixPushAgentOptions>
{
    public ValidateOptionsResult Validate(string? name, ZabbixPushAgentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        // An agent's sources run on a cadence: a slow sender must cost counted drops, never a late poll.
        if (options.FullMode == BoundedChannelFullMode.Wait) return ValidateOptionsResult.Fail("FullMode cannot be Wait for an agent: its sources are on a schedule; use DropOldest or DropWrite.");
        if (ZabbixStoreBuilderExtensions.GetModeRefusal(options.StorageKind, options.FullMode, options.MemoryBufferSize) is { } refusal) return ValidateOptionsResult.Fail(refusal);
        if (options.MemoryBufferAge is { } age && ZabbixOptionsRanges.MemoryBufferAge(age, nameof(options.MemoryBufferAge)) is { ErrorMessage: { } outOfRange }) return ValidateOptionsResult.Fail(outOfRange);
        if ((options.ReportsForHost || options.Meters.Added) && string.IsNullOrWhiteSpace(options.HostName))
            return ValidateOptionsResult.Fail("HostName is required: the agent's typed polls and meters report for it.");
        return ZabbixServerActiveValidation.Validate(options.ServerActive);
    }
}
