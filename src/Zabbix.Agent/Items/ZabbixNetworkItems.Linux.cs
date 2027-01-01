// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

using System.Globalization;
using System.Text.Json;

namespace Community.Zabbix.Items;

public sealed partial class ZabbixNetworkItems
{
    // Linux net_if_get. Keep both arrays in the same order and take one snapshot of each counter.
    private string InterfaceGet(ZabbixItemKey key)
    {
        ZabbixItemSet.AtMost(key, 1);
        if (!_files.IsLinux) throw ZabbixItemException.NotOnThisSystem("Linux");
        var pattern = ZabbixItemSet.Pattern(key, 0);
        var interfaces = ProcNetDev().Where(pair => pattern is null || pattern.IsMatch(pair.Key)).ToArray();
        return ZabbixItemSet.Json(json =>
        {
            json.WriteStartObject();
            json.WriteStartArray("config");
            foreach ((string name, _) in interfaces) WriteInterface(json, name, null);
            json.WriteEndArray();
            json.WriteStartArray("values");
            foreach ((string name, ulong[] counters) in interfaces) WriteInterface(json, name, counters);
            json.WriteEndArray();
            json.WriteEndObject();
        });
    }

    private void WriteInterface(Utf8JsonWriter json, string name, ulong[]? counters)
    {
        string root = "/sys/class/net/" + name + "/";
        string? Read(string file) => _files.TryReadAllText(root + file)?.TrimEnd('\n');
        void Text(string field, string file)
        {
            if (Read(file) is { Length: > 0 } text) json.WriteString(field, text);
        }
        void Number(string field)
        {
            if (ulong.TryParse(Read(field), NumberStyles.None, CultureInfo.InvariantCulture, out ulong value))
                json.WriteNumber(field, value);
        }
        json.WriteStartObject();
        json.WriteString("name", name);
        Text("ifalias", "ifalias");
        Text("mac", "address");
        Number("carrier");
        if (counters is null)
        {
            string device = _files.Resolve(root + "device");
            bool physical = Directory.Exists(device) && !Directory.EnumerateFileSystemEntries(device, "virtfn*").Any();
            json.WriteString("type", Read("type") == "772" ? "loopback" : physical ? "physical" : "virtual");
            Number("speed");
            Text("duplex", "duplex");
            if (Read("flags") is { } flags && ulong.TryParse(flags.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? flags.AsSpan(2) : flags.AsSpan(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong bits))
                json.WriteString("administrative_state", (bits & 1) != 0 ? "up" : "down");
            Text("operational_state", "operstate");
        }
        else
        {
            Number("carrier_changes");
            Number("carrier_up_count");
            Number("carrier_down_count");
            WriteCounters(json, "in", counters.AsSpan(0, 8),
                ["bytes", "packets", "errors", "dropped", "overruns", "frame", "compressed", "multicast"]);
            WriteCounters(json, "out", counters.AsSpan(8, 8),
                ["bytes", "packets", "errors", "dropped", "overruns", "collisions", "carrier", "compressed"]);
        }
        json.WriteEndObject();
    }

    private static void WriteCounters(Utf8JsonWriter json, string group, ReadOnlySpan<ulong> values, ReadOnlySpan<string> fields)
    {
        json.WriteStartObject(group);
        for (int i = 0; i < fields.Length; i++) json.WriteNumber(fields[i], values[i]);
        json.WriteEndObject();
    }
}
