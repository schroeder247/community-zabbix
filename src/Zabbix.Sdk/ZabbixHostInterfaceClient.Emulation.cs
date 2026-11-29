// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Community.Zabbix;

// What stands in for the interface writes 8.0 removed. It keeps only hostinterface.get (CHostInterface.php 8.0:22), and
// the host methods still take interfaces: host.massadd and host.massremove hand theirs to the internal massAdd and
// massRemove (CHost.php 8.0:863, 1143), and host.update replaces each host's interfaces, updating each it names by
// interfaceid, creating those without one and deleting the rest (CHostInterface.php 8.0:676-748). Those answer with the
// hosts' ids, so the interfaces' ids are read around the write. A batch goes to the server at once, which checks it
// whole (one default interface of each type) as the removed method checked its batch. The reads and the write are
// separate calls, not one transaction as the removed method was.
public partial class ZabbixHostInterfaceClient
{
    private const string InterfaceGet = "hostinterface.get";

    private partial async Task<ulong> CreateEmulatedAsync(ZabbixHostInterfaceCreateRequest request, Version server, CancellationToken cancellationToken)
        => (await CreateEmulatedAsync([request], server, cancellationToken).ConfigureAwait(false))[0];

    private partial async Task<IReadOnlyList<ulong>> CreateEmulatedAsync(IReadOnlyList<ZabbixHostInterfaceCreateRequest> requests, Version server, CancellationToken cancellationToken)
    {
        if (requests.Count == 0) return [];
        // Each host's interfaces in the order asked: one host.massadd a host, which creates them together and in that
        // order (the internal create, as hostinterface.create's; DB::insert numbers the rows in order).
        var asked = new Dictionary<string, List<(int Index, JsonObject Fields)>>(StringComparer.Ordinal);
        for (int index = 0; index < requests.Count; index++)
        {
            string host = requests[index].HostId.ToString(CultureInfo.InvariantCulture);
            if (!asked.TryGetValue(host, out List<(int Index, JsonObject Fields)>? interfaces)) asked[host] = interfaces = [];
            interfaces.Add((index, ZabbixEmulation.Fields(ZabbixEmulation.Object(requests[index], ZabbixApiJson.Default.ZabbixHostInterfaceCreateRequest), "hostid")));
        }

        string[] hosts = [.. asked.Keys];
        HashSet<ulong> before = [.. (await InterfacesAsync(hosts, cancellationToken).ConfigureAwait(false)).Select(row => row.Id)];
        foreach ((string host, List<(int Index, JsonObject Fields)> interfaces) in asked)
        {
            var add = new JsonObject { ["hosts"] = new JsonArray(new JsonObject { ["hostid"] = host }), ["interfaces"] = new JsonArray([.. interfaces.Select(i => (JsonNode)i.Fields)]) };
            await ZabbixEmulation.SendAsync(Transport, "host.massadd", add, cancellationToken).ConfigureAwait(false);
        }

        var ids = new ulong[requests.Count];
        ILookup<string, ulong> gained = (await InterfacesAsync(hosts, cancellationToken).ConfigureAwait(false))
            .Where(row => !before.Contains(row.Id)).OrderBy(row => row.Id).ToLookup(row => row.Host, row => row.Id, StringComparer.Ordinal);
        foreach ((string host, List<(int Index, JsonObject Fields)> interfaces) in asked)
        {
            ulong[] created = [.. gained[host]];
            // The interfaces went on the host; another count means a change of someone else's landed between the reads.
            if (created.Length != interfaces.Count)
                throw new InvalidOperationException($"Host {host} gained {created.Length} interfaces where hostinterface.create's stand-in created {interfaces.Count}: another change to its interfaces landed at the same time.");
            for (int i = 0; i < created.Length; i++) ids[interfaces[i].Index] = created[i];
        }
        return ids;
    }

    private partial async Task<ulong> UpdateEmulatedAsync(ZabbixHostInterfaceUpdateRequest request, Version server, CancellationToken cancellationToken)
        => (await UpdateEmulatedAsync([request], server, cancellationToken).ConfigureAwait(false))[0];

    private partial async Task<IReadOnlyList<ulong>> UpdateEmulatedAsync(IReadOnlyList<ZabbixHostInterfaceUpdateRequest> requests, Version server, CancellationToken cancellationToken)
    {
        if (requests.Count == 0) return [];
        List<string> named = [.. requests.Select(request => request.InterfaceId.ToString(CultureInfo.InvariantCulture)).Distinct(StringComparer.Ordinal)];
        Dictionary<string, JsonElement> current = await EditableAsync(named, ["interfaceid", "hostid", "type", "main"], cancellationToken).ConfigureAwait(false);
        var changes = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (ZabbixHostInterfaceUpdateRequest request in requests)
        {
            string id = request.InterfaceId.ToString(CultureInfo.InvariantCulture);
            // The refusals the removed method gave, as it gave them (CHostInterface.php 7.4:296-301).
            if (!current.TryGetValue(id, out JsonElement row)) throw Refused("hostinterface.update", "No permissions to referred object or it does not exist!");
            if (request.HostId is { } asked && asked.ToString(CultureInfo.InvariantCulture) != ZabbixEmulation.Text(row, "hostid", InterfaceGet))
                throw Refused("hostinterface.update", "Cannot switch host for interface.");
            JsonObject fields = ZabbixEmulation.Fields(ZabbixEmulation.Object(request, ZabbixApiJson.Default.ZabbixHostInterfaceUpdateRequest), "hostid");
            if (!changes.TryAdd(id, fields))
            {
                // Two requests for one interface: the later's fields win, as the later row did in the removed method's update.
                JsonObject earlier = changes[id];
                foreach ((string name, JsonNode? value) in fields.ToList())
                {
                    fields.Remove(name);
                    earlier[name] = value;
                }
            }
        }

        // Each changed interface carries its type and its main, the request's or the stored ones: host.update checks the
        // default interfaces with the stored values of an interface that lacks either (CHostInterface.php 8.0:837-866), so
        // a main alone would get past the check (a second default of its type) that hostinterface.update made.
        foreach ((string id, JsonObject fields) in changes)
        {
            if (!fields.ContainsKey("type")) fields["type"] = ZabbixEmulation.Text(current[id], "type", InterfaceGet);
            if (!fields.ContainsKey("main")) fields["main"] = ZabbixEmulation.Text(current[id], "main", InterfaceGet);
        }

        // Each host's interfaces: the changed ones with what changes, the rest by their ids alone, which host.update keeps
        // as they are; one host.update for every host, one transaction.
        string[] hosts = [.. changes.Keys.Select(id => ZabbixEmulation.Text(current[id], "hostid", InterfaceGet)).Distinct(StringComparer.Ordinal)];
        var kept = hosts.ToDictionary(host => host, _ => new JsonArray(), StringComparer.Ordinal);
        foreach ((ulong id, string host) in (await InterfacesAsync(hosts, cancellationToken).ConfigureAwait(false)).OrderBy(row => row.Id))
        {
            string text = id.ToString(CultureInfo.InvariantCulture);
            if (kept.TryGetValue(host, out JsonArray? interfaces))
                interfaces.Add(changes.TryGetValue(text, out JsonObject? fields) ? fields.DeepClone() : new JsonObject { ["interfaceid"] = text });
        }
        await ZabbixEmulation.SendAsync(Transport, "host.update", Hosts(kept), cancellationToken).ConfigureAwait(false);
        return [.. requests.Select(request => request.InterfaceId)];
    }

    private partial async Task<IReadOnlyList<ulong>> DeleteEmulatedAsync(IEnumerable<ulong> ids, Version server, CancellationToken cancellationToken)
    {
        List<ulong> deleted = [.. ids];
        if (deleted.Count == 0) throw Refused("hostinterface.delete", "Empty input parameter.");
        List<string> doomed = [.. deleted.Select(id => id.ToString(CultureInfo.InvariantCulture))];
        Dictionary<string, JsonElement> current = await EditableAsync(doomed, ["interfaceid", "hostid"], cancellationToken).ConfigureAwait(false);
        if (doomed.Exists(id => !current.ContainsKey(id))) throw Refused("hostinterface.delete", "No permissions to referred object or it does not exist!");
        // Each host keeps the interfaces not deleted, named by their ids; one host.update for every host, one transaction.
        string[] hosts = [.. current.Values.Select(row => ZabbixEmulation.Text(row, "hostid", InterfaceGet)).Distinct(StringComparer.Ordinal)];
        var gone = new HashSet<string>(doomed, StringComparer.Ordinal);
        var kept = hosts.ToDictionary(host => host, _ => new JsonArray(), StringComparer.Ordinal);
        foreach ((ulong id, string host) in (await InterfacesAsync(hosts, cancellationToken).ConfigureAwait(false)).OrderBy(row => row.Id))
        {
            string text = id.ToString(CultureInfo.InvariantCulture);
            if (!gone.Contains(text) && kept.TryGetValue(host, out JsonArray? interfaces)) interfaces.Add((JsonNode)new JsonObject { ["interfaceid"] = text });
        }
        await ZabbixEmulation.SendAsync(Transport, "host.update", Hosts(kept), cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    private partial async Task<IReadOnlyList<ulong>> MassAddEmulatedAsync(ZabbixHostInterfaceMassAddRequest request, Version server, CancellationToken cancellationToken)
    {
        List<string> hosts = [];
        foreach (ZabbixHostInterfaceMassAddHostRequest host in request.Hosts ?? [])
        {
            if (host.HostId is { } id) hosts.Add(id.ToString(CultureInfo.InvariantCulture));
        }

        HashSet<ulong> before = await InterfaceIdsAsync(hosts, cancellationToken).ConfigureAwait(false);
        // host.massadd takes hostinterface.massadd's request as it is: the hosts and the interfaces to create on each.
        await ZabbixEmulation.SendAsync(Transport, "host.massadd", ZabbixEmulation.Object(request, ZabbixApiJson.Default.ZabbixHostInterfaceMassAddRequest), cancellationToken).ConfigureAwait(false);
        HashSet<ulong> after = await InterfaceIdsAsync(hosts, cancellationToken).ConfigureAwait(false);
        return [.. after.Where(id => !before.Contains(id)).Order()];
    }

    private partial async Task<IReadOnlyList<ulong>> MassRemoveEmulatedAsync(ZabbixHostInterfaceMassRemoveRequest request, Version server, CancellationToken cancellationToken)
    {
        List<string> hosts = [.. request.HostIds.Select(id => id.ToString(CultureInfo.InvariantCulture))];
        HashSet<ulong> before = await InterfaceIdsAsync(hosts, cancellationToken).ConfigureAwait(false);
        // host.massremove takes hostinterface.massremove's request as it is: the hosts and the interfaces to match on them.
        await ZabbixEmulation.SendAsync(Transport, "host.massremove", ZabbixEmulation.Object(request, ZabbixApiJson.Default.ZabbixHostInterfaceMassRemoveRequest), cancellationToken).ConfigureAwait(false);
        HashSet<ulong> after = await InterfaceIdsAsync(hosts, cancellationToken).ConfigureAwait(false);
        return [.. before.Where(id => !after.Contains(id)).Order()];
    }

    // The ids of every interface on the hosts.
    private async Task<HashSet<ulong>> InterfaceIdsAsync(List<string> hosts, CancellationToken cancellationToken)
    {
        if (hosts.Count == 0) return [];
        JsonElement found = await ZabbixEmulation.SendAsync(Transport, InterfaceGet, new JsonObject { ["hostids"] = Ids(hosts), ["output"] = new JsonArray("interfaceid") }, cancellationToken).ConfigureAwait(false);
        return [.. ZabbixEmulation.Rows(found, InterfaceGet).Select(row => ZabbixEmulation.Id(row, "interfaceid", InterfaceGet))];
    }

    // Every interface on the hosts, with its host.
    private async Task<List<(ulong Id, string Host)>> InterfacesAsync(IReadOnlyList<string> hosts, CancellationToken cancellationToken)
    {
        JsonElement found = await ZabbixEmulation.SendAsync(Transport, InterfaceGet, new JsonObject { ["hostids"] = Ids(hosts), ["output"] = new JsonArray("interfaceid", "hostid") }, cancellationToken).ConfigureAwait(false);
        return [.. ZabbixEmulation.Rows(found, InterfaceGet).Select(row => (ZabbixEmulation.Id(row, "interfaceid", InterfaceGet), ZabbixEmulation.Text(row, "hostid", InterfaceGet)))];
    }

    // The interfaces the caller may change (editable, as the removed methods read them), by id, with the members asked for.
    private async Task<Dictionary<string, JsonElement>> EditableAsync(IReadOnlyList<string> interfaces, string[] output, CancellationToken cancellationToken)
    {
        var parameters = new JsonObject { ["interfaceids"] = Ids(interfaces), ["output"] = new JsonArray([.. output.Select(member => (JsonNode)member)]), ["editable"] = true };
        JsonElement found = await ZabbixEmulation.SendAsync(Transport, InterfaceGet, parameters, cancellationToken).ConfigureAwait(false);
        var rows = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonElement row in ZabbixEmulation.Rows(found, InterfaceGet)) rows[ZabbixEmulation.Text(row, "interfaceid", InterfaceGet)] = row;
        return rows;
    }

    private static JsonArray Ids(IEnumerable<string> ids) => new([.. ids.Select(id => (JsonNode)id)]);

    // host.update's parameters: each host with the interfaces it ends with.
    private static JsonArray Hosts(Dictionary<string, JsonArray> interfaces)
        => new([.. interfaces.Select(pair => (JsonNode)new JsonObject { ["hostid"] = pair.Key, ["interfaces"] = pair.Value })]);

    // ZBX_API_ERROR_PARAMETERS, as JSON-RPC answers it (CJsonRpc.php 7.4:235): the code and text of the removed method's own refusal.
    private static ZabbixApiException Refused(string method, string detail) => new(-32602, "Invalid params.", detail, method);
}
