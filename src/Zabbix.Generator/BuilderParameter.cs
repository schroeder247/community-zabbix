// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// The parameter a builder takes a field by where the record's own name is another type's on the modules' other commands:
/// a network discovery check's <c>key_</c>, an SNMP OID or an agent key by the check's type, is <c>-CheckKey</c>, beside
/// every other <c>-Key</c>, which is an item key.
/// </summary>
/// <param name="Wire">The field's wire name.</param>
/// <param name="Parameter">The parameter's name.</param>
internal sealed record BuilderParameter(string Wire, string Parameter);
