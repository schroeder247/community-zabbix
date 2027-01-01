// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Text.Json;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Calls a raw Zabbix API method — the escape hatch for anything the module has no typed command for.</para>
/// <para type="description">
/// <c>-Body</c> is the method's parameters exactly as the API takes them: a hashtable, a <c>[pscustomobject]</c>, or a
/// JSON string; the result comes back the same way <c>ConvertFrom-Json</c> would shape it. A method that only
/// reads (every <c>*.get</c>, <c>apiinfo.version</c>, <c>configuration.export</c>, <c>sla.getsli</c>, …)
/// skips the <c>-WhatIf</c>/<c>-Confirm</c> gate; every other method, one the module does not know included, can mutate,
/// so it is gated like any other change (ConfirmImpact Medium).
/// </para>
/// </summary>
/// <remarks><c>-Body</c> is shaped into JSON through <see cref="ZabbixJsonShape"/>.</remarks>
[Cmdlet(VerbsLifecycle.Invoke, "ZbxApi", SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.Medium)]
[OutputType(typeof(object))]
public sealed class InvokeZbxApiCommand : ZabbixServerCmdlet
{
    /// <summary>
    /// The API method, e.g. <c>host.get</c>: an object and a method joined by a dot, checked when it binds, so a malformed
    /// one fails before anything is sent; Tab completes the methods the connected server's version has.
    /// </summary>
    [Parameter(Mandatory = true, Position = 0)]
    [ValidateNotNull]
    [ZabbixValue<ZabbixApiMethod>]
    [ZabbixApiMethodCompleter]
    public ZabbixApiMethod? Method { get; set; }

    /// <summary>The method's parameters; none (<c>{}</c>) when omitted.</summary>
    [Parameter(Position = 1, ValueFromPipeline = true)]
    public object? Body { get; set; }

    /// <summary>Calls the method without the confirmation prompt a lowered <c>$ConfirmPreference</c> would raise; <c>-WhatIf</c> and an explicit <c>-Confirm</c> still apply.</summary>
    [Parameter]
    public SwitchParameter Force { get; set; }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        ZabbixApiMethod method = Method!.Value;
        // The SDK's method table says what reads; a method it does not know is a write.
        if (!ZabbixApiMethods.IsRead(method) && !ShouldProcessUnlessForced($"Zabbix API method '{method}'", "Invoke API method", Force)) return;

        // No -Body is no parameters: {} (JSON-RPC params must be an object or an array; null is -32600).
        JsonElement parameters = ZabbixJsonShape.FromShell(Body ?? new Hashtable());
        if (parameters.ValueKind == JsonValueKind.Array) Progress.Select(parameters.GetArrayLength());
        if (TryRun(async cancellationToken => await ZabbixClient.SendAsync(method, parameters, cancellationToken).ConfigureAwait(false),
                out JsonElement result, method.Name))
        {
            object? value = ZabbixJsonShape.ToShell(result);
            if (value is object?[] rows)
            {
                foreach (object? row in rows) WriteResult(row);
            }
            else WriteResult(value);
        }
    }
}
