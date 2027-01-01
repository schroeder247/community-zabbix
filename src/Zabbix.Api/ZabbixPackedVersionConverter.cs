// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Community.Zabbix;

/// <summary>
/// A Zabbix release the API packs into one integer, two decimal digits a part, a JSON number or its decimal text (a
/// proxy's <c>version</c>: 70002 is 7.0.2): a <see cref="Version"/> of three numbers. 0 is no version yet (the proxy has
/// not reported one) and reads as <see langword="null"/>; a negative number, a fraction or anything else is a
/// <see cref="JsonException"/>. Owned because the platform has no packed form of a version.
/// </summary>
internal sealed class ZabbixPackedVersionConverter : JsonConverter<Version?>
{
    /// <inheritdoc/>
    public override Version? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        long packed = reader.TokenType switch
        {
            JsonTokenType.Number when reader.TryGetInt64(out long number) => number,
            JsonTokenType.String when long.TryParse(reader.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out long parsed) => parsed,
            _ => -1,
        };
        return ZabbixPackedVersion.TryUnpack(packed, out Version? version)
            ? version
            : throw new JsonException($"A {reader.TokenType} is not a packed Zabbix version: one is a whole number, two digits a part (70002 is 7.0.2).");
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, Version? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is null) writer.WriteNullValue();
        else if (ZabbixPackedVersion.TryPack(value, out long packed)) writer.WriteNumberValue(packed);
        else throw new JsonException($"{value} has no packed Zabbix form: its minor and patch numbers are two digits each.");
    }
}

/// <summary>
/// The packed form of a Zabbix release (<c>ZBX_COMPONENT_VERSION</c>): <c>major * 10000 + minor * 100 + patch</c>, as a
/// proxy's <c>version</c> holds it and a filter on it sends it.
/// </summary>
internal static class ZabbixPackedVersion
{
    /// <summary>The release a packed integer names: <see langword="null"/> for 0, no version.</summary>
    /// <param name="packed">The packed integer.</param>
    /// <param name="version">The version of three numbers, or <see langword="null"/> for 0.</param>
    /// <returns>Whether <paramref name="packed"/> is a packed version: not negative, its major number an <see cref="int"/>.</returns>
    public static bool TryUnpack(long packed, out Version? version)
    {
        version = null;
        if (packed < 0 || packed / 10_000 > int.MaxValue) return false;
        if (packed > 0) version = new Version((int)(packed / 10_000), (int)(packed / 100 % 100), (int)(packed % 100));
        return true;
    }

    /// <summary>The release a packed integer names, for a filter read back.</summary>
    /// <param name="packed">The packed integer.</param>
    /// <returns>The version of three numbers.</returns>
    /// <exception cref="FormatException"><paramref name="packed"/> names no release (0, or negative).</exception>
    public static Version Unpacked(long packed)
        => TryUnpack(packed, out Version? version) && version is not null ? version : throw new FormatException($"{packed} is not a packed Zabbix version.");

    /// <summary>A release packed into one integer; a missing patch is 0.</summary>
    /// <param name="version">The release.</param>
    /// <param name="packed">The packed integer.</param>
    /// <returns>Whether the release has a packed form: its minor and patch numbers are below 100.</returns>
    public static bool TryPack(Version version, out long packed)
    {
        int patch = Math.Max(version.Build, 0);
        packed = (long)version.Major * 10_000 + version.Minor * 100 + patch;
        return version.Minor < 100 && patch < 100;
    }

    /// <summary>A release packed into one integer, for a filter.</summary>
    /// <param name="version">The release.</param>
    /// <returns>The packed integer.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Its minor or patch number has more than two digits.</exception>
    public static long Pack(Version version)
        => TryPack(version, out long packed) ? packed : throw new ArgumentOutOfRangeException(nameof(version), version, "A packed Zabbix version has two digits for its minor and patch numbers.");
}
