// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Generator;

/// <summary>
/// Which id type an id field takes (docs/adr/0034-typed-ids.md): its object's own (<c>hostid</c> on a host's records,
/// requests and get), the object an owner's reference names (a template's <c>groupid</c>), the object <c>references</c> or
/// <c>idTypes</c> names (<c>hostid</c>, <c>itemid</c>); none, so a <see cref="ulong"/>, when nothing names one.
/// </summary>
internal sealed class ZabbixIdTypes
{
    private readonly Dictionary<string, string> _types = new(StringComparer.Ordinal);     // object -> ZabbixHostId
    private readonly Dictionary<string, string> _own = new(StringComparer.Ordinal);       // object -> its own id's wire (hostid)
    private readonly Dictionary<string, string> _named = new(StringComparer.Ordinal);     // id wire -> object
    private readonly Dictionary<(string Owner, string Wire), string> _owned = [];        // (owner, id wire) -> object
    private readonly Dictionary<string, string> _fields = new(StringComparer.Ordinal);    // Record.wire -> object

    public ZabbixIdTypes(ApiDescription api)
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (IdTypeFact fact in api.IdTypes)
        {
            switch (fact.Kind)
            {
                case "object": _types[fact.Key] = "Zabbix" + fact.Value + "Id"; break;
                case "alias": aliases[fact.Key] = fact.Value; break;
                case "id": _named[fact.Key] = fact.Value; break;
                case "field": _fields[fact.Key] = fact.Value; break;
            }
        }
        foreach (IdReference reference in api.References)
        {
            if (reference.Owner is null) _named[reference.Wire] = reference.Object;
            else _owned[(reference.Owner, reference.Wire)] = reference.Object;
        }
        Dictionary<string, TypeDescription> types = api.Types.ToDictionary(t => t.Name, StringComparer.Ordinal);
        foreach (ServiceDescription service in api.Services)
        {
            if (service.Model is not { } model || !types.TryGetValue(model, out TypeDescription? read)) continue;
            if (!_types.ContainsKey(service.Object) && !aliases.ContainsKey(service.Object)) continue;
            if (ZabbixCmdletEmitter.EntityIdField(service, read) is { Kind: "id" } own) _own[service.Object] = own.Wire;
        }
        foreach (KeyValuePair<string, string> alias in aliases)
            if (_types.TryGetValue(alias.Value, out string? type)) _types[alias.Key] = type;
    }

    /// <summary>Every object's id type, by object: what the models emit, one struct each.</summary>
    public IEnumerable<(string Object, string Type)> Declared
        => _types.Where(t => !_types.Any(other => other.Value == t.Value && string.CompareOrdinal(other.Key, t.Key) < 0)).Select(t => (t.Key, t.Value));

    /// <summary>The id type of <paramref name="apiObject"/>'s own ids; <see langword="null"/> when it has none.</summary>
    /// <param name="apiObject">The API object.</param>
    public string? Of(string? apiObject) => apiObject is not null && _types.TryGetValue(apiObject, out string? type) ? "global::Community.Zabbix." + type : null;

    /// <summary>The id type a field of <paramref name="apiObject"/>'s records takes, qualified; <see langword="null"/> for a <see cref="ulong"/>.</summary>
    /// <param name="apiObject">The object the record belongs to; <see langword="null"/> for a record of none.</param>
    /// <param name="wire">The field's wire name, singular or plural (<c>hostid</c>, <c>hostids</c>).</param>
    /// <param name="record">The record's name, for an id field <c>idTypes.fields</c> names; <see langword="null"/> when it has none.</param>
    public string? ClrType(string? apiObject, string? wire, string? record = null)
    {
        if (wire is null) return null;
        if (record is not null && _fields.TryGetValue(record + "." + wire, out string? field)) return Of(field);
        string id = wire.EndsWith("ids", StringComparison.Ordinal) ? wire[..^1] : wire;
        if (apiObject is not null)
        {
            if (_own.TryGetValue(apiObject, out string? own) && own == id) return Of(apiObject);
            if (_owned.TryGetValue((apiObject, id), out string? owned)) return Of(owned);
        }
        return _named.TryGetValue(id, out string? named) ? Of(named) : null;
    }
}
