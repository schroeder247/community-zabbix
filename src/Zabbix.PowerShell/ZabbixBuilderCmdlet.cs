// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Reflection;
using System.Text.Json.Serialization.Metadata;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The base of every command that builds one part of an object (<c>New-ZbxTag</c>, <c>New-ZbxPreprocessingStep</c>, …): it
/// sends nothing, and writes one typed record for each piped object, as that object arrives. A piped object binds the
/// parameters by property name:
/// <list type="bullet">
/// <item><description>an <c>Import-Csv</c> row or a <c>[pscustomobject]</c>, every column that names a parameter;</description></item>
/// <item><description>a part read from the server (a host's tag, an item's preprocessing step), every field, so a part of one object builds the same part of another;</description></item>
/// <item><description>an object of the server (an item, a user group), only what is its own, its id: <c>Get-ZbxItem | New-ZbxGraphItem</c>
/// takes the item's id and never its type, whose name the graph item's own <c>-Type</c> shares (<see cref="ZabbixPipedRecord"/>).
/// The object the part is itself read back as (<see cref="Source"/>) binds every field.</description></item>
/// </list>
/// </summary>
public abstract class ZabbixBuilderCmdlet : ZabbixCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixBuilderCmdlet()
    {
    }

    /// <summary>
    /// A piped object, whose properties bind the command's parameters by name: one record is built for each. An object of
    /// the server binds only its own id, and an object that binds nothing is refused.
    /// </summary>
    [Parameter(ValueFromPipeline = true, DontShow = true)]
    public PSObject? InputObject { get; set; }

    /// <summary>The server's object that is this part read back (a user macro for <c>New-ZbxMacro</c>), whose fields all bind; <see langword="null"/> when there is none.</summary>
    private protected virtual Type? Source => null;

    /// <summary>Builds the record from the parameters bound for the current object.</summary>
    /// <returns>The typed request record.</returns>
    private protected abstract object Build();

    // The parameters written on the command line: what the pipeline binds is what a record adds to them.
    private HashSet<string> _written = [];

    /// <inheritdoc/>
    protected override void BeginProcessing()
    {
        _written = [.. MyInvocation.BoundParameters.Keys];
        base.BeginProcessing();
    }

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        try
        {
            // A piped $null is no input: nothing to build from it.
            if (MyInvocation.ExpectingInput && InputObject is null) return;
            if (InputObject is { BaseObject: { } piped } && !Bound(piped)) return;
            object built = Build();
            // A part read back holds what the server made up beside what it takes (ZabbixParts.ToRequest).
            if (InputObject?.BaseObject is { } part && ZabbixParts.TryRequestsOf(part.GetType(), out _) && ZabbixContracts.TryFind(built.GetType(), out JsonTypeInfo? contract))
                built = ZabbixParts.ToRequest(ZabbixJsonShape.FromShell(built), contract);
            WriteResult(built);
        }
        finally
        {
            ZabbixPipedRecord.Forget(this, _written);
        }
    }

    // Keeps what the piped object may bind. False, with the reason as an error, when that leaves nothing or leaves out a
    // parameter the command needs.
    private bool Bound(object piped)
    {
        if (ZabbixEntities.IsEntity(piped.GetType()) && piped.GetType() != Source) ZabbixPipedRecord.DropForeign(this, piped.GetType(), _written, nameof(InputObject));
        else if (ZabbixPipedRecord.MatchNames(this, InputObject, _written) is { } reason)
        {
            Refuse($"The input object, a {piped.GetType().Name}, cannot be bound: {reason}.");
            return false;
        }
        ZabbixPipedRecord.DropEmptyCells(this, InputObject, _written);
        if (!ZabbixPipedRecord.BoundAny(this, _written, nameof(InputObject)))
        {
            Refuse("The input object cannot be bound to any parameter of the command: " + ZabbixPipedRecord.WhyUnbound(piped) + ".");
            return false;
        }
        // The binder counted the properties of an object of the server that were dropped above.
        if (GetType().GetProperties().FirstOrDefault(property => property.GetCustomAttribute<ParameterAttribute>() is { Mandatory: true } && !MyInvocation.BoundParameters.ContainsKey(property.Name)) is not { } missing) return true;
        Refuse($"-{missing.Name} is required, and a {piped.GetType().Name} does not give it: supply it on the command line.");
        return false;
    }

    // The binder's own id, as New- and Get- write it: the object is not this command's input.
    private void Refuse(string message)
        => WriteError(new ErrorRecord(new ParameterBindingException(message), ZabbixPipedRecord.EngineInputNotBound, ErrorCategory.InvalidArgument, InputObject));
}
