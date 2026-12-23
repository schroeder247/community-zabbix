// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// A list of nested records whose secrets an object's <c>New-</c> and <c>Set-</c> take as <c>SecureString</c> parameters
/// (<c>cmdlets.objects.&lt;object&gt;.nestedSecrets</c>). A builder never carries a secret, since its output is a plain
/// hashtable a script keeps, prints and pipes: each secret field of the element record (the secret-name rule every
/// <c>SecureString</c> parameter follows) is a parameter of the owner instead, decoded when the request is built and set
/// on every element that takes it and sets none of its own.
/// </summary>
/// <param name="Wire">The list field of the object's create and update requests (<c>dchecks</c>).</param>
/// <param name="WhenField">The element field that says which elements take each secret (<c>type</c>); <see langword="null"/> when every element takes every secret.</param>
/// <param name="Takers">Which members of <see cref="WhenField"/>'s enum take which secret: an SNMPv1 or SNMPv2c check its community, an SNMPv3 check its passphrases.</param>
internal sealed record NestedSecretList(string Wire, string? WhenField, EquatableArray<NestedSecretTaker> Takers);

/// <summary>The elements that hold <paramref name="Member"/> take <paramref name="Secret"/>, or every secret of theirs when it is <see langword="null"/>.</summary>
/// <param name="Member">A member of the list's <see cref="NestedSecretList.WhenField"/> enum (<c>SnmpV2c</c>).</param>
/// <param name="Secret">The wire name of the element's secret field those elements take (<c>snmp_community</c>); <see langword="null"/> for all of them.</param>
internal sealed record NestedSecretTaker(string Member, string? Secret);
