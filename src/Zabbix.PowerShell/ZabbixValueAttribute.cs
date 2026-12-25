// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Binds a parameter of one of Zabbix's grammars as the SDK's type for it (<c>-Delay</c> a
/// <see cref="ZabbixInterval"/>, <c>-History</c> a <see cref="ZabbixDuration"/>, <c>-Port</c> a <see cref="ZabbixPort"/>,
/// <c>-Key</c> a <see cref="ZabbixItemKey"/>, <c>-TrapperHosts</c> the <see cref="ZabbixPeer"/> entries): a
/// <typeparamref name="T"/> binds as given, a <see cref="TimeSpan"/> as the length Zabbix writes
/// (<c>-History (New-TimeSpan -Days 90)</c> is <c>90d</c>), an <see cref="IPAddress"/> or an <see cref="IPNetwork"/> as the
/// entry that allows it, and anything else as <typeparamref name="T"/> reads its text. Text the type refuses is the
/// engine's <c>ParameterArgumentTransformationError</c>, which names the parameter and carries the SDK's own message,
/// before the command runs or calls the server.
/// </summary>
/// <remarks>
/// <para>
/// The transformation receives the argument before the engine converts it. In argument mode PowerShell reads an unquoted
/// <c>90d</c> as the decimal 90, <c>1y</c> as an sbyte and <c>30s</c> as a short (about_Numeric_Literals), and wraps the
/// number with the text it was typed as; <see cref="LanguagePrimitives.ConvertTo{T}(object)"/> of that wrapper is the text,
/// so <c>-History 90d</c> is ninety days. Without the attribute the engine would convert the number and bind 90 seconds.
/// </para>
/// <para>
/// The allowed hosts are the one grammar Zabbix writes as a list: on a <see cref="ZabbixPeer"/> parameter, text and the
/// elements of an array are joined with commas and read as the list Zabbix writes (<see cref="ZabbixPeer.ParseList(string)"/>),
/// so <c>'10.0.0.0/8, ::1'</c> and <c>'10.0.0.0/8','::1'</c> bind the same two entries. On any other type an array binds
/// element by element, for a parameter that takes several (<c>Copy-ZbxItem -Key</c>).
/// </para>
/// </remarks>
/// <typeparam name="T">The SDK's type for the grammar.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixValueAttribute<T> : ArgumentTransformationAttribute
    where T : struct, IParsable<T>
{
    /// <summary>
    /// Refuses an empty text here, naming the parameter. Without it the binder's own cast does, which is right for a cell of
    /// a row and says less where the value is written by position.
    /// </summary>
    public bool Required { get; init; }

    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        // The empty text of a type that has none (a port, a color, an item key) goes on to the binder's own cast.
        if (!Required && typeof(T) != typeof(ZabbixDuration) && typeof(T) != typeof(ZabbixPeer) && ZabbixPipedRecord.IsEmptyCell(input)) return input;
        try
        {
            if (typeof(T) == typeof(ZabbixPeer))
            {
                return input switch
                {
                    null => null,
                    IReadOnlyList<ZabbixPeer> peers => peers as ZabbixPeer[] ?? [.. peers],
                    string or IDictionary => [.. ZabbixPeer.ParseList(Text(inputData))],
                    IEnumerable many => [.. ZabbixPeer.ParseList(string.Join(',', many.Cast<object?>().Select(Text)))],
                    _ => [.. ZabbixPeer.ParseList(Text(inputData))],
                };
            }
            return input switch
            {
                null => null,
                T value => value,
                string or IDictionary => Read(inputData),
                IEnumerable many => many.Cast<object?>().Select(Read).ToArray(),
                _ => Read(inputData),
            };
        }
        catch (Exception failure) when (failure is FormatException or ArgumentException or OverflowException)
        {
            // A parser's own refusal, whichever it throws, is the parameter's binding error, never an unexpected one.
            throw new ArgumentTransformationMetadataException(failure.Message, failure);
        }
    }

    // One value: a T as it is, anything else read from its text.
    private static T Read(object? item) => (item is PSObject wrapped ? wrapped.BaseObject : item) is T value ? value : T.Parse(Text(item), null);

    // One value's text: a time span the length Zabbix writes, an address or a block the entry that allows it, and anything
    // else as PowerShell writes it (a number keeps the text it was typed as).
    private static string Text(object? item) => (item is PSObject wrapped ? wrapped.BaseObject : item) switch
    {
        null => string.Empty,
        string text => text,
        TimeSpan length => ZabbixDuration.FromTimeSpan(length).ToString(),
        T value => value.ToString() ?? string.Empty,
        IPAddress address => ZabbixPeer.FromIPAddress(address).ToString(),
        IPNetwork network => ZabbixPeer.FromIPNetwork(network).ToString(),
        _ => LanguagePrimitives.ConvertTo<string>(item),
    };
}
