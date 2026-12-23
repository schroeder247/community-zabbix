// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Storage;

/// <summary>
/// What became of a record written through <see cref="IZabbixDurableWriter{T}"/>. A receiver that answers its peer tells
/// the two ways of not keeping a record apart: one a rule refused is final, and sending it again changes nothing; one
/// there was no room for, or the backend failed on, is worth sending again.
/// </summary>
internal enum ZabbixDurableWrite
{
    /// <summary>The record is kept: in memory for a memory store, committed for a durable one.</summary>
    Kept,

    /// <summary>A rule refused the record (a store's admit or discard rule, a proxy's admission): it would be refused again.</summary>
    Refused,

    /// <summary>The record was not kept for want of room, or because the writer is completed: it may be kept when sent again.</summary>
    NotKept,
}
