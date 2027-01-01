// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// An <c>-Id</c> that names objects to change or remove: refuses 0, Zabbix's id for none, as
/// <c>[ValidateRange(Positive)]</c> does for a number. A typed id (<see cref="ZabbixHostId"/>) is no number PowerShell's
/// own range check compares, so this checks the id's value.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixPositiveIdAttribute : ValidateEnumeratedArgumentsAttribute
{
    /// <inheritdoc/>
    protected override void ValidateElement(object element)
    {
        ulong? value = (element is PSObject wrapped ? wrapped.BaseObject : element) switch
        {
            IZabbixId id => id.Value,
            ulong number => number,
            _ => null,
        };
        if (value == 0) throw new ValidationMetadataException("An id is never 0: 0 is Zabbix's id for none, and names no object.");
    }
}
