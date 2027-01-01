// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Management.Automation;
using System.Net;
using System.Security;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The pre-shared keys a listener admits beside its own (<c>-AllowedPsk</c>, the SDK's <c>AllowPsk(identity, key)</c>): a
/// hashtable of identity and key, each key read as <c>-Psk</c> reads its own (<see cref="ZabbixPskAttribute"/>: a secure
/// string, or the path of a key file), so no key is ever plain text on the command line. The bound value is a dictionary
/// of identity and <see cref="SecureString"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
internal sealed class ZabbixAllowedPskAttribute : ArgumentTransformationAttribute
{
    private static readonly ZabbixPskAttribute s_key = new();

    /// <inheritdoc/>
    public override object? Transform(EngineIntrinsics engineIntrinsics, object? inputData)
    {
        object? input = inputData is PSObject wrapped ? wrapped.BaseObject : inputData;
        if (input is null) return null;
        if (input is not IDictionary given)
            throw new ArgumentTransformationMetadataException("-AllowedPsk takes a hashtable of PSK identity and key: @{ 'web-01' = $key }, each key a SecureString or the path of a key file.");
        var keys = new Dictionary<string, SecureString>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in given)
        {
            string identity = (entry.Key is PSObject key ? key.BaseObject : entry.Key) as string ?? string.Empty;
            if (string.IsNullOrWhiteSpace(identity)) throw new ArgumentTransformationMetadataException("-AllowedPsk: a PSK identity is text that isn't blank.");
            // The identity names the entry in the error; the key's text never does.
            if (s_key.Transform(engineIntrinsics, entry.Value) is not SecureString secret)
                throw new ArgumentTransformationMetadataException($"-AllowedPsk: the key of identity '{identity}' is a SecureString or the path of a key file.");
            keys[identity] = secret;
        }
        return keys;
    }

    /// <summary>
    /// The keys as the SDK's options take them, identity and hex digits: the key leaves its <see cref="SecureString"/> only
    /// here, into the options' own classified <c>AllowedPsks</c>.
    /// </summary>
    /// <param name="bound">The parameter's bound value; none when <see langword="null"/>.</param>
    public static IReadOnlyDictionary<string, string> Read(IDictionary? bound)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        if (bound is null) return keys;
        foreach (DictionaryEntry entry in bound)
        {
            if (entry is { Key: string identity, Value: SecureString secret }) keys[identity] = new NetworkCredential(string.Empty, secret).Password;
        }
        return keys;
    }
}
