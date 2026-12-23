// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>The reviewed shape of one API object's cmdlets (<c>cmdlets.objects</c> in <c>schema/zabbix-api.json</c>).</summary>
/// <param name="Object">The API object.</param>
/// <param name="Skip">Why no cmdlet is generated for it (a hand-written command or a singleton covers it); <see langword="null"/> when they are.</param>
/// <param name="HandWrittenGet">Why its <c>Get-</c> is not generated; <see langword="null"/> when it is.</param>
/// <param name="HandWrittenWrites">Why its <c>New-</c>, <c>Set-</c> and <c>Remove-</c> are not generated while its <c>Get-</c> is; <see langword="null"/> when they are.</param>
/// <param name="InterfaceShorthand">The list field its <c>New-</c> also builds one element of from the interface shorthand parameters.</param>
/// <param name="ManyPerId">The id field its <c>-Id</c> selects many records by, so <c>-First</c> bounds the read with it.</param>
/// <param name="Switches">Its enum fields taken as switches.</param>
/// <param name="ValueForms">Its fields whose parameters take a shell form of the value.</param>
/// <param name="Names">Its visible and technical name fields, when its requests carry both; <see langword="null"/> when its name is its only one.</param>
/// <param name="Unhidden">The properties its fields take where their own names would hide a <c>PSCmdlet</c> member.</param>
/// <param name="View">The wire fields of its read record's default table, in column order; empty when the rule over the
/// record picks them (<see cref="ZabbixTypesEmitter.TableColumns"/>).</param>
/// <param name="Credentials">The user name and password pairs its requests carry, each also taken as one credential.</param>
/// <param name="ReferenceNames">The parameters its id fields take their objects by where the rule's name is another field's.</param>
/// <param name="NestedSecrets">The lists of records whose secrets its <c>New-</c> and <c>Set-</c> take as <c>SecureString</c> parameters.</param>
/// <param name="TemplateUnlink">The update field its <c>Set-</c> takes as <c>-UnlinkTemplate</c> and <c>-Clear</c>; <see langword="null"/> when none.</param>
/// <param name="Scope">The second id space its commands act on behind a switch; <see langword="null"/> when its records have one.</param>
internal sealed record CmdletObject(
    string Object,
    string? Skip,
    string? HandWrittenGet,
    string? InterfaceShorthand,
    string? ManyPerId,
    EquatableArray<SwitchField> Switches,
    EquatableArray<ValueForm> ValueForms,
    NameFields? Names,
    EquatableArray<UnhiddenField> Unhidden,
    EquatableArray<string> View,
    EquatableArray<CredentialPair> Credentials = default,
    EquatableArray<NamedReference> ReferenceNames = default,
    EquatableArray<NestedSecretList> NestedSecrets = default,
    TemplateUnlink? TemplateUnlink = null,
    string? HandWrittenWrites = null,
    CmdletScope? Scope = null);
