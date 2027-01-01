// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// The update field an object's <c>Set-</c> takes instead as <c>-UnlinkTemplate</c> and the dynamic <c>-Clear</c>
/// (<c>cmdlets.objects.&lt;object&gt;.templateUnlink</c>), sent by the object's <c>massremove</c> after the update.
/// </summary>
/// <param name="Replaces">The update's unlink-and-clear field, which no parameter takes (<c>templates_clear</c>).</param>
/// <param name="Targets">The <c>massremove</c> field of the objects changed (<c>hostids</c>).</param>
/// <param name="Unlink">The <c>massremove</c> field that unlinks and keeps what the templates created.</param>
/// <param name="Clear">The <c>massremove</c> field that unlinks and deletes it.</param>
internal sealed record TemplateUnlink(string Replaces, string Targets, string Unlink, string Clear);
