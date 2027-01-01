// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Community.Zabbix;

// What stands in for the interface writes 8.0 removed. It keeps only hostinterface.get (CHostInterface.php 8.0:22), and
// the host methods still take interfaces: host.massadd and host.massremove hand theirs to the internal massAdd and
// massRemove (CHost.php 8.0:863, 1143), and host.update replaces each host's interfaces, updating each it names by
// interfaceid, creating those without one and deleting the rest (CHostInterface.php 8.0:676-748). Those answer with the
// hosts' ids, so the interfaces' ids are read around the write. Each host's interfaces go to the server at once, which
// checks them whole (one default interface of each type) as the removed method checked its batch; a batch for several
// hosts is one call per host, so a host refused after another leaves the earlier hosts' interfaces created, where the
// removed method created none. The reads and the writes are separate calls, not one transaction as the removed method
// was: a create and a mass add attribute the interfaces a host gained to what they asked for by type, address and port
// (Attribute), and fail alike, after the write, where another writer's change makes that ambiguous.
public partial class ZabbixHostInterfaceClient
{
    private const string InterfaceGet = "hostinterface.get";

    private partial async Task<ZabbixHostInterfaceId> CreateEmulatedAsync(ZabbixHostInterfaceCreateRequest request, Version server, CancellationToken cancellationToken)
        => (await CreateEmulatedAsync([request], server, cancellationToken).ConfigureAwait(false))[0];

    private partial async Task<IReadOnlyList<ZabbixHostInterfaceId>> CreateEmulatedAsync(IReadOnlyList<ZabbixHostInterfaceCreateRequest> requests, Version server, CancellationToken cancellationToken)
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
        ILookup<string, (ulong Id, string Key)> gained = await GainedAsync(hosts, before, cancellationToken).ConfigureAwait(false);
        foreach ((string host, List<(int Index, JsonObject Fields)> interfaces) in asked)
        {
            ulong[] created = Attribute(host, [.. interfaces.Select(i => i.Fields)], gained[host]);
            for (int i = 0; i < created.Length; i++) ids[interfaces[i].Index] = created[i];
        }
        return [.. ids];
    }

    private partial async Task<ZabbixHostInterfaceId> UpdateEmulatedAsync(ZabbixHostInterfaceUpdateRequest request, Version server, CancellationToken cancellationToken)
        => (await UpdateEmulatedAsync([request], server, cancellationToken).ConfigureAwait(false))[0];

    private partial async Task<IReadOnlyList<ZabbixHostInterfaceId>> UpdateEmulatedAsync(IReadOnlyList<ZabbixHostInterfaceUpdateRequest> requests, Version server, CancellationToken cancellationToken)
    {
        if (requests.Count == 0) return [];
        List<string> named = [.. requests.Select(request => request.InterfaceId.ToString(CultureInfo.InvariantCulture)).Distinct(StringComparer.Ordinal)];
        Dictionary<string, JsonElement> current = await EditableAsync(named, ["interfaceid", "hostid", "type", "main"], cancellationToken).ConfigureAwait(false);
        var changes = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (ZabbixHostInterfaceUpdateRequest request in requests)
        {
            string id = request.InterfaceId.ToString(CultureInfo.InvariantCulture);
            // The refusals the removed method gave, as it gave them (CHostInterface.php 7.4:296-301).
            if (!current.TryGetValue(id, out JsonElement row)) throw ZabbixEmulation.NoPermissions("hostinterface.update");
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

    private partial async Task<IReadOnlyList<ZabbixHostInterfaceId>> DeleteEmulatedAsync(IEnumerable<ZabbixHostInterfaceId> ids, Version server, CancellationToken cancellationToken)
    {
        List<ulong> deleted = [.. ids.Select(id => id.Value)];
        if (deleted.Count == 0) throw Refused("hostinterface.delete", "Empty input parameter.");
        List<string> doomed = [.. deleted.Select(id => id.ToString(CultureInfo.InvariantCulture))];
        Dictionary<string, JsonElement> current = await EditableAsync(doomed, ["interfaceid", "hostid"], cancellationToken).ConfigureAwait(false);
        if (doomed.Exists(id => !current.ContainsKey(id))) throw ZabbixEmulation.NoPermissions("hostinterface.delete");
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
        return [.. deleted];
    }

    private partial async Task<IReadOnlyList<ZabbixHostInterfaceId>> MassAddEmulatedAsync(ZabbixHostInterfaceMassAddRequest request, Version server, CancellationToken cancellationToken)
    {
        List<string> hosts = [];
        foreach (ZabbixHostInterfaceMassAddHostRequest host in request.Hosts ?? [])
        {
            if (host.HostId is { } id) hosts.Add(id.ToString(CultureInfo.InvariantCulture));
        }

        HashSet<ulong> before = await InterfaceIdsAsync(hosts, cancellationToken).ConfigureAwait(false);
        // host.massadd takes hostinterface.massadd's request as it is: the hosts and the interfaces to create on each.
        JsonObject add = ZabbixEmulation.Object(request, ZabbixApiJson.Default.ZabbixHostInterfaceMassAddRequest);
        JsonObject[] interfaces = add["interfaces"] is JsonArray asked ? [.. asked.OfType<JsonObject>()] : [];
        await ZabbixEmulation.SendAsync(Transport, "host.massadd", add, cancellationToken).ConfigureAwait(false);
        // what each host gained of what was asked, as a create attributes it (another writer's new interface isn't this call's)
        ILookup<string, (ulong Id, string Key)> gained = await GainedAsync(hosts, before, cancellationToken).ConfigureAwait(false);
        return [.. hosts.Distinct(StringComparer.Ordinal).SelectMany(host => Attribute(host, interfaces, gained[host])).Order()];
    }

    private partial async Task<IReadOnlyList<ZabbixHostInterfaceId>> MassRemoveEmulatedAsync(ZabbixHostInterfaceMassRemoveRequest request, Version server, CancellationToken cancellationToken)
    {
        List<string> hosts = [.. request.HostIds.Select(id => id.ToString(CultureInfo.InvariantCulture))];
        HashSet<ulong> before = await InterfaceIdsAsync(hosts, cancellationToken).ConfigureAwait(false);
        // host.massremove takes hostinterface.massremove's request as it is: the hosts and the interfaces to match on them.
        await ZabbixEmulation.SendAsync(Transport, "host.massremove", ZabbixEmulation.Object(request, ZabbixApiJson.Default.ZabbixHostInterfaceMassRemoveRequest), cancellationToken).ConfigureAwait(false);
        HashSet<ulong> after = await InterfaceIdsAsync(hosts, cancellationToken).ConfigureAwait(false);
        return [.. before.Where(id => !after.Contains(id)).Order()];
    }

    // The interfaces the hosts have that they hadn't before the write, each with what tells it apart: its type, address
    // and port, as hostinterface.get reads them.
    private async Task<ILookup<string, (ulong Id, string Key)>> GainedAsync(IReadOnlyList<string> hosts, HashSet<ulong> before, CancellationToken cancellationToken)
    {
        if (hosts.Count == 0) return Array.Empty<(string Host, ulong Id, string Key)>().ToLookup(row => row.Host, row => (row.Id, row.Key), StringComparer.Ordinal);
        var output = new JsonArray("interfaceid", "hostid", "type", "ip", "dns", "port");
        JsonElement found = await ZabbixEmulation.SendAsync(Transport, InterfaceGet, new JsonObject { ["hostids"] = Ids(hosts), ["output"] = output }, cancellationToken).ConfigureAwait(false);
        var gained = new List<(string Host, ulong Id, string Key)>();
        foreach (JsonElement row in ZabbixEmulation.Rows(found, InterfaceGet))
        {
            ulong id = ZabbixEmulation.Id(row, "interfaceid", InterfaceGet);
            if (before.Contains(id)) continue;
            string key = Key(ZabbixEmulation.Text(row, "type", InterfaceGet), ZabbixEmulation.Text(row, "ip", InterfaceGet), ZabbixEmulation.Text(row, "dns", InterfaceGet), ZabbixEmulation.Text(row, "port", InterfaceGet));
            gained.Add((ZabbixEmulation.Text(row, "hostid", InterfaceGet), id, key));
        }
        return gained.OrderBy(row => row.Id).ToLookup(row => row.Host, row => (row.Id, row.Key), StringComparer.Ordinal);
    }

    /// <summary>
    /// The ids of the interfaces a write created on one host, in the order asked: each new interface whose type, address
    /// and port are an asked one's, in the order the server numbered them (<c>DB::insert</c> numbers a
    /// <c>host.massadd</c>'s rows in the order sent). A new interface that matches none is another writer's and isn't
    /// this call's. Where the new interfaces of one type, address and port aren't exactly the ones asked for (one went
    /// missing, or someone added an identical one), the call can't tell which are its own, and says so, after its write.
    /// </summary>
    private static ulong[] Attribute(string host, IReadOnlyList<JsonObject> asked, IEnumerable<(ulong Id, string Key)> gained)
    {
        Dictionary<string, Queue<ulong>> created = gained.GroupBy(row => row.Key, StringComparer.Ordinal)
            .ToDictionary(same => same.Key, same => new Queue<ulong>(same.Select(row => row.Id)), StringComparer.Ordinal);
        string[] wanted = [.. asked.Select(Key)];
        foreach (IGrouping<string, string> same in wanted.GroupBy(key => key, StringComparer.Ordinal))
        {
            int found = created.TryGetValue(same.Key, out Queue<ulong>? ids) ? ids.Count : 0;
            if (found != same.Count())
                throw new InvalidOperationException($"Host {host} was written to, but gained {found} interfaces of one type, address and port where {same.Count()} were asked for: another change to its interfaces landed at the same time.");
        }
        return [.. wanted.Select(key => created[key].Dequeue())];
    }

    // An interface told apart by its type, address and port: as a request writes them, and as hostinterface.get reads them.
    private static string Key(JsonObject request) => Key(Text(request["type"]), Text(request["ip"]), Text(request["dns"]), Text(request["port"]));

    private static string Key(string type, string ip, string dns, string port) => string.Join('\n', type, ip, dns, port);

    // A request field's text, a number as its digits; a field the request left out is the empty text the server stores.
    private static string Text(JsonNode? value)
        => value is null ? string.Empty : value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();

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

    // ZBX_API_ERROR_PARAMETERS, as JSON-RPC answers it (CJsonRpc.php 7.4:235): the code and text of the removed method's own
    // refusal of its parameters. An interface the caller may not change, or that does not exist, is ZabbixEmulation.NoPermissions.
    private static ZabbixApiException Refused(string method, string detail) => new(-32602, "Invalid params.", detail, method);
}
