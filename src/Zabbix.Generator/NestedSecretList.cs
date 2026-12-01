// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// A list of nested records whose secrets an object's <c>New-</c> and <c>Set-</c> take as <c>SecureString</c> parameters
/// (<c>cmdlets.objects.&lt;object&gt;.nestedSecrets</c>). A builder never carries a secret, since its output is a plain
/// hashtable a script keeps, prints and pipes: each secret field of the element record (the secret-name rule every
/// <c>SecureString</c> parameter follows) is a parameter of the owner instead, decoded when the request is built and set
/// on every element that takes it and sets none of its own.
/// </summary>
/// <param name="Wire">The list field of the object's create and update requests (<c>dchecks</c>).</param>
/// <param name="WhenField">The element field that says which elements take the secrets (<c>type</c>); <see langword="null"/> when every element does.</param>
/// <param name="WhenMember">The member of <see cref="WhenField"/>'s enum those elements hold (<c>SnmpV3</c>).</param>
internal sealed record NestedSecretList(string Wire, string? WhenField, string? WhenMember);
