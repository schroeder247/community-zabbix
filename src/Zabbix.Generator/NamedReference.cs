// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// The parameter an id field takes its object by when the rule's name, the id's own name without <c>Id</c>, is another
/// field's parameter in the same request: a dashboard's owner (<c>userid</c>) is <c>-Owner</c>, the frontend's label,
/// beside the users it is shared with (<c>users</c>, <c>-User</c>). The id's own name stays the alias the pipeline binds.
/// </summary>
/// <param name="Wire">The id field's wire name.</param>
/// <param name="Parameter">The parameter's name.</param>
internal sealed record NamedReference(string Wire, string Parameter);
