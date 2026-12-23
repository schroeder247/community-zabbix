// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Hosting;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Proxy;

/// <summary>
/// Every proxy's version must be a Zabbix version. The durations are the options' own rule
/// (<see cref="ZabbixProxyOptions"/>'s <c>Validate</c>, which the generated validator runs), so each is refused once.
/// </summary>
internal sealed class ZabbixProxyProtocolValidator : IValidateOptions<ZabbixProxyOptions>
{
    public ValidateOptionsResult Validate(string? name, ZabbixProxyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Version is not null && !ZabbixComponentVersion.TryParse(options.Version, System.Globalization.CultureInfo.InvariantCulture, out _)
            ? ZabbixOptionsCheck.Fail(nameof(options.Version), $"Version '{options.Version}' is not a Zabbix version: major.minor[.patch], such as 7.0.31.")
            : ValidateOptionsResult.Success;
    }
}
