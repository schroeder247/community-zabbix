// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>How a framed connection is made: the deadline for one exchange, TLS, compression, the reply cap.</summary>
public sealed class ZabbixConnectionOptions : IValidatableObject
{
    /// <summary>
    /// How long one attempt on one node may take — connect, handshake, request, reply. The deadline is per node attempt,
    /// not per exchange: a fresh one starts for each node the exchange tries, so a full failover across
    /// every node in the list can take up to <c>nodes × Timeout</c> before the caller sees the failure. Upstream's own
    /// node walk (<c>zbx_tcp_connect_failover</c>, <c>commshigh.c</c>) has the same bound: one connect timeout spent per
    /// address in the list, nothing caps the walk as a whole. More than zero, and at most what a deadline can be (about
    /// 24.8 days, <see cref="int.MaxValue"/> milliseconds).
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The TLS words; unencrypted when unset.</summary>
    [ValidateObjectMembers(typeof(ZabbixTlsOptionsValidator))]
    public ZabbixTlsOptions? Tls { get; set; }

    /// <summary>Whether to compress a request when that makes it smaller; the reply's compression is the peer's.</summary>
    public bool Compress { get; set; }

    /// <summary>The reply cap when <see cref="MaxPayloadBytes"/> is unset, for every exchange but a proxy's configuration: 16 MiB, the listeners' own default.</summary>
    public const long DefaultMaxPayloadBytes = 16L * 1024 * 1024;

    /// <summary>The cap on a reply that may be a large frame, a proxy's configuration, when <see cref="MaxPayloadBytes"/> is unset: 128 MiB. A server with thousands of hosts behind one proxy sends tens of megabytes.</summary>
    public const long DefaultMaxLargePayloadBytes = 128L * 1024 * 1024;

    /// <summary>
    /// The most a reply may carry, declared or inflated. Unset, it is <see cref="DefaultMaxPayloadBytes"/> (16 MiB), and
    /// <see cref="DefaultMaxLargePayloadBytes"/> (128 MiB) for a proxy's configuration. Upstream takes 1 GiB
    /// (<c>ZBX_MAX_RECV_DATA_SIZE</c>) and 16 GiB (<c>ZBX_MAX_RECV_LARGE_DATA_SIZE</c>), but it runs in a dedicated daemon;
    /// this connection runs inside an application, where a peer that sends (or inflates to) a gigabyte costs the application
    /// that much memory. Set, it caps every receive, a proxy's configuration included, as a socket's <c>max_len_limit</c>
    /// does upstream. At most 2,147,483,591 bytes: a reply is read into one array.
    /// </summary>
    [Range(1, ZabbixHeader.MaxFramePayload)]
    public long? MaxPayloadBytes { get; set; }

    /// <summary>The cap a reply is read with: <see cref="MaxPayloadBytes"/> when set; otherwise the default for an ordinary or a large frame.</summary>
    internal long ReplyCap(bool allowLarge) => MaxPayloadBytes ?? (allowLarge ? DefaultMaxLargePayloadBytes : DefaultMaxPayloadBytes);

    /// <summary>A copy that changes to these options don't reach.</summary>
    /// <returns>The copy, with a copy of <see cref="Tls"/>.</returns>
    internal ZabbixConnectionOptions Clone() => new()
    {
        Timeout = Timeout,
        Tls = Tls?.Clone(),
        Compress = Compress,
        MaxPayloadBytes = MaxPayloadBytes,
    };

    /// <inheritdoc/>
    /// <remarks>
    /// <see cref="Timeout"/> is checked here and not by a <see cref="RangeAttribute"/>: a range over a
    /// <see cref="TimeSpan"/> converts its bounds through a type converter, which is not trim-safe.
    /// </remarks>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Timeout <= TimeSpan.Zero || Timeout > s_longestTimeout)
            yield return new ValidationResult($"Timeout must be more than zero and at most {s_longestTimeout}, the longest deadline a timer takes.", [nameof(Timeout)]);
    }

    // The longest delay a CancellationTokenSource takes: a deadline past it throws where the exchange starts.
    private static readonly TimeSpan s_longestTimeout = TimeSpan.FromMilliseconds(int.MaxValue);
}
