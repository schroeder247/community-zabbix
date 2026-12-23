// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Deletes web scenarios (<c>httptest.delete</c>).</para>
/// <para type="description">
/// The scenarios are given to <c>-Name</c>, <c>-Id</c> or the pipeline (e.g. from <c>Get-ZbxHttpTest</c>), and every one
/// is deleted in one call. A scenario's name is unique on its host only: a name two hosts' scenarios share is an error,
/// and neither is deleted, so pipe the scenario from <c>Get-ZbxHttpTest -HostReference</c> instead. Asks for
/// confirmation for each scenario (ConfirmImpact High); pass <c>-Confirm:$false</c> to skip it. Writes nothing.
/// </para>
/// </summary>
/// <remarks>
/// Hand-written, not generated (see <see cref="NewZbxHttpTestCommand"/>), on the base every generated <c>Remove-</c> has.
/// </remarks>
[Cmdlet(VerbsCommon.Remove, "ZbxHttpTest", DefaultParameterSetName = ZabbixParameterSets.Pipeline, SupportsShouldProcess = true, ConfirmImpact = ConfirmImpact.High)]
[OutputType(typeof(ZabbixHttpTestId))]
public sealed class RemoveZbxHttpTestCommand : ZabbixRemoveCmdlet<ZabbixHttpTest>
{
    /// <summary>The web scenarios to delete, by name: exact, as Zabbix stores it, with no wildcards; a name two scenarios share is an error, and neither is deleted. A piped name selects the same way.</summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ZabbixParameterSets.ByName)]
    [ZabbixName]
    [ValidateNotNullOrWhiteSpace]
    [ZabbixCompleter<ZabbixHttpTest>]
    public override string[]? Name { get; set; }

    /// <summary>The web scenarios to delete, by id. A piped id selects the same way.</summary>
    [Parameter(Mandatory = true, ParameterSetName = ZabbixParameterSets.ById)]
    [ZabbixId]
    [ZabbixPositiveId]
    [ZabbixIdCompleter<ZabbixHttpTest>]
    public ZabbixHttpTestId[]? Id { get; set; }

    /// <inheritdoc/>
    private protected override ulong[]? IdValues
    {
        get => ZabbixIdValues.Numbers(Id);
        set => Id = ZabbixIdValues.Typed<ZabbixHttpTestId>(value);
    }

    /// <inheritdoc/>
    private protected override object RemovedId(ulong id) => (ZabbixHttpTestId)id;

    /// <inheritdoc/>
    private protected override Task<ZabbixBatchIds?> DeleteAsync(ZabbixClient client, IReadOnlyList<ulong> ids, ZabbixBatchOptions options, CancellationToken cancellationToken)
        => ZabbixBatchIds.OfAsync<ZabbixHttpTestId>(client.HttpTests.DeleteAsync([.. ids], options, cancellationToken), id => id.Value);
}
