// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>The compiler's messages for what a get can't send, one text each, so a test can match them.</summary>
internal static class ZabbixQueryMessages
{
    public const string MixedOr = "Zabbix ANDs the parts of a get (filter, search, tags, ranges, lists, flags): '||' joins two filters (==, In), two searches (Contains, StartsWith, Like) or two tag conditions, never two different parts, and never a group built with '&&'.";

    public const string FilterNot = "Zabbix's filter has no 'not': list the values you want with In(...), or search with !field.Contains(...).";

    public const string FilterNotEqual = "Zabbix's filter has no 'not equal': list the values you want with In(...).";

    public const string FilterOrder = "Zabbix's filter compares for equality only: no <, >, <= or >=. Read and compare in .NET with AsAsyncEnumerable().";

    public const string SearchOnly = "Zabbix can search this field but not filter by it: use Contains, StartsWith or Like.";

    public const string SearchOnlyNot = "Zabbix can search this field but not filter by it: use !field.Contains(...).";

    public const string RangeNotEqual = "A range parameter can't exclude one value: use < and > in two queries.";

    public const string LowerBoundOnly = "Zabbix takes only a lower bound for this parameter: use >= or >.";

    public const string ListNotIn = "Zabbix's list parameters have no 'not in'.";

    public const string ValueNotEqual = "Zabbix takes one value for this parameter, and no 'not equal'.";

    public const string FlagNot = "Zabbix has no 'without' for this flag: sending false is read as true, or ignored.";

    public const string Skip = "Zabbix's get has no offset: sort by an id and filter past the last one read, or use Take.";

    public const string Last = "Zabbix's get has no 'last': sort the other way with OrderByDescending and use FirstAsync.";

    public const string GroupBy = "Zabbix's get doesn't group: read with AsAsyncEnumerable() and group in .NET, or count with CountAsync per key.";

    public const string Distinct = "A Zabbix get answers each record once: for the distinct values of a field, Select it and use AsAsyncEnumerable().Distinct().";
}
