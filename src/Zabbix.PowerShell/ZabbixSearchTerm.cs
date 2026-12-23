// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// One bound search parameter of a <c>Get-</c> cmdlet (<c>Get-ZbxHost -Description '*prod*'</c>): the wire field the
/// <c>.get</c> searches, the patterns written, and how to read the field's text off a returned object, so the cmdlet
/// matches each object as PowerShell matches text, which Zabbix's substring <c>search</c> only narrows.
/// </summary>
/// <typeparam name="TEntity">The object the cmdlet reads.</typeparam>
/// <param name="Wire">The searched field's wire name.</param>
/// <param name="Patterns">The patterns written: <c>*</c> and <c>?</c> are wildcards, case is ignored.</param>
/// <param name="Values">The field's texts on an object: one, or one per element of a list the object holds (a host's interfaces).</param>
internal sealed record ZabbixSearchTerm<TEntity>(string Wire, string[] Patterns, Func<TEntity, IEnumerable<string?>> Values);
