// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Community.Zabbix.Generator;

/// <summary>
/// Suppresses the generated API's own obsoletion ids (<c>ZBX1001</c>, <c>ZBX1002</c>) in System.Text.Json's generated
/// serializer, and nowhere else. That generator reads and writes every member of the records it serializes, a deprecated
/// field too, which the SDK sends where the server takes it; its output switches off <c>CS0618</c> alone, not an
/// <c>[Obsolete]</c>'s <c>DiagnosticId</c>. Neither a <c>#pragma</c> nor an <c>.editorconfig</c> severity reaches a
/// source-generated tree (measured), and a project-wide <c>NoWarn</c> would silence the ids in hand-written code too, so
/// a suppressor, which sees each diagnostic with its tree, keeps the switch to the generator's output.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ZabbixGeneratedJsonSuppressor : DiagnosticSuppressor
{
    private const string JsonGenerator = "System.Text.Json.SourceGeneration";
    private const string Justification = "System.Text.Json's generated serializer reads and writes a deprecated field the SDK still sends.";

    private static readonly SuppressionDescriptor s_obsoleteField = new("ZBXS1001", "ZBX1001", Justification);
    private static readonly SuppressionDescriptor s_obsoleteMember = new("ZBXS1002", "ZBX1002", Justification);

    /// <inheritdoc/>
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } = ImmutableArray.Create(s_obsoleteField, s_obsoleteMember);

    /// <inheritdoc/>
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (Diagnostic diagnostic in context.ReportedDiagnostics)
        {
            if (diagnostic.Location.SourceTree?.FilePath is not { } path || path.IndexOf(JsonGenerator, StringComparison.Ordinal) < 0) continue;
            SuppressionDescriptor? descriptor = diagnostic.Id switch
            {
                "ZBX1001" => s_obsoleteField,
                "ZBX1002" => s_obsoleteMember,
                _ => null,
            };
            if (descriptor is not null) context.ReportSuppression(Suppression.Create(descriptor, diagnostic));
        }
    }
}
