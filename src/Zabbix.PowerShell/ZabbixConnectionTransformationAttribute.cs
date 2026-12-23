// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Binds <c>-Connection</c>: a connection object as is, or the name of one in the runspace's context. Anything else is
/// left as given, for the engine to refuse: the transformation runs before the engine tries a piped object against the
/// parameter (<c>Disconnect-ZbxServer</c> takes a connection from the pipeline), and an object that is not a connection
/// then binds by its properties instead (<c>-Name</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixConnectionTransformationAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        return input switch
        {
            string name when ZabbixContext.TryGetCurrent(out ZabbixContext? context) && context.Servers.TryGetValue(name, out ZabbixConnection? connection) => connection,
            string name => throw new ArgumentTransformationMetadataException(
                $"no connection is named '{name}'; connected: {string.Join(", ", ZabbixContext.TryGetCurrent(out ZabbixContext? context) ? context.Servers.Keys : [])}"),
            _ => inputData,
        };
    }
}
