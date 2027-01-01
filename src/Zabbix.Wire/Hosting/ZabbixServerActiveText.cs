// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Net;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Server text written by the builders' verbs: an agent's <c>AddServerActive</c> adds one destination, <c>,</c>-joined after the
/// ones before it, and a <c>WithServer</c> adds the next HA node of the one server of a wire client or an active proxy. A verb takes each HA
/// node as an argument of its own, and the options keep them <c>;</c>-joined, as configuration spells them. The options'
/// validator parses the whole at start.
/// </summary>
internal static class ZabbixServerActiveText
{
    /// <summary>The text with <paramref name="destination"/> after the destinations it names.</summary>
    /// <param name="serverActive">The options' text.</param>
    /// <param name="destination">One destination's text.</param>
    public static string Add(string? serverActive, string destination)
        => string.IsNullOrWhiteSpace(serverActive) ? destination : $"{serverActive},{destination}";

    /// <summary>
    /// The text with <paramref name="node"/> after the HA nodes of the one server it names, for <c>WithServer</c>: the first
    /// call replaces a server that configuration set, and each later one adds the next node.
    /// </summary>
    /// <param name="server">The options' text.</param>
    /// <param name="fromVerb">Whether a <c>WithServer</c> wrote <paramref name="server"/>.</param>
    /// <param name="node">One node's text.</param>
    public static string AddNode(string? server, bool fromVerb, string node)
        => !fromVerb || string.IsNullOrWhiteSpace(server) ? node : $"{server};{node}";

    /// <summary>One node, for the verbs that take a node's text: <c>host</c> or <c>host:port</c>.</summary>
    /// <param name="node">The node's text.</param>
    /// <param name="parameter">The caller's parameter, which an exception names.</param>
    /// <returns>The node with its port.</returns>
    /// <exception cref="ArgumentException">The text is empty, names more than one node, or isn't a host and port.</exception>
    public static string Node(string node, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(node, parameter);
        if (node.AsSpan().ContainsAny(';', ','))
            throw new ArgumentException($"\"{node}\" names more than one node: add each node with a call of its own.", parameter);
        if (!ZabbixServerNode.TryParse(node, CultureInfo.InvariantCulture, out ZabbixServerNode parsed))
            throw new ArgumentException($"\"{node}\" isn't a node: host or host:port, with an IPv6 address bracketed, [::1]:10051.", parameter);
        return parsed.ToString();
    }

    /// <summary>One node, for the verbs that take an <see cref="EndPoint"/>.</summary>
    /// <param name="node">A <see cref="DnsEndPoint"/>, or an <see cref="IPEndPoint"/> such as a listener's <c>LocalEndPoints[0]</c>.</param>
    /// <param name="parameter">The caller's parameter, which an exception names.</param>
    /// <returns>The node with its port.</returns>
    /// <exception cref="ArgumentException">The node is of another kind, or on port 0.</exception>
    public static string Node(EndPoint node, string parameter)
    {
        ArgumentNullException.ThrowIfNull(node, parameter);
        return Destination([node], parameter);
    }

    /// <summary>One destination of <paramref name="nodes"/>, in failover order.</summary>
    /// <param name="nodes">The nodes; two or more are one HA cluster.</param>
    /// <param name="parameter">The caller's parameter, which an exception names.</param>
    /// <returns>The destination's nodes, each with its port.</returns>
    /// <exception cref="ArgumentException">No node, a node named twice, or a node on port 0.</exception>
    public static string Destination(ReadOnlySpan<DnsEndPoint> nodes, string parameter)
    {
        if (nodes.IsEmpty) throw new ArgumentException("A server needs at least one node.", parameter);
        var cluster = new ZabbixServerNode[nodes.Length];
        try
        {
            for (int i = 0; i < nodes.Length; i++)
            {
                ArgumentNullException.ThrowIfNull(nodes[i], parameter);
                cluster[i] = nodes[i];
            }
            return ZabbixServerActive.Of(cluster).ToString();
        }
        catch (ArgumentException refused) when (refused is not ArgumentNullException)
        {
            throw new ArgumentException(refused.Message, parameter, refused);
        }
    }

    /// <summary>
    /// One destination of <paramref name="nodes"/>, in failover order, for the verbs that take an <see cref="EndPoint"/>: a
    /// <see cref="DnsEndPoint"/> as it is, and an <see cref="IPEndPoint"/>, such as a listener's <c>LocalEndPoints</c>, as
    /// its address and port.
    /// </summary>
    /// <param name="nodes">The nodes; two or more are one HA cluster.</param>
    /// <param name="parameter">The caller's parameter, which an exception names.</param>
    /// <returns>The destination's nodes, each with its port.</returns>
    /// <exception cref="ArgumentException">No node, a node of another kind, a node named twice, or a node on port 0.</exception>
    public static string Destination(ReadOnlySpan<EndPoint> nodes, string parameter)
    {
        var named = new DnsEndPoint[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            named[i] = nodes[i] switch
            {
                null => throw new ArgumentNullException(parameter),
                DnsEndPoint name => name,
                IPEndPoint address => new DnsEndPoint(address.Address.ToString(), address.Port),
                _ => throw new ArgumentException($"A server is a host name or an IP address with a port, a DnsEndPoint or an IPEndPoint; {nodes[i].GetType().Name} '{nodes[i]}' is neither.", parameter),
            };
        }
        return Destination(named, parameter);
    }
}
