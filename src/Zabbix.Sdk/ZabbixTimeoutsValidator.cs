// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>
/// The methods a client's <c>WithTimeout(method, timeout)</c> named, by the client's name: a method the API table doesn't
/// know (one only the raw door reaches) is accepted in <see cref="ZabbixClientOptions.Timeouts"/> because a verb, which
/// takes a typed <see cref="ZabbixApiMethod"/>, named it on purpose.
/// </summary>
internal sealed class ZabbixTimeoutMethods
{
    public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Fails a key of <see cref="ZabbixClientOptions.Timeouts"/> that names no API method. Configuration and
/// <c>Configure(o =&gt; o.Timeouts["…"])</c> spell the method as text, and a misspelt one would otherwise bind, validate and
/// leave the method it meant on the default deadline.
/// </summary>
/// <param name="services">The container, whose <see cref="ZabbixTimeoutMethods"/> hold the methods each client's verbs named.</param>
internal sealed class ZabbixTimeoutsValidator(IServiceProvider services) : IValidateOptions<ZabbixClientOptions>
{
    public ValidateOptionsResult Validate(string? name, ZabbixClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Timeouts.Count == 0) return ValidateOptionsResult.Skip;

        HashSet<string> named = services.GetRequiredService<IOptionsMonitor<ZabbixTimeoutMethods>>().Get(name ?? Options.DefaultName).Names;
        List<string> failures = [];
        foreach (string key in options.Timeouts.Keys)
        {
            if (!ZabbixApiMethods.TryGet(ZabbixApiMethod.FromWire(key), out _) && !named.Contains(key))
                failures.Add($"Timeouts:{key} names no API method; use the method's name, such as configuration.import, or WithTimeout for a method the SDK doesn't list.");
        }
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
