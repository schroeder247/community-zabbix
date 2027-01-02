// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace WindowsHostDiscovery;

/// <summary>The <c>Discovery</c> section of <c>appsettings.json</c>.</summary>
internal sealed class DiscoveryOptions
{
    /// <summary>
    /// The domain, or one domain controller. Empty for the domain this machine is a member of.
    /// </summary>
    public string Domain { get; set; } = string.Empty;

    /// <summary>The LDAP port.</summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 389;

    /// <summary>
    /// The organizational units whose computers become hosts, by distinguished name. Empty for the
    /// whole domain.
    /// </summary>
    public IList<string> OrganizationalUnits { get; } = [];

    /// <summary>
    /// A JSON file to read the computers from in place of a domain, to try the service without one.
    /// </summary>
    public string? ComputersFile { get; set; }

    /// <summary>How often to ask the directory what changed.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "1.00:00:00")]
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How often to read every computer again and compare it with Zabbix. It finds what the changes
    /// can't show: a computer deleted from the directory, when this account may not see deleted
    /// objects, and a host someone edited in Zabbix.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "7.00:00:00")]
    public TimeSpan FullReadInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The host group above the ones named after the organizational units.</summary>
    [Required]
    public string RootGroup { get; set; } = "Active Directory";

    /// <summary>
    /// The templates a new host gets, by name. Afterwards a host's templates are the operators'
    /// business.
    /// </summary>
    public IList<string> Templates { get; } = [];

    /// <summary>
    /// The most hosts one pass may disable because their computers are missing. More than that
    /// looks like a lost permission or a mistyped unit, so the pass disables none of them and logs
    /// an error.
    /// </summary>
    [Range(0, int.MaxValue)]
    public int MaxMissing { get; set; } = 20;

    /// <summary>Logs what would change in Zabbix and changes nothing.</summary>
    public bool DryRun { get; set; }
}

/// <summary>Checks the options' attributes when the host starts. Its code is generated.</summary>
[OptionsValidator]
internal sealed partial class DiscoveryOptionsValidator : IValidateOptions<DiscoveryOptions>;
