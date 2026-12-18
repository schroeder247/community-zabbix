// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Community.Zabbix.Tests;

/// <summary>
/// The assemblies a test compiles against. <c>MetadataReference.CreateFromFile</c> reads a whole assembly into the
/// native heap and frees it only when the collector finalizes the reference (its own remarks say so). The collector
/// counts none of that memory, so it saw no reason to run while the compilations against the platform's assemblies
/// copied them, well over 100 MB a compilation; on Linux the test process grew past the memory a container gives it.
/// Here an installed assembly is opened once and every compilation shares it, and a file a test built is held in the
/// managed heap, where the collector sees it, and leaves the file free to delete (tests/BannedSymbols.txt bans the
/// copying call everywhere else).
/// </summary>
internal static class MetadataReferences
{
    private static readonly ConcurrentDictionary<string, Lazy<AssemblyMetadata>> Installed = new(StringComparer.Ordinal);

    /// <summary>An assembly that outlives the test run (the framework's, the test's own): opened once, then shared.</summary>
    public static PortableExecutableReference Shared(string path)
        => Installed.GetOrAdd(path, file => new Lazy<AssemblyMetadata>(() => AssemblyMetadata.CreateFromFile(file))).Value.GetReference(filePath: path);

    /// <summary>The assemblies the test process runs on, the trusted platform assemblies, shared.</summary>
    public static IEnumerable<PortableExecutableReference> Platform(Func<string, bool> include)
        => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(include)
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(Shared);

    /// <summary>An assembly a test built and may delete: its bytes in the managed heap, the file left closed.</summary>
    public static PortableExecutableReference Built(string path)
        => MetadataReference.CreateFromImage(ImmutableArray.Create(File.ReadAllBytes(path)), filePath: path);
}
