// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace WindowsHostDiscovery;

/// <summary>Where the computers are: Active Directory, or a file that stands in for it.</summary>
internal interface IComputerDirectory
{
    /// <summary>Reads every computer, or only what changed since the last read.</summary>
    /// <param name="full">Whether to read every computer.</param>
    /// <param name="cancellationToken">Stops the read. The next one then starts where the last
    /// complete one ended.</param>
    Task<DirectoryRead> ReadAsync(bool full, CancellationToken cancellationToken);
}

/// <summary>One read of the directory.</summary>
/// <param name="IsFull">Whether it holds every computer. A directory may answer with that when it
/// was asked for changes.</param>
/// <param name="Changes">The computers, or the changes to them.</param>
internal sealed record DirectoryRead(bool IsFull, IReadOnlyList<ComputerChange> Changes);

/// <summary>What a read says about one computer.</summary>
/// <param name="Id">Its objectGUID.</param>
/// <param name="DistinguishedName">Where it is now.</param>
/// <param name="IsDeleted">Whether it was deleted.</param>
/// <param name="Attributes">The attributes that changed, by their LDAP names, with
/// <see langword="null"/> for a cleared one.</param>
internal sealed record ComputerChange(
    Guid Id,
    string DistinguishedName,
    bool IsDeleted,
    IReadOnlyDictionary<string, string?> Attributes);

/// <summary>
/// The computers as the last read left them. An incremental read names only what changed, so
/// somebody has to remember the rest.
/// </summary>
internal sealed class KnownComputers
{
    private const int AccountDisabled = 0x2; // ADS_UF_ACCOUNTDISABLE, a bit of userAccountControl

    private readonly Dictionary<Guid, Computer> _computers = [];

    /// <summary>Every computer known, by its objectGUID.</summary>
    public IReadOnlyDictionary<Guid, Computer> All => _computers;

    /// <summary>Takes a read in.</summary>
    public void Apply(DirectoryRead read)
    {
        if (read.IsFull)
            _computers.Clear();
        foreach (ComputerChange change in read.Changes)
        {
            if (change.IsDeleted)
            {
                _computers.Remove(change.Id);
                continue;
            }

            Computer computer = _computers.GetValueOrDefault(change.Id)
                ?? new Computer(change.Id, string.Empty, string.Empty);
            computer = computer with { DistinguishedName = change.DistinguishedName };
            foreach ((string attribute, string? value) in change.Attributes)
            {
                computer = attribute.ToUpperInvariant() switch
                {
                    "NAME" => computer with { Name = value ?? string.Empty },
                    "DNSHOSTNAME" => computer with { DnsName = value },
                    "OPERATINGSYSTEM" => computer with { OperatingSystem = value },
                    "USERACCOUNTCONTROL" => computer with
                    {
                        IsEnabled = !int.TryParse(value, out int flags)
                            || (flags & AccountDisabled) == 0
                    },
                    _ => computer,
                };
            }

            _computers[change.Id] = computer;
        }
    }
}

/// <summary>
/// Computers from a JSON file, read again whenever it's saved: the service without a domain.
/// </summary>
internal sealed class ComputersFile(string path) : IComputerDirectory
{
    private DateTime _read;

    public async Task<DirectoryRead> ReadAsync(bool full, CancellationToken cancellationToken)
    {
        DateTime written = File.GetLastWriteTimeUtc(path);
        if (!full && written == _read)
            return new DirectoryRead(false, []);
        await using FileStream file = File.OpenRead(path);
        Computer[] computers = await JsonSerializer.DeserializeAsync<Computer[]>(
            file,
            JsonSerializerOptions.Web,
            cancellationToken)
            ?? [];
        _read = written;
        return new DirectoryRead(
            true,
            [
                .. computers.Select(computer => new ComputerChange(
                    computer.Id,
                    computer.DistinguishedName,
                    false,
                    new Dictionary<string, string?>
                    {
                        ["name"] = computer.Name,
                        ["dNSHostName"] = computer.DnsName,
                        ["operatingSystem"] = computer.OperatingSystem,
                        ["userAccountControl"] = computer.IsEnabled ? "4096" : "4098",
                    }))
            ]);
    }
}
