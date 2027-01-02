// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlazorConsole.Management;

/// <summary>
/// The agents and proxies a person set up on the page, in a file of this user's. Until there is
/// one, they are those of the <c>Components</c> section of the application's configuration.
/// </summary>
public sealed class SettingsFile(IConfiguration configuration)
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Gets where the file is: <c>SettingsFile</c> in the configuration, or a file in this user's
    /// application data.
    /// </summary>
    public string Path { get; } = configuration["SettingsFile"] ?? System.IO.Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify),
        "community-zabbix-samples",
        "blazor-console.json");

    /// <summary>Reads the settings.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The saved settings, or the configuration's.</returns>
    /// <exception cref="InvalidDataException">The file isn't one this application
    /// wrote.</exception>
    public async Task<IReadOnlyList<ComponentSettings>> ReadAsync(
        CancellationToken cancellationToken)
    {
        if (!File.Exists(Path))
            return configuration.GetSection("Components").Get<List<ComponentSettings>>() ?? [];
        try
        {
            await using FileStream file = File.OpenRead(Path);
            return await JsonSerializer.DeserializeAsync<List<ComponentSettings>>(
                file,
                s_json,
                cancellationToken)
                ?? throw new InvalidDataException($"The settings file {Path} is empty.");
        }
        catch (JsonException unreadable)
        {
            throw new InvalidDataException(
                $"The settings file {Path} can't be read: {unreadable.Message}",
                unreadable);
        }
    }

    /// <summary>Saves the settings. A crash part-way leaves the old file whole.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>A task that ends when the file is written.</returns>
    public async Task WriteAsync(IEnumerable<ComponentSettings> settings)
    {
        Directory.CreateDirectory(
            System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        string written = Path + ".new";
        await File.WriteAllTextAsync(written, JsonSerializer.Serialize(settings, s_json));
        File.Move(written, Path, overwrite: true);
    }
}
