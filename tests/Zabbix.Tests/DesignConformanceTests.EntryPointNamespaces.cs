// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.Tests.Conformance;

namespace Community.Zabbix.Tests;

/// <summary>
/// The listener's types a caller names are in the root namespace (ADR 0019 §3). The listening namespace keeps only the
/// types a handler receives as its parameters: a lambda doesn't name them, so they need no <c>using</c>.
/// </summary>
public sealed partial class DesignConformanceTests
{
    [Fact]
    public void Only_the_types_a_handler_receives_stay_in_the_listening_namespace()
    {
        string[] listening = [.. Libraries.PublicTypes
            .Where(type => type.Namespace == "Community.Zabbix.Listening")
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(["ZabbixConversationContext", "ZabbixRequest"], listening);
    }
}
