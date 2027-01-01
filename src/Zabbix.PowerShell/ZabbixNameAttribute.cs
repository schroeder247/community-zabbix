// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A <c>-Name</c> that selects objects (a <c>Get-</c>'s, a <c>Set-</c>'s, a <c>Remove-</c>'s): takes text and refuses a
/// number or an object at binding, which PowerShell would otherwise turn into text. <c>Remove-ZbxHost 10084</c> is an id
/// written where a name goes, and would look up a host named "10084"; a quoted <c>'10084'</c> is still a name. An object
/// goes through the pipeline, which takes objects, ids and names.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixNameAttribute : ArgumentTransformationAttribute
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        if (input is IEnumerable values and not string)
        {
            foreach (object? value in values) Check(value is PSObject item ? item.BaseObject : value);
        }
        else
        {
            Check(input);
        }
        return inputData;
    }

    // Text, or nothing (the engine refuses a missing name itself), is a name.
    private static void Check(object? value)
    {
        switch (value)
        {
            case null or string:
                return;
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal or System.Numerics.BigInteger:
                string number = Convert.ToString(value, CultureInfo.InvariantCulture)!;
                throw new ArgumentTransformationMetadataException(string.Create(CultureInfo.InvariantCulture,
                    $"{number} is a number, and -Name takes names: give an id to -Id, or quote it ('{number}') to name an object called {number}."));
            case bool or SwitchParameter:
                // $true written after a switch (-ManualClose $true) is the next positional argument, which -Name takes.
                throw new ArgumentTransformationMetadataException(string.Create(CultureInfo.InvariantCulture,
                    $"{value} is a Boolean, and -Name takes names. A value written after a switch is read as the next positional argument, here -Name: write the switch alone (-Switch) or with a colon (-Switch:$false)."));
            default:
                throw new ArgumentTransformationMetadataException(string.Create(CultureInfo.InvariantCulture,
                    $"-Name takes names, not a {value.GetType().Name}: pipe the object to the command, or give its id to -Id."));
        }
    }
}
