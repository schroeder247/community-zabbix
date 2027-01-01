// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

using System.Globalization;
using System.Text.Json;

namespace Community.Zabbix.Items;

public sealed partial class ZabbixFileSystemItems
{
    // Linux vfs_dev_get. /sys/class/block resolves to the same kernel objects as /sys/dev/block/<major>:<minor>.
    private string DeviceGet(ZabbixItemKey key)
    {
        ZabbixItemSet.AtMost(key, 2);
        if (!_files.IsLinux) throw ZabbixItemException.NotOnThisSystem("Linux");
        string mode = ZabbixItemSet.Parameter(key, 0);
        if (mode.Length == 0) mode = "disks";
        if (mode is not ("disks" or "devices" or "disk_stats" or "device_stats")) throw ZabbixItemException.InvalidParameter(0);
        var pattern = ZabbixItemSet.Pattern(key, 1);
        if (!_files.DirectoryExists("/sys/class/block")) throw new ZabbixItemException("The block devices cannot be listed: /sys/class/block does not exist.");
        var devices = new List<(string Name, string Type)>();
        foreach (string name in BlockLinks().Order(StringComparer.Ordinal))
        {
            if (pattern is not null && !pattern.IsMatch(name)) continue;
            string? type = DeviceType(name);
            if (type is "disk" or "rom" || mode == "device_stats" && type == "partition") devices.Add((name, type));
        }
        var ids = DeviceIds();
        return ZabbixItemSet.Json(json =>
        {
            json.WriteStartObject();
            json.WriteStartArray("config");
            foreach ((string name, string type) in devices)
                WriteDevice(json, name, type, mode, ids[name]);
            json.WriteEndArray();
            if (mode is "disk_stats" or "device_stats")
            {
                json.WriteStartArray("values");
                foreach ((string name, _) in devices) WriteStatistics(json, name);
                json.WriteEndArray();
            }
            json.WriteEndObject();
        });
    }

    private string? DeviceType(string name)
        => _files.TryReadAllText($"/sys/class/block/{name}/uevent")?.Split('\n')
            .FirstOrDefault(static line => line.StartsWith("DEVTYPE=", StringComparison.Ordinal))?["DEVTYPE=".Length..];

    private ILookup<string, string> DeviceIds()
    {
        string directory = _files.Resolve("/dev/disk/by-id");
        IEnumerable<string> links = Directory.Exists(directory) ? Directory.EnumerateFiles(directory) : [];
        return links.Order(StringComparer.Ordinal).ToLookup(
            static link => Path.GetFileName(ZabbixHostFiles.LinkTarget(link)) ?? string.Empty,
            static link => Path.GetFileName(link), StringComparer.Ordinal);
    }

    private void WriteDevice(Utf8JsonWriter json, string name, string type, string mode, IEnumerable<string> ids)
    {
        string root = "/sys/class/block/" + name + "/";
        string? Read(string file) => _files.TryReadAllText(root + file)?.Trim();
        void Number(string field, string file, ulong scale)
        {
            if (ulong.TryParse(Read(file), NumberStyles.None, CultureInfo.InvariantCulture, out ulong value))
                json.WriteNumber(field, value * scale);
        }
        json.WriteStartObject();
        json.WriteString("name", name);
        string model = Read("device/model") ?? string.Empty;
        // Prefer a by-id link containing the normalized leading model, otherwise the first ordinal link.
        int length = 0;
        while (length < model.Length && (char.IsAsciiLetterOrDigit(model[length]) || model[length] is '.' or ' ')) length++;
        string prefix = model[..length].Replace(' ', '_');
        string? id = null;
        foreach (string candidate in ids)
        {
            id ??= candidate;
            if (!candidate.Contains(prefix, StringComparison.Ordinal)) continue;
            id = candidate;
            break;
        }
        if (id is not null) json.WriteString("devid", id);
        json.WriteString("type", type);
        if (mode == "devices")
        {
            json.WriteStartObject("partitions");
            foreach (string part in _files.Directories(root).Order(StringComparer.Ordinal))
                if (_files.Exists(root + part + "/partition")) Number(part, part + "/size", 512);
            json.WriteEndObject();
        }
        else
        {
            Number("size_bytes", "size", 512);
            if (mode == "disks")
            {
                json.WriteString("path", "/dev/" + name);
                if (model.Length > 0) json.WriteString("model", model);
                if (Read("device/serial") is { } serial) json.WriteString("serial", serial);
                if (Read("device/wwid") is { } wwn) json.WriteString("wwn", wwn);
                Number("logical_block_size", "queue/logical_block_size", 1);
                Number("physical_block_size", "queue/physical_block_size", 1);
            }
        }
        json.WriteEndObject();
    }

    private void WriteStatistics(Utf8JsonWriter json, string name)
    {
        json.WriteStartObject();
        json.WriteString("name", name);
        if (_files.TryReadAllText($"/sys/class/block/{name}/stat") is { } raw)
        {
            string[] stats = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            void Write(int index, string field, ulong scale)
            {
                if (index < stats.Length && ulong.TryParse(stats[index], NumberStyles.None, CultureInfo.InvariantCulture, out ulong value))
                    json.WriteNumber(field, value * scale);
            }
            json.WriteStartObject("stats");
            Write(0, "reads_completed", 1);
            Write(2, "bytes_read", 512);
            Write(4, "writes_completed", 1);
            Write(6, "bytes_written", 512);
            Write(10, "io_time_ms", 1);
            json.WriteEndObject();
        }
        json.WriteEndObject();
    }
}
