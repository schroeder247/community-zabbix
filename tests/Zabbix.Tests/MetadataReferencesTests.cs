// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace Community.Zabbix.Tests;

/// <summary>
/// The references the tests compile against: an installed assembly is opened once for the whole run, not copied into
/// the native heap per compilation, and an assembly a test built can be deleted once it is referenced.
/// </summary>
public sealed class MetadataReferencesTests
{
    [Fact]
    public void An_installed_assembly_is_opened_once_and_every_compilation_shares_it()
    {
        string coreLibrary = typeof(object).Assembly.Location;

        PortableExecutableReference first = MetadataReferences.Shared(coreLibrary);
        PortableExecutableReference second = MetadataReferences.Shared(coreLibrary);

        // Each reference holds a copy of the metadata object; the image under it, which the id names, is the one opened.
        Assert.Same(first.GetMetadata().Id, second.GetMetadata().Id);
        Assert.Equal(coreLibrary, second.FilePath);
    }

    [Fact]
    public void Every_platform_assembly_a_compilation_takes_is_the_shared_one()
    {
        PortableExecutableReference[] platform = [.. MetadataReferences.Platform(_ => true)];

        Assert.Contains(platform, reference => reference.FilePath == typeof(object).Assembly.Location);
        Assert.All(platform, reference => Assert.Same(MetadataReferences.Shared(reference.FilePath!).GetMetadata().Id, reference.GetMetadata().Id));
    }

    [Fact]
    public void An_assembly_a_test_built_is_referenced_and_can_then_be_deleted()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("zbx-references-");
        try
        {
            string library = Path.Combine(folder.FullName, "Library.dll");
            Emit("Library", "namespace Library; public static class Answer { public static int Value => 42; }", [], library);

            PortableExecutableReference built = MetadataReferences.Built(library);
            File.Delete(library);
            EmitResult user = Emit("User", "namespace User; public static class Reads { public static int Value => Library.Answer.Value; }", [built],
                Path.Combine(folder.FullName, "User.dll"));

            Assert.False(File.Exists(library));
            Assert.True(user.Success, string.Join(Environment.NewLine, user.Diagnostics));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static EmitResult Emit(string name, string source, MetadataReference[] references, string path)
    {
        EmitResult result = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)],
            [.. MetadataReferences.Platform(_ => true).Where(reference => Path.GetFileName(reference.FilePath) == "System.Runtime.dll" || reference.FilePath == typeof(object).Assembly.Location), .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(path);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result;
    }
}
