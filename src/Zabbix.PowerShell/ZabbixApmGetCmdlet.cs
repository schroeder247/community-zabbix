// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The base of the commands that read what application performance monitoring collected (<c>apmlog.get</c>,
/// <c>apmmetric.get</c>, <c>apmspan.get</c>, <c>apmtrace.get</c>; Zabbix 8.0 and later). Each reads a window of time, which the
/// API requires, narrowed by the command's own parameters, or the whole selection of <c>-Filter</c>.
/// </summary>
/// <typeparam name="TRecord">The record read.</typeparam>
/// <typeparam name="TParameters">The method's typed parameters.</typeparam>
/// <remarks>
/// Not a <see cref="ZabbixGetCmdlet{TEntity, TParameters}"/>: these records have no numeric id and no name, and their
/// methods answer only for a window.
/// </remarks>
public abstract class ZabbixApmGetCmdlet<TRecord, TParameters> : ZabbixServerCmdlet
    where TParameters : class
{
    /// <summary>The set of a selection the parameters make.</summary>
    private protected const string ByWindow = "ByWindow";

    /// <summary>The set of <c>-Filter</c>.</summary>
    private protected const string ByFilter = ZabbixParameterSets.ByFilter;

    /// <summary>Initializes the command; only the module's own commands derive from this class.</summary>
    private protected ZabbixApmGetCmdlet()
    {
    }

    /// <summary>The window's start (a date, Unix seconds, or a clock); one hour before its end when omitted, or any time for traces or spans named by id. Wire field time_from.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ZabbixClock]
    public DateTimeOffset? From { get; set; }

    /// <summary>The window's end, which is not in the window (a date, Unix seconds, or a clock); now when omitted. Wire field time_till.</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ZabbixClock]
    public DateTimeOffset? Till { get; set; }

    /// <summary>The services the records came from, by their exact names (OpenTelemetry's <c>service.name</c>).</summary>
    [Parameter(ParameterSetName = ByWindow)]
    [ValidateNotNullOrEmpty]
    public string[]? ServiceName { get; set; }

    /// <summary>The full selection, as the method's own typed parameters; the derived class declares it, since an attribute can't take a type parameter.</summary>
    public abstract TParameters? Filter { get; set; }

    /// <summary>Whether the command names its records by id, so an omitted <c>-From</c> reads them whenever they were.</summary>
    private protected virtual bool NamesRecords => false;

    /// <summary>The method's parameters for the window and what the command's parameters narrow it by.</summary>
    /// <param name="from">The window's start.</param>
    /// <param name="till">The window's end.</param>
    /// <param name="limit">The most records to read, or <see langword="null"/> for all.</param>
    private protected abstract TParameters Selection(DateTimeOffset from, DateTimeOffset till, int? limit);

    /// <summary>Reads the records.</summary>
    /// <param name="parameters">The method's parameters.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    private protected abstract Task<IReadOnlyList<TRecord>> ReadAsync(TParameters parameters, CancellationToken cancellationToken);

    /// <inheritdoc/>
    private protected override void ProcessInput()
    {
        if (Paging.Exhausted) return;
        TParameters parameters = Filter!;
        if (ParameterSetName != ByFilter)
        {
            // The API's window is of whole seconds and leaves its end out, so "now" is the next one.
            DateTimeOffset till = Till ?? DateTimeOffset.FromUnixTimeSeconds(ZabbixContext.Time.GetUtcNow().ToUnixTimeSeconds() + 1);
            // A start between two seconds reads from the whole one before it, so no record after it is left out.
            DateTimeOffset from = From is { } start ? DateTimeOffset.FromUnixTimeSeconds(start.ToUnixTimeSeconds()) : NamesRecords ? DateTimeOffset.UnixEpoch : till.AddHours(-1);
            try
            {
                parameters = Selection(from, till, Paging.Limit);
            }
            catch (ObjectDisposedException closed)
            {
                // The connection closed under the command: the query starts from its client.
                WriteError(ZabbixErrors.From(closed, null));
                return;
            }
        }
        if (TryRun(cancellationToken => ReadAsync(parameters, cancellationToken), out IReadOnlyList<TRecord>? records, parameters)) WritePaged(records);
    }
}
