// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Xml.Linq;

namespace Community.Zabbix.PowerShell.HelpGen;

/// <summary>
/// Writes a generated file only when its content changed, so an unchanged build leaves its timestamp alone and nothing
/// downstream (the output copy's <c>PreserveNewest</c>, docfx, an editor) sees a change that is not one.
/// </summary>
internal static class GeneratedFile
{
    /// <summary>Writes <paramref name="content"/> to <paramref name="path"/> (creating its folder) unless the file already holds exactly it.</summary>
    /// <param name="path">The file.</param>
    /// <param name="content">Its bytes.</param>
    /// <returns><see langword="true"/> when the file was written.</returns>
    public static bool Write(string path, ReadOnlySpan<byte> content)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) return false;
        File.WriteAllBytes(path, content);
        return true;
    }

    /// <summary>Writes <paramref name="text"/> as UTF-8 without a byte order mark (<see cref="File.WriteAllText(string, string?)"/>'s encoding).</summary>
    /// <param name="path">The file.</param>
    /// <param name="text">Its text.</param>
    /// <returns><see langword="true"/> when the file was written.</returns>
    public static bool Write(string path, string text) => Write(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text));

    /// <summary>Writes <paramref name="document"/> as UTF-8 with a byte order mark and an <c>encoding="utf-8"</c> declaration.</summary>
    /// <param name="path">The file.</param>
    /// <param name="document">Its XML.</param>
    /// <returns><see langword="true"/> when the file was written.</returns>
    public static bool Write(string path, XDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, Encoding.UTF8)) document.Save(writer);
        return Write(path, stream.ToArray());
    }

    /// <summary>
    /// Writes <paramref name="files"/> into <paramref name="directory"/>, each only when its text changed, and deletes every
    /// other file there that <paramref name="pattern"/> matches, so the folder holds these files and no other, each under
    /// its name as given.
    /// </summary>
    /// <remarks>
    /// The other files go first, each named as the folder spells it. Where the file system ignores case (Windows, macOS),
    /// a file renamed only in case (<c>Get-ZbxHaNode.md</c> to <c>Get-ZbxHANode.md</c>) is the same file as the old one, and
    /// a write would keep the old spelling: deleted first, it is written afresh under the new one. Deleted after the
    /// writes, it would take the page just written with it.
    /// </remarks>
    /// <param name="directory">The folder, created when missing.</param>
    /// <param name="pattern">The files the folder holds only these of (<c>*.md</c>).</param>
    /// <param name="files">Each file's name in the folder and its text.</param>
    /// <returns>The number of files.</returns>
    public static int WriteFolder(string directory, string pattern, IEnumerable<(string Name, string Text)> files)
    {
        Directory.CreateDirectory(directory);
        (string Name, string Text)[] all = [.. files];
        var names = new HashSet<string>(all.Select(file => file.Name), StringComparer.Ordinal);
        foreach (string stale in Directory.GetFiles(directory, pattern).Where(path => !names.Contains(Path.GetFileName(path))))
            File.Delete(stale);
        foreach ((string name, string text) in all)
            Write(Path.Combine(directory, name), text);
        return all.Length;
    }
}
