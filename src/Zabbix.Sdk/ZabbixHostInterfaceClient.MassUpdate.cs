// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Community.Zabbix;

public partial class ZabbixHostInterfaceClient
{
    private partial async Task<IReadOnlyList<ZabbixHostInterfaceId>> ReplaceHostInterfacesEmulatedAsync(ZabbixHostInterfaceReplaceHostInterfacesRequest request, Version server, CancellationToken cancellationToken)
    {
        string host = (request.HostId ?? throw new ArgumentException("A replacehostinterfaces request must name its hostid.", nameof(request))).ToString(CultureInfo.InvariantCulture);
        JsonObject body = ZabbixEmulation.Fields(ZabbixEmulation.Object(request, ZabbixApiJson.Default.ZabbixHostInterfaceReplaceHostInterfacesRequest));
        // Each element is cast to JsonNode: a collection expression of JsonObject binds JsonArray.Add<T>, which needs
        // unreferenced and dynamic code, and the library's analyzer doesn't see the lowered call (the AOT probe's publish does).
        JsonArray update = [(JsonNode)new JsonObject { ["hostid"] = host, ["interfaces"] = body["interfaces"]?.DeepClone() ?? new JsonArray() }];
        await ZabbixEmulation.SendAsync(Transport, "host.update", update, cancellationToken).ConfigureAwait(false);
        // replacehostinterfaces answered with the interfaces' ids; host.update answers with the host's, so read them back.
        JsonElement found = await ZabbixEmulation.SendAsync(Transport, "hostinterface.get", new JsonObject { ["hostids"] = new JsonArray(host), ["output"] = new JsonArray("interfaceid") }, cancellationToken).ConfigureAwait(false);
        return [.. ZabbixEmulation.Rows(found, "hostinterface.get").Select(row => ZabbixEmulation.Id(row, "interfaceid", "hostinterface.get"))];
    }
}
