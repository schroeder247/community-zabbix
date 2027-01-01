// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using Community.Zabbix;

// Compare the consumer-visible API with the checked-in model. No method is sent to a live server.
internal static class Model
{
    private static string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    private static bool Exists(JsonElement e, Version version) =>
        (!e.TryGetProperty("since", out var first) || version >= Version.Parse(first.GetString()!)) &&
        (!e.TryGetProperty("removed", out var end) || version < Version.Parse(end.GetString()!));

    public static void Verify(string path)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(path));
        var model = json.RootElement;
        var versions = model.GetProperty("versions").EnumerateArray().Select(v => Version.Parse(v.GetString()!)).ToArray();
        var types = model.GetProperty("types").EnumerateArray().ToDictionary(t => Text(t, "name"));
        var names = new HashSet<string>();
        var supported = versions.ToDictionary(v => v, v => 0);
        int getters = 0, fields = 0, gated = 0, unguarded = 0;
        foreach (var service in model.GetProperty("services").EnumerateArray())
        {
            // The public spelling of HA follows ZabbixRespellings.
            var property = Text(service, "property").Replace("HaNodes", "HANodes");
            if (typeof(ZabbixClient).GetProperty(property)?.PropertyType.Name != Text(service, "client").Replace("HaNode", "HANode"))
                throw new InvalidOperationException(property);
            getters++;
            foreach (var row in service.GetProperty("methods").EnumerateArray())
            {
                string name = Text(row, "api");
                var method = ZabbixApiMethod.Parse(name);
                if (!names.Add(name) || !ZabbixApiMethods.All.ContainsKey(method) ||
                    ZabbixApiMethods.IsRead(method) != row.GetProperty("read").GetBoolean() ||
                    ZabbixApiMethods.IsIdempotent(method) != row.GetProperty("idempotent").GetBoolean() ||
                    ZabbixApiMethods.RequiresAuthentication(method) != row.GetProperty("requiresAuthentication").GetBoolean())
                    throw new InvalidOperationException(name);
                foreach (var v in versions)
                {
                    bool expected = Exists(service, v) && Exists(row, v);
                    if (ZabbixApiMethods.Supports(method, v) != expected)
                        throw new InvalidOperationException($"{name} version {v}");
                    try
                    {
                        ZabbixApiMethods.EnsureSupported(method, v);
                        if (!expected) throw new InvalidOperationException($"Missing refusal for {name} on {v}");
                    }
                    catch (ZabbixVersionException) when (!expected) { }
                    if (!expected) continue;
                    supported[v]++;

                    string parameter = Text(row, "parameters");
                    if (!parameter.Contains("object:") || !types.TryGetValue(parameter.Split(':')[^1], out var record))
                        continue;
                    foreach (var field in record.GetProperty("fields").EnumerateArray())
                    {
                        string wire = Text(field, "wire");
                        bool present = Exists(field, v);
                        bool actual = ZabbixApiMethods.SupportsField(method, wire, v);
                        fields++;
                        if (!actual) gated++;
                        if (present && !actual) throw new InvalidOperationException($"{name}.{wire} refused on {v}");
                        if (present || !actual) continue;
                        if (Text(record, "role") == "get" || (field.TryGetProperty("refused", out var refused) && refused.GetBoolean()))
                            throw new InvalidOperationException($"{name}.{wire} missing field gate on {v}");
                        unguarded++;
                    }
                }
            }
        }
        if (names.Count != ZabbixApiMethods.All.Count) throw new InvalidOperationException("Extra runtime methods");
        Console.WriteLine($"{getters} getters, {names.Count} methods, {names.Count * versions.Length} method/version checks");
        foreach (var pair in supported) Console.WriteLine($"Supported on {pair.Key}: {pair.Value}");
        Console.WriteLine($"Top-level field/version cases: {fields}, gated: {gated}, outside span and left to server: {unguarded}");
        Console.WriteLine($"Unknown method allowed by Supports: {ZabbixApiMethods.Supports(ZabbixApiMethod.Parse("example.custom"), versions[0])}");
    }
}
