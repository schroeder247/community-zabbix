// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Tests.NamespaceProbes;

// Types in a layer namespace below the tests' own root that the namespace rules must report: an exception, a class of
// constants, a verb over a generic builder, and the types a root entry point's handler names. The rules' negative cases
// (DesignConformanceTests.Namespaces.cs) read them with the tests' namespace as the root.

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "A probe that breaks the rule.")]
internal sealed class ProbeLayerException : InvalidOperationException
{
}

internal static class ProbeNames
{
    public const string Meter = "probe";
}

internal static class ProbeBuilderExtensions
{
    extension<TBuilder>(TBuilder builder) where TBuilder : IZabbixItemsBuilder
    {
        public TBuilder AddProbe() => builder;
    }
}

internal sealed class ProbeTask;

internal sealed class ProbeResult;

internal sealed class ProbeOptions;

internal sealed class ProbeRecord;

internal sealed class ProbeRow;

internal sealed class ProbeProgress;

internal sealed class ProbeSeen;
