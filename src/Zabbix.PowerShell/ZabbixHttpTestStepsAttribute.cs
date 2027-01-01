// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Binds a web scenario's <c>-Step</c> to the step records of the request it goes into: <typeparamref name="TStep"/>
/// objects (what <c>New-ZbxHttpTestStep</c> writes) pass through, and a hashtable or <c>[pscustomobject]</c> is built through the step's own JSON contract, its keys matched by property name or by the API's
/// field name (<see cref="ZabbixJsonBinder"/>). <c>httptest.create</c> and <c>httptest.update</c> take different steps
/// (an update's step may name <c>httpstepid</c> and need not repeat <c>name</c>, <c>no</c> or <c>url</c>; a create's
/// may not name it and must: <c>CHttpTest.php</c> 8.0:421), so the parameter names its record.
/// </summary>
/// <remarks>
/// A step that names neither a number (<c>no</c>) nor an existing step (<c>httpstepid</c>) is numbered by its position, 1
/// for the first: a new step needs its number on create and update alike (<c>CHttpTest.php</c> 7.0:304, 8.0:394), and an
/// existing one keeps its own. The caller's object is copied, never changed. A step that does not shape a
/// <typeparamref name="TStep"/> is a binding error.
/// </remarks>
/// <typeparam name="TStep">The request's step record: <c>ZabbixHttpTestStepRequest</c> or <c>ZabbixHttpTestUpdateStepRequest</c>.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixHttpTestStepsAttribute<TStep> : ArgumentTransformationAttribute
    where TStep : notnull
{
    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = ZabbixJsonBinder.Unwrap(inputData);
        if (input is null || ZabbixPipedRecord.IsEmptyCell(input)) return null;
        IEnumerable<object?> items = input is IEnumerable many and not string and not IDictionary ? many.Cast<object?>() : [input];
        JsonTypeInfo<TStep> contract = ZabbixContracts.Of<TStep>();
        var steps = new List<TStep>();
        foreach (object? item in items)
        {
            object? step = Numbered(item, steps.Count + 1);
            try
            {
                steps.Add(ZabbixJsonBinder.Bind(step, contract));
            }
            catch (Exception failure) when (failure is ArgumentException or JsonException or NotSupportedException or InvalidOperationException)
            {
                throw new ArgumentTransformationMetadataException(string.Create(CultureInfo.InvariantCulture,
                    $"'{item}' is not a web scenario step: give a {typeof(TStep).Name}, New-ZbxHttpTestStep's output or a hashtable of its fields."), failure);
            }
        }
        return steps.ToArray();
    }

    // The step numbered `no` when it is a new one that names no number; anything else as given.
    private static object? Numbered(object? item, int no)
    {
        object? value = item is PSObject { BaseObject: not PSCustomObject } wrapped ? wrapped.BaseObject : item;
        switch (value)
        {
            case IDictionary table when !table.Keys.OfType<string>().Any(Numbers):
                return new Hashtable(table, StringComparer.OrdinalIgnoreCase) { ["no"] = no };
            // New-ZbxHttpTestStep without -StepNumber: a step's number starts at 1, so 0 is none given.
            case ZabbixHttpTestStepRequest { StepNumber: 0 } unnumbered:
                return unnumbered with { StepNumber = no };
            case ZabbixHttpTestUpdateStepRequest { StepNumber: null, HttpStepId: null } unnumbered:
                return unnumbered with { StepNumber = no };
            case PSObject custom when !custom.Properties.Any(property => Numbers(property.Name)):
                PSObject numbered = custom.Copy();
                numbered.Properties.Add(new PSNoteProperty("no", no));
                return numbered;
            default:
                return item;
        }
    }

    // Whether a field of a step says which step it is, by the API's name or the record's: its number, or the id of an existing one.
    private static bool Numbers(string field)
        => field.Equals("no", StringComparison.OrdinalIgnoreCase) || field.Equals("StepNumber", StringComparison.OrdinalIgnoreCase)
            || field.Equals("httpstepid", StringComparison.OrdinalIgnoreCase);
}
