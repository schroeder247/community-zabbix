// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Community.Zabbix.Hosting;

namespace Community.Zabbix;

/// <summary>
/// Collects the nodes of one HA cluster, which an agent's <c>AddServerActive(cluster =&gt; ...)</c> adds as one server: each
/// <see cref="AddNode(string)"/> adds the next node, and the nodes are tried in the order they were added.
/// </summary>
/// <example>
/// <code language="csharp">
/// agent.AddServerActive(cluster =&gt; cluster.AddNode("zbx-1").AddNode("zbx-2:10052"));
/// </code>
/// </example>
[DebuggerDisplay("{ToString(),nq}")]
public sealed class ZabbixClusterBuilder
{
    private readonly List<string> _nodes = [];

    private ZabbixClusterBuilder()
    {
    }

    /// <summary>Adds the next node of the cluster.</summary>
    /// <param name="node">
    /// The node: <c>host</c> or <c>host:port</c>, on port 10051 when it names none. An IPv6 address with a port is
    /// bracketed: <c>[::1]:10051</c>.
    /// </param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="node"/> is empty, names more than one node, or isn't a host and port.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public ZabbixClusterBuilder AddNode(string node)
    {
        _nodes.Add(ZabbixServerActiveText.Node(node, nameof(node)));
        return this;
    }

    /// <summary>Adds the next node of the cluster.</summary>
    /// <param name="node">A <see cref="DnsEndPoint"/>, or an <see cref="IPEndPoint"/> such as a listener's <c>LocalEndPoints[0]</c>.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="node"/> is neither a <see cref="DnsEndPoint"/> nor an <see cref="IPEndPoint"/>, or is on port 0.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public ZabbixClusterBuilder AddNode(EndPoint node)
    {
        _nodes.Add(ZabbixServerActiveText.Node(node, nameof(node)));
        return this;
    }

    /// <summary>The cluster's nodes, as Zabbix spells them: <c>;</c>-joined, in the order they were added.</summary>
    /// <returns>The nodes' text.</returns>
    public override string ToString() => string.Join(';', _nodes);

    /// <summary>The text of the cluster <paramref name="configure"/> adds.</summary>
    /// <param name="configure">Adds the nodes.</param>
    /// <param name="parameter">The caller's parameter, which an exception names.</param>
    /// <exception cref="ArgumentException">No node, or a node added twice.</exception>
    internal static string Build(Action<ZabbixClusterBuilder> configure, string parameter)
    {
        var cluster = new ZabbixClusterBuilder();
        configure(cluster);
        if (cluster._nodes.Count == 0) throw new ArgumentException("A cluster needs at least one node: call AddNode for each.", parameter);
        string text = cluster.ToString();
        if (!ZabbixServerActive.TryParse(text, CultureInfo.InvariantCulture, out _, out string? error)) throw new ArgumentException(error, parameter);
        return text;
    }
}
