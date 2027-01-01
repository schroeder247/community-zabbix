// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>
/// An API object's id: a number that says which object it numbers (<c>ZabbixHostId</c>, <c>ZabbixItemId</c>), so one
/// object's id doesn't compile where another's belongs. A <see cref="ulong"/> converts to one implicitly, and one converts
/// back only explicitly (docs/adr/0034-typed-ids.md).
/// </summary>
/// <typeparam name="TSelf">The id type itself.</typeparam>
public interface IZabbixId<TSelf> : IZabbixId,
    IEquatable<TSelf>, IComparable<TSelf>, IComparable, ISpanParsable<TSelf>, ISpanFormattable, IUtf8SpanParsable<TSelf>, IUtf8SpanFormattable
    where TSelf : struct, IZabbixId<TSelf>
{
    /// <summary>Makes the id of <paramref name="value"/>.</summary>
    /// <param name="value">The number the server gave the object.</param>
    /// <returns>The id.</returns>
    static abstract TSelf FromUInt64(ulong value);
}
