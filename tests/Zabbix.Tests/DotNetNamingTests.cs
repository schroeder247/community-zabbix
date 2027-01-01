// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Community.Zabbix.DotNet;

namespace Community.Zabbix.Tests;

/// <summary>
/// An application's name (docs/adr/0016-dotnet-application-monitoring.md, "Applications and their names"): its
/// <c>OTEL_SERVICE_NAME</c> when that can name an item, else its entry assembly's, else its program's file name; the filter
/// by name ignores case and takes one <c>*</c>; a meter's name matches ignoring case, a trailing <c>*</c> a prefix.
/// </summary>
public sealed class DotNetNamingTests
{
    [Theory]
    [InlineData("orders-api", "orders-api")]
    [InlineData("  orders-api \t", "orders-api")]
    [InlineData("a,b", "a,b")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("tab\tinside", null)]
    [InlineData("bell\u0007", null)]
    [InlineData("a,b\\", null)]
    public void A_name_is_usable_trimmed_when_it_is_short_has_no_control_character_and_an_item_key_can_hold_it(string candidate, string? usable)
        => Assert.Equal(usable, ZabbixDotNetNaming.Usable(candidate));

    [Fact]
    public void A_name_longer_than_256_characters_is_not_usable()
    {
        Assert.NotNull(ZabbixDotNetNaming.Usable(new string('a', 256)));
        Assert.Null(ZabbixDotNetNaming.Usable(new string('a', 257)));
    }

    [Fact]
    public void The_service_name_comes_first_then_the_entry_assembly_then_the_program_then_the_process_id()
    {
        Assert.Equal(("orders", "orders", false), ZabbixDotNetNaming.Choose(new ZabbixDotNetServiceName(true, "orders"), "Orders.Api", "/app/Orders.Api", 9));
        Assert.Equal(("Orders.Api", (string?)null, false), ZabbixDotNetNaming.Choose(default, "Orders.Api", "/app/Orders.Api", 9));
        Assert.Equal(("billing", (string?)null, false), ZabbixDotNetNaming.Choose(default, string.Empty, "/opt/billing/billing --port 80", 9));
        Assert.Equal(("process-9", (string?)null, false), ZabbixDotNetNaming.Choose(default, string.Empty, string.Empty, 9));
    }

    [Fact]
    public void A_set_service_name_that_can_t_name_an_item_is_passed_over_and_flagged()
    {
        Assert.Equal(("Orders.Api", (string?)null, true), ZabbixDotNetNaming.Choose(new ZabbixDotNetServiceName(true, "\u0001"), "Orders.Api", "x", 9));
        Assert.Equal(("Orders.Api", (string?)null, true), ZabbixDotNetNaming.Choose(new ZabbixDotNetServiceName(true, null), "Orders.Api", "x", 9));
    }

    [Theory]
    [InlineData("/usr/share/dotnet/dotnet /app/Orders.Api.dll --urls http://*:80", "dotnet")]
    [InlineData("\"C:\\Program Files\\Billing\\Billing.exe\" --service", "Billing")]
    [InlineData("C:\\apps\\worker.EXE", "worker")]
    [InlineData("   ", null)]
    public void The_program_is_the_file_name_of_the_command_line_s_first_word(string commandLine, string? program)
        => Assert.Equal(program, ZabbixDotNetNaming.ProgramOf(commandLine));

    [Theory]
    [InlineData("orders-api", "Orders-API", true)]
    [InlineData("orders-*", "orders-api", true)]
    [InlineData("orders-*", "ORDERS-", true)]
    [InlineData("*-api", "billing-api", true)]
    [InlineData("o*s", "orders", true)]
    [InlineData("orders-*", "billing", false)]
    [InlineData("orders", "orders-api", false)]
    [InlineData("ab*ba", "aba", false)]
    public void The_filter_matches_a_name_ignoring_case_and_a_star_matches_any_text(string pattern, string name, bool matches)
        => Assert.Equal(matches, ZabbixDotNetNaming.Matches(pattern, name));

    [Fact]
    public void No_pattern_admits_every_name_and_several_admit_any_one()
    {
        Assert.True(ZabbixDotNetNaming.Admits([], "anything"));
        Assert.True(ZabbixDotNetNaming.Admits(["billing", "orders-*"], "orders-eu"));
        Assert.False(ZabbixDotNetNaming.Admits(["billing", "orders-*"], "shipping"));
    }

    [Theory]
    [InlineData("Orders", "orders", true)]
    [InlineData("Microsoft.AspNetCore.*", "Microsoft.AspNetCore.Hosting", true)]
    [InlineData("*", "Anything", true)]
    [InlineData("Orders", "Orders.Extra", false)]
    public void A_meter_matches_by_name_ignoring_case_or_by_a_prefix_ending_with_a_star(string spec, string meter, bool matches)
        => Assert.Equal(matches, ZabbixDotNetNaming.MeterMatches(spec, meter));

    [Fact]
    public void A_name_a_running_application_holds_is_told_apart_by_the_process_id()
        => Assert.Equal("orders-api@1234", ZabbixDotNetNaming.WithProcessId("orders-api", 1234));
}
