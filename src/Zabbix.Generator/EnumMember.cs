// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>One member of an enum.</summary>
/// <param name="Name">The member's C# name.</param>
/// <param name="Value">Its number.</param>
/// <param name="Define">The define that names it, if one does.</param>
/// <param name="Summary">Its sentence.</param>
/// <param name="Since">The first version that has it, when not the oldest.</param>
/// <param name="Removed">The version that removed it.</param>
/// <param name="Wire">Its text on the wire, for an enum the API writes as strings (the configuration formats); <see langword="null"/> for a number.</param>
internal sealed record EnumMember(string Name, long Value, string? Define, string? Summary, string? Since, string? Removed, string? Wire);
