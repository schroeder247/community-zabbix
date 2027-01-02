// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Community.Zabbix.Protocol;
using Microsoft.Extensions.Options;

namespace Community.Zabbix;

/// <summary>Represents the options of a <see cref="ZabbixWireClient"/>, which the client copies when it's built.</summary>
public sealed class ZabbixWireClientOptions : IValidatableObject
{
    /// <summary>The most values one frame carries unless said otherwise: <c>zabbix_sender</c>'s <c>VALUES_MAX</c>, because a frame of many more takes long enough to hit the timeout.</summary>
    public const int DefaultBatchSize = ZabbixSender.DefaultBatchSize;

    /// <summary>The most bytes one frame's payload carries unless said otherwise: 1 GiB, the most a Zabbix server receives in one frame.</summary>
    public const long DefaultMaxBatchBytes = ZabbixSender.DefaultMaxBatchBytes;

    /// <summary>
    /// The server or proxy: <c>host</c> or <c>host:port</c> (port 10051 when omitted, and an IPv6 address with a port is
    /// bracketed), or the nodes of one HA cluster, <c>zbx1;zbx2</c>, tried in order. A client that only reads from agents
    /// needs none.
    /// </summary>
    public string? Server { get; set; }

    /// <summary>
    /// Whether a builder's <c>WithServer</c> wrote <see cref="Server"/>: the first <c>WithServer</c> replaces a server that
    /// configuration set, and each later one adds the next node.
    /// </summary>
    internal bool ServerFromVerb { get; set; }

    /// <summary>
    /// The API token the server's requests carry, for the ones that need one: the ping, the status, the queue, and the tests.
    /// A <c>user.login</c> session's id works too. It's never logged.
    /// </summary>
    [ZabbixSecret]
    public string? Token { get; set; }

    /// <summary>
    /// Whether <see cref="Token"/> may be sent over an unencrypted connection to a node that isn't a loopback host;
    /// <see langword="false"/> by default. Sent so, the token crosses the network in clear with every request that carries
    /// it, so a client with a token refuses its first request to the server, before anything is written, unless
    /// <see cref="Connection"/> sets TLS or this is set. A loopback node (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>)
    /// never leaves the machine and is allowed, as <see cref="ZabbixClientOptions.AllowUnencryptedCredentials"/> allows a
    /// loopback endpoint. An item test and a media type test are held to the same rule without a token, because the request
    /// itself can hold a password, a community or a webhook's key. A client built on an exchange isn't checked: the exchange decides how it connects.
    /// </summary>
    public bool AllowUnencryptedCredentials { get; set; }

    /// <summary>How the client connects: its deadline, TLS and compression, for the server and for every agent it reads from.</summary>
    [ValidateObjectMembers(typeof(ZabbixConnectionOptionsValidator))]
    public ZabbixConnectionOptions Connection { get; set; } = new();

    /// <summary>The most values one frame carries; <see cref="DefaultBatchSize"/> by default.</summary>
    [Range(1, int.MaxValue)]
    public int BatchSize { get; set; } = DefaultBatchSize;

    /// <summary>The most bytes one frame's JSON payload carries, before compression: more than a frame's own envelope (35 bytes), and at most <see cref="DefaultMaxBatchBytes"/>, the default.</summary>
    [Range(ZabbixSender.EnvelopeBytes + 1, DefaultMaxBatchBytes)]
    public long MaxBatchBytes { get; set; } = DefaultMaxBatchBytes;

    /// <summary>
    /// How long a read from an agent may take, which the request carries: whole seconds, 1 to 600; 3 seconds, Zabbix's
    /// default. Once connected, the read may take this and a second more, past <see cref="ZabbixConnectionOptions.Timeout"/>,
    /// as <c>zabbix_get</c> allows, so a slow check isn't cut short and asked again. The request pipeline's
    /// <see cref="ZabbixPipelineOptions.TotalTimeout"/> bounds the call, but never to less than one such read (the connect,
    /// this and the second), and over a given exchange its own deadline rules.
    /// </summary>
    public TimeSpan CheckTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How the client retries a call that failed: its <see cref="ZabbixResilienceOptions.Request"/>, three retries within 30
    /// seconds, for the server's requests and for every agent it reads from. A request no node received goes again, and so
    /// does a read; a write the server may have received, such as <c>sender data</c>, never does, and neither does a call
    /// whose TLS handshake was refused.
    /// </summary>
    [ValidateObjectMembers(typeof(ZabbixResilienceOptionsValidator))]
    public ZabbixResilienceOptions Resilience { get; set; } = new();

    /// <summary>A copy that changes to these options don't reach: what a client keeps.</summary>
    /// <returns>The copy, with a copy of <see cref="Connection"/> and of <see cref="Resilience"/>.</returns>
    internal ZabbixWireClientOptions Clone() => new()
    {
        Server = Server,
        Token = Token,
        AllowUnencryptedCredentials = AllowUnencryptedCredentials,
        Connection = Connection?.Clone() ?? new(),
        BatchSize = BatchSize,
        MaxBatchBytes = MaxBatchBytes,
        CheckTimeout = CheckTimeout,
        Resilience = Resilience?.Clone() ?? new(),
    };

    /// <inheritdoc/>
    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext)
    {
        if (Server is not null && !TryParseServer(Server, out _, out string? reason))
            yield return new ValidationResult(reason, [nameof(Server)]);
        if (Token is { Length: > 0 } token && !ZabbixApiTokenCredential.IsWellFormed(token))
            yield return new ValidationResult("Token holds whitespace or a control character; a token read from a file keeps its line end, trim it.", [nameof(Token)]);
        if (CheckTimeout < TimeSpan.FromSeconds(1) || CheckTimeout > TimeSpan.FromSeconds(600) || CheckTimeout.Ticks % TimeSpan.TicksPerSecond != 0)
            yield return new ValidationResult($"CheckTimeout must be whole seconds from 1 to 600, as an agent takes it; it is {CheckTimeout}.", [nameof(CheckTimeout)]);
    }

    /// <summary>
    /// Whether <see cref="Token"/> may go to <paramref name="node"/> over <see cref="Connection"/>: there is none, the
    /// connection is encrypted, the node is a loopback host, or <see cref="AllowUnencryptedCredentials"/> is set. The API
    /// client's rule, <see cref="ZabbixClientOptions.AllowsCredentialsTo(string, bool, bool)"/>.
    /// </summary>
    /// <param name="node">A node the client's own link may reach.</param>
    /// <returns>Whether the token may be sent to the node.</returns>
    internal bool AllowsTokenTo(ZabbixServerNode node)
        => string.IsNullOrEmpty(Token) || AllowsCredentialsTo(node);

    /// <summary>The same rule for a request whose body holds credentials of its own, whatever <see cref="Token"/> is.</summary>
    /// <param name="node">A node the client's own link may reach.</param>
    /// <returns>Whether the request may be sent to the node.</returns>
    internal bool AllowsCredentialsTo(ZabbixServerNode node)
        => ZabbixClientOptions.AllowsCredentialsTo(node.Host, Connection?.Tls?.Mode is ZabbixTlsConnectMode.Psk or ZabbixTlsConnectMode.Certificate, AllowUnencryptedCredentials);

    /// <summary>One destination of <c>ServerActive</c>'s grammar: a client talks to one server, whose nodes are the HA nodes of one cluster.</summary>
    /// <param name="server">The text that names the server.</param>
    /// <param name="nodes">The nodes, in order.</param>
    /// <param name="reason">Why not, when it does not parse.</param>
    /// <returns>Whether the text names one server or proxy.</returns>
    internal static bool TryParseServer(string server, [NotNullWhen(true)] out IReadOnlyList<ZabbixServerNode>? nodes, [NotNullWhen(false)] out string? reason)
    {
        nodes = null;
        if (!ZabbixServerActive.TryParse(server.AsSpan(), CultureInfo.InvariantCulture, out ZabbixServerActive? parsed, out string? invalid))
        {
            reason = $"'{server}' does not name a server or proxy: {invalid}";
            return false;
        }
        if (parsed.Count != 1)
        {
            reason = $"'{server}' names {parsed.Count} destinations. A client talks to one server or proxy; you must join the nodes of an HA cluster with ';'.";
            return false;
        }
        (nodes, reason) = (parsed[0], null);
        return true;
    }
}

/// <summary>The generated validator for <see cref="ZabbixWireClientOptions"/>.</summary>
[OptionsValidator]
internal sealed partial class ZabbixWireClientOptionsValidator : IValidateOptions<ZabbixWireClientOptions>
{
}
