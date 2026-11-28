// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

internal sealed record EnumMember(string Name, long Value, string? Define, string? Summary, string? Since, string? Removed);
