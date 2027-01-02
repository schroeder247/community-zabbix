// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DatabaseExplorer;

/// <summary>
/// One of the SDK's typed ids as the <c>bigint</c> Zabbix keeps, so an id read here goes straight
/// to the API.
/// </summary>
internal sealed class IdConverter<TId>() : ValueConverter<TId, long>(
    id => (long)id.Value,
    number => Read(number))
    where TId : struct, IZabbixId<TId>
{
    // An expression tree can't call a static abstract member, so the converter calls this.
    private static TId Read(long number) => TId.FromUInt64((ulong)number);
}

/// <summary>
/// A time as Zabbix keeps it in most tables: whole seconds since 1970, in an <c>integer</c>.
/// </summary>
internal sealed class UnixSecondsConverter() : ValueConverter<DateTimeOffset, int>(
    time => (int)time.ToUnixTimeSeconds(),
    seconds => DateTimeOffset.FromUnixTimeSeconds(seconds));
