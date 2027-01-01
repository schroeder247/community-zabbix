// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;
using System.Net;

namespace Community.Zabbix.PowerShell.Commands;

/// <summary>
/// <para type="synopsis">Resolves the trapper endpoint (the server, or the host's proxy) for a host.</para>
/// <para type="description">
/// For a host monitored by a proxy, the proxy's own address and port (<c>proxy.get</c>); for a host monitored by a proxy
/// group, those of the proxy the group assigned it. Otherwise, or when the proxy has no address, the server's trapper: the
/// one given to <c>Connect-ZbxServer -Trapper</c>, else the active HA node's address and port from <c>hanode.get</c> — the
/// same rule the Zabbix frontend uses, never a guessed port. Where each host is monitored is read from the server, never
/// from the object piped in. Writes one <c>ZabbixTrapperEndpoint</c> per host.
/// </para>
/// </summary>
/// <remarks>
/// The hosts are read in one <c>host.get</c> (<c>monitored_by</c>, <c>proxyid</c>, <c>assigned_proxyid</c>) and their
/// proxies in one <c>proxy.get</c>, once the pipeline ends.
/// </remarks>
[Cmdlet(VerbsDiagnostic.Resolve, "ZbxTrapperEndpoint")]
[OutputType(typeof(ZabbixTrapperEndpoint))]
public sealed class ResolveZbxTrapperEndpointCommand : ZabbixServerCmdlet
{
    /// <summary>The hosts: ids, technical names, or objects (e.g. from <c>Get-ZbxHost</c>), given here or piped.</summary>
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true)]
    [Alias("Host")]
    [ZabbixReference<ZabbixHost>]
    [ZabbixCompleter<ZabbixHost>]
    public ZabbixReference<ZabbixHost>[]? HostReference { get; set; }

    private readonly List<ZabbixReference<ZabbixHost>> _hosts = [];

    /// <inheritdoc/>
    private protected override void ProcessInput() => _hosts.AddRange(HostReference!);

    /// <inheritdoc/>
    private protected override void FinishInput()
    {
        if (_hosts.Count == 0) return;
        Progress.Select(_hosts.Count);
        if (!TryRun(ResolveAsync, out IReadOnlyList<ZabbixTrapperEndpoint>? endpoints, _hosts.ToArray())) return;
        foreach (ZabbixTrapperEndpoint endpoint in endpoints) WriteResult(endpoint);
    }

    private async Task<IReadOnlyList<ZabbixTrapperEndpoint>> ResolveAsync(CancellationToken cancellationToken)
    {
        ulong[] ids = [.. (await ResolveTargetsAsync(_hosts, cancellationToken).ConfigureAwait(false)).Select(target => target.Id).Distinct()];
        if (ids.Length == 0) return [];
        var hostParameters = new ZabbixHostGetParameters
        {
            HostIds = [.. ids],
            Output = [ZabbixHostFields.HostId, ZabbixHostFields.HostName, ZabbixHostFields.MonitoredBy, ZabbixHostFields.ProxyId, ZabbixHostFields.AssignedProxyId],
        };
        Dictionary<ulong, ZabbixHost> hosts = [];
        foreach (ZabbixHost host in await ZabbixClient.Hosts.ListAsync(hostParameters, cancellationToken).ConfigureAwait(false))
        {
            if (host.HostId is { } id) hosts[id.Value] = host;
        }
        ulong[] proxyIds = [.. hosts.Values.Select(ProxyOf).OfType<ulong>().Distinct()];
        Dictionary<ulong, ZabbixProxy> proxies = [];
        if (proxyIds.Length > 0)
        {
            var proxyParameters = new ZabbixProxyGetParameters
            {
                ProxyIds = [.. proxyIds],
                Output = [ZabbixProxyFields.ProxyId, ZabbixProxyFields.Address, ZabbixProxyFields.Port, ZabbixProxyFields.LocalAddress, ZabbixProxyFields.LocalPort],
            };
            foreach (ZabbixProxy proxy in await ZabbixClient.Proxies.ListAsync(proxyParameters, cancellationToken).ConfigureAwait(false))
            {
                if (proxy.ProxyId is { } id) proxies[id.Value] = proxy;
            }
        }

        IReadOnlyList<DnsEndPoint>? server = null;
        var endpoints = new List<ZabbixTrapperEndpoint>(ids.Length);
        foreach (ulong id in ids)
        {
            if (!hosts.TryGetValue(id, out ZabbixHost? host)) continue;
            ulong? proxyId = ProxyOf(host);
            DnsEndPoint? own = proxyId is ulong given && proxies.TryGetValue(given, out ZabbixProxy? proxy) ? Listener(proxy, host.MonitoredBy) : null;
            IReadOnlyList<DnsEndPoint> nodes = own is null ? server ??= await ResolveTrapperAsync(null, cancellationToken).ConfigureAwait(false) : [own];
            endpoints.Add(new ZabbixTrapperEndpoint
            {
                HostId = id,
                HostName = host.HostName,
                ProxyId = own is null ? null : proxyId,
                Address = nodes[0].Host,
                Port = nodes[0].Port,
                Nodes = nodes,
            });
        }
        return endpoints;
    }

    // The proxy that takes the host's values: its own, or the one its proxy group assigned it.
    private static ulong? ProxyOf(ZabbixHost host) => host.MonitoredBy switch
    {
        ZabbixMonitoredBy.Proxy when host.ProxyId is { Value: not 0 } id => id.Value,
        ZabbixMonitoredBy.ProxyGroup when host.AssignedProxyId is { Value: not 0 } assigned => assigned.Value,
        _ => null,
    };

    // Where the proxy listens: a proxy group's member names its address for agents (local_address, which the group
    // requires), a passive proxy the address the server connects to; null when it names neither.
    private static DnsEndPoint? Listener(ZabbixProxy proxy, ZabbixMonitoredBy? monitoredBy)
    {
        (string? Address, ZabbixPort? Port)[] candidates = monitoredBy == ZabbixMonitoredBy.ProxyGroup
            ? [(proxy.LocalAddress, proxy.LocalPort), (proxy.Address, proxy.Port)]
            : [(proxy.Address, proxy.Port), (proxy.LocalAddress, proxy.LocalPort)];
        return candidates.FirstOrDefault(candidate => !string.IsNullOrEmpty(candidate.Address)) is { Address: { } address } listener
            ? new DnsEndPoint(address, listener.Port?.Number ?? ZabbixWireClient.DefaultServerPort)
            : null;
    }
}
