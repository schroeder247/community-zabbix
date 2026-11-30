// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// A parameter that takes one of Zabbix's grammars as text (<c>-Delay</c> an update interval, <c>-History</c> a length,
/// <c>-Port</c> a port, <c>-TrapperHosts</c> the allowed hosts, <c>-Key</c> an item key): a <see cref="TimeSpan"/>
/// becomes the length Zabbix writes (<c>-History (New-TimeSpan -Days 90)</c> sends <c>90d</c>), a
/// <typeparamref name="T"/> its own text, an <see cref="IPAddress"/> or an <see cref="IPNetwork"/> the entry that allows
/// it, and an array the comma-separated list Zabbix writes (<c>-TrapperHosts '10.0.0.0/8','::1'</c>). Anything else
/// passes through untouched, for <see cref="ValidateZabbixTextAttribute{T}"/> to check once it is text.
/// </summary>
/// <remarks>
/// The parameter stays a <see cref="string"/>: in argument mode PowerShell reads an unquoted <c>90d</c> as the decimal 90,
/// <c>1y</c> as an sbyte and <c>30s</c> as a short (about_Numeric_Literals), and only a string parameter gets the text as
/// it was typed, which the engine keeps beside the number. Passing that argument through as it came keeps it; unwrapping
/// it would send <c>90</c>, ninety seconds of history, for <c>90d</c>.
/// </remarks>
/// <typeparam name="T">The SDK's type for the grammar.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixTextAttribute<T> : ArgumentTransformationAttribute
    where T : ISpanParsable<T>
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        return input switch
        {
            string => inputData,
            IDictionary => inputData,
            IEnumerable many => string.Join(',', many.Cast<object?>().Select(Text)),
            TimeSpan or T or IPAddress or IPNetwork => Text(input),
            _ => inputData,
        };
    }

    // One value's text: the forms above, and any other element of a list as PowerShell writes it (a wrapped number keeps
    // the text it was typed as).
    private static string Text(object? item) => (item is PSObject wrapped ? wrapped.BaseObject : item) switch
    {
        null => string.Empty,
        string text => text,
        TimeSpan length => Length(length),
        T value => value.ToString() ?? string.Empty,
        IPAddress address => ZabbixPeer.FromIPAddress(address).ToString(),
        IPNetwork network => ZabbixPeer.FromIPNetwork(network).ToString(),
        _ => LanguagePrimitives.ConvertTo<string>(item),
    };

    private static string Length(TimeSpan length)
    {
        try
        {
            return ZabbixDuration.FromTimeSpan(length).ToString();
        }
        catch (ArgumentOutOfRangeException failure)
        {
            throw new ArgumentTransformationMetadataException(failure.Message, failure);
        }
    }
}
