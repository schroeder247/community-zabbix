// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// A second id space of an object's records, which the object's commands act on behind a switch
/// (<c>cmdlets.objects.&lt;object&gt;.scope</c>): a global macro is a user macro that <c>usermacro.get</c> answers under
/// <c>globalmacro</c>, with a <c>globalmacroid</c> in place of the host macro's id, and that
/// <c>usermacro.createglobal</c>, <c>updateglobal</c> and <c>deleteglobal</c> write. The object's <c>New-</c>,
/// <c>Set-</c> and <c>Remove-</c> take the switch in parameter sets of its own, which hold only the parameters the scope's
/// requests have a field for.
/// </summary>
/// <param name="Parameter">The switch (<c>Global</c>), which also starts the scope's parameter set names (<c>GlobalByName</c>).</param>
/// <param name="Id">The id field of the scope's records on the wire (<c>globalmacroid</c>): a field of the read record, with an id type of its own.</param>
/// <param name="Select">The get option that selects the scope's records (<c>globalmacro</c>).</param>
/// <param name="Methods">What the scope's methods add to <c>create</c>, <c>update</c> and <c>delete</c> (<c>global</c>).</param>
/// <param name="Noun">The scope's object as the help names it (<c>global macro</c>).</param>
/// <param name="Other">The object outside the scope as the help names it (<c>host or template macro</c>).</param>
/// <param name="Summary">What an object of the scope is, in a sentence of the help.</param>
/// <param name="Sample">The name of an object of the scope every server has (<c>{$SNMP_COMMUNITY}</c>), which the <c>Set-</c> and <c>Remove-</c> examples name.</param>
internal sealed record CmdletScope(string Parameter, string Id, string Select, string Methods, string Noun, string Other, string Summary, string Sample);
