// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using Community.Zabbix.Protocol;

namespace Community.Zabbix.Listening;

/// <summary>What the builders' TLS verbs write to a listener's options: a key as hex text, the kinds it accepts, and the connection verbs a passive proxy's trapper takes.</summary>
internal static class ZabbixListenerTls
{
    /// <summary>The key as the hex text a <c>TLSPSKFile</c> holds and the options keep.</summary>
    /// <param name="key">The key.</param>
    /// <param name="parameter">The caller's parameter, which an exception names.</param>
    /// <returns>The key's lower-case hex digits.</returns>
    /// <exception cref="ArgumentException">The key isn't 16 to 256 bytes.</exception>
    public static string Hex(ReadOnlySpan<byte> key, string parameter) => ZabbixTls.PskHex(key, parameter);

    /// <summary>
    /// Makes the listener accept <paramref name="kind"/>: in place of unencrypted connections when they were all it accepted,
    /// its default, and beside the kinds it accepted otherwise.
    /// </summary>
    /// <param name="options">The listener's options.</param>
    /// <param name="kind">The kind its credentials allow.</param>
    public static void Accept(ZabbixListenerOptions options, ZabbixTlsAcceptModes kind)
        => options.TlsAccept = options.TlsAccept == ZabbixTlsAcceptModes.Unencrypted ? kind : options.TlsAccept | kind;

    /// <summary>
    /// Applies a connection verb to a listener, which takes the connections a client makes, as a passive proxy's trapper
    /// takes its server's: a key or a certificate a client would connect with is what the listener presents, and a kind it
    /// accepts (<see cref="Accept"/>); a pin holds the connecting peer's certificate to it; and the deadline and the
    /// compression are the listener's own. The listener's <see cref="ZabbixTlsOptions.Mode"/> stays
    /// <see cref="ZabbixTlsConnectMode.Unencrypted"/>, the connecting side's word.
    /// </summary>
    /// <param name="listener">The listener's options.</param>
    /// <param name="setting">What the verb sets.</param>
    public static void Connect(ZabbixListenerOptions listener, ZabbixConnectionSetting setting)
    {
        ArgumentNullException.ThrowIfNull(listener);
        switch (setting)
        {
            case ZabbixConnectionSetting.Psk psk:
                psk.SetOn(listener.Tls ??= new ZabbixTlsOptions());
                Accept(listener, ZabbixTlsAcceptModes.Psk);
                break;
            case ZabbixConnectionSetting.Certificate certificate:
                certificate.SetOn(listener.Tls ??= new ZabbixTlsOptions());
                Accept(listener, ZabbixTlsAcceptModes.Certificate);
                break;
            case ZabbixConnectionSetting.PeerCertificate pin:
                pin.SetOn(listener.Tls ??= new ZabbixTlsOptions());
                break;
            case ZabbixConnectionSetting.Timeout timeout:
                listener.Timeout = timeout.Value;
                break;
            case ZabbixConnectionSetting.Compression compression:
                listener.Compress = compression.Enabled;
                break;
            default:
                throw new UnreachableException($"A listener has no place for a {setting?.GetType().Name ?? "missing"} connection setting.");
        }
    }
}
