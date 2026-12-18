// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A connection's TLS mode (<c>-Tls</c>), a <see cref="ZabbixTlsConnectMode"/>: its member names bind as any enum's do
/// (<c>Psk</c>, the name <c>-TlsAccept</c> takes too), and so does <c>cert</c>, Zabbix's own word in <c>TLSConnect</c>,
/// which the enum's own conversion would refuse.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixTlsModeAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        return input is string text && text.Trim().Equals("cert", StringComparison.OrdinalIgnoreCase) ? ZabbixTlsConnectMode.Certificate : input;
    }
}
