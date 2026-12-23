// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Community.Zabbix.Analyzers;

/// <summary>
/// Reports a use of an SDK member the Zabbix server a project names cannot serve: one
/// <c>[ZabbixSupported("8.0")]</c> says arrived after it (ZBX2001), or one <c>[ZabbixUnsupported("7.4")]</c> says is
/// gone from it on (ZBX2002). The project names its server with the MSBuild property <c>ZabbixServerVersion</c>
/// (<c>major.minor</c>); with none it reports nothing.
/// </summary>
/// <remarks>
/// The model is the platform compatibility analyzer's (CA1416): a member, its type or an outer type the caller is in
/// that carries <c>[ZabbixSupported]</c> of the same version or later says the code only runs against such a server,
/// and <c>[ZabbixUnsupported]</c> of the same version or earlier that it only runs against older ones, so neither is
/// reported there. The SDK checks the connected server's version before sending in any case
/// (<c>ZabbixVersionException</c>); this moves the mismatch the project already knows about to compile time.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ZabbixVersionAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The MSBuild property, made visible to the compiler by the package's props.</summary>
    internal const string Property = "build_property.ZabbixServerVersion";

    private const string Category = "Compatibility";

    private const string Help = "https://github.com/schroeder247/community-zabbix/blob/main/docs/analyzer-diagnostics.md#";

    /// <summary>ZBX2001: a member arrived in a later Zabbix version than the project targets.</summary>
    internal static readonly DiagnosticDescriptor s_notYetSupported = new(
        "ZBX2001", "A member arrived in a later Zabbix version than the project targets",
        "'{0}' needs Zabbix {1} or later; this project targets Zabbix {2} (ZabbixServerVersion)", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "The member carries [ZabbixSupported] with a version after the project's ZabbixServerVersion: the server refuses it, and the SDK throws ZabbixVersionException before sending. Raise ZabbixServerVersion, or mark the calling member [ZabbixSupported] with that version when only newer servers reach it.",
        Help + "zbx2001");

    /// <summary>ZBX2002: a member is gone in the Zabbix version the project targets.</summary>
    internal static readonly DiagnosticDescriptor s_noLongerSupported = new(
        "ZBX2002", "A member is gone in the Zabbix version the project targets",
        "'{0}' is gone from Zabbix {1} on; this project targets Zabbix {2} (ZabbixServerVersion){3}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "The member carries [ZabbixUnsupported] with a version at or before the project's ZabbixServerVersion: the server no longer has it, and the SDK throws ZabbixVersionException before sending. Use what the message names, or mark the calling member [ZabbixUnsupported] with that version when only older servers reach it.",
        Help + "zbx2002");

    /// <summary>ZBX2003: the property is not a version.</summary>
    internal static readonly DiagnosticDescriptor s_invalidVersion = new(
        "ZBX2003", "ZabbixServerVersion is not a Zabbix version",
        "ZabbixServerVersion '{0}' is not a Zabbix version such as 7.0 or 8.0; nothing is checked against it", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
        "The MSBuild property ZabbixServerVersion names the Zabbix server the project talks to, as major.minor (a patch is ignored).",
        Help + "zbx2003", WellKnownDiagnosticTags.CompilationEnd);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [s_notYetSupported, s_noLongerSupported, s_invalidVersion];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        if (context is null) throw new System.ArgumentNullException(nameof(context));
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (!start.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(Property, out string? written) || string.IsNullOrWhiteSpace(written))
            {
                return;
            }
            if (TryParse(written, out Version? target) is false)
            {
                start.RegisterCompilationEndAction(end => end.ReportDiagnostic(Diagnostic.Create(s_invalidVersion, Location.None, written.Trim())));
                return;
            }
            INamedTypeSymbol? supported = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixSupportedAttribute");
            INamedTypeSymbol? unsupported = start.Compilation.GetTypeByMetadataName("Community.Zabbix.ZabbixUnsupportedAttribute");
            if (supported is null && unsupported is null) return;
            var check = new Check(target!, supported, unsupported);
            start.RegisterOperationAction(check.Analyze,
                OperationKind.Invocation, OperationKind.PropertyReference, OperationKind.FieldReference, OperationKind.ObjectCreation,
                OperationKind.MethodReference, OperationKind.EventReference);
        });
    }

    // major.minor, a patch ignored: "7.0", "8.0.1".
    internal static bool TryParse(string? text, out Version? version)
    {
        version = null;
        if (text is null) return false;
        string[] parts = text.Trim().Split('.');
        if (parts.Length is < 2 or > 3) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || (parts.Length == 3 && !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            return false;
        }
        version = new Version(major, minor);
        return true;
    }

    private sealed class Check(Version target, INamedTypeSymbol? supported, INamedTypeSymbol? unsupported)
    {
        public void Analyze(OperationAnalysisContext context)
        {
            ISymbol? used = context.Operation switch
            {
                IInvocationOperation call => call.TargetMethod,
                IPropertyReferenceOperation property => property.Property,
                IFieldReferenceOperation field => field.Field,
                IObjectCreationOperation creation => creation.Constructor,
                IMethodReferenceOperation method => method.Method,
                IEventReferenceOperation @event => @event.Event,
                _ => null,
            };
            if (used is null) return;
            // An attribute's own argument, such as the version written in [ZabbixSupported("8.0")], uses nothing.
            if (context.Operation.Syntax.Parent?.Parent?.Parent is { } attribute && attribute.RawKind == (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.Attribute) return;

            if (Strictest(used, supported, latest: true) is { } since && since.Version > target
                && !(Strictest(context.ContainingSymbol, supported, latest: true) is { } guarded && guarded.Version >= since.Version))
            {
                context.ReportDiagnostic(Diagnostic.Create(s_notYetSupported, context.Operation.Syntax.GetLocation(), Name(used), since.Text, Text(target)));
                return;
            }
            if (Strictest(used, unsupported, latest: false) is { } removed && removed.Version <= target
                && !(Strictest(context.ContainingSymbol, unsupported, latest: false) is { } before && before.Version <= removed.Version))
            {
                string instead = removed.Message is { Length: > 0 } message ? ": " + message : string.Empty;
                context.ReportDiagnostic(Diagnostic.Create(s_noLongerSupported, context.Operation.Syntax.GetLocation(), Name(used), removed.Text, Text(target), instead));
            }
        }

        // The version the symbol, the property or event an accessor belongs to, or a type it is in carries: the latest
        // [ZabbixSupported], since every one of them must hold, or the earliest [ZabbixUnsupported].
        private static (Version Version, string Text, string? Message)? Strictest(ISymbol? symbol, INamedTypeSymbol? attributeType, bool latest)
        {
            if (attributeType is null) return null;
            (Version Version, string Text, string? Message)? found = null;
            for (ISymbol? current = symbol; current is not null && current is not INamespaceSymbol; current = current.ContainingSymbol)
            {
                Consider(current);
                if (current is IMethodSymbol { AssociatedSymbol: { } owner }) Consider(owner);
                if (current is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor) Consider(constructor.ContainingType);
            }
            return found;

            void Consider(ISymbol candidate)
            {
                foreach (AttributeData attribute in candidate.GetAttributes())
                {
                    if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType)) continue;
                    if (attribute.ConstructorArguments.Length == 0 || attribute.ConstructorArguments[0].Value is not string text || !TryParse(text, out Version? version)) continue;
                    string? message = attribute.ConstructorArguments.Length > 1 ? attribute.ConstructorArguments[1].Value as string : null;
                    if (found is null || (latest ? version! > found.Value.Version : version! < found.Value.Version)) found = (version!, text, message);
                }
            }
        }

        private static string Name(ISymbol symbol)
        {
            ISymbol shown = symbol is IMethodSymbol { AssociatedSymbol: { } owner } ? owner
                : symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor ? constructor.ContainingType
                : symbol;
            return shown is INamedTypeSymbol ? shown.Name : shown.ContainingType is { } type ? type.Name + "." + shown.Name : shown.Name;
        }

        private static string Text(Version version) => version.Major.ToString(CultureInfo.InvariantCulture) + "." + version.Minor.ToString(CultureInfo.InvariantCulture);
    }
}
