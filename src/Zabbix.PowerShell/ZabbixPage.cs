// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// The engine's <c>-First</c>/<c>-Skip</c> (<c>SupportsPaging</c>) for a hand-written read, over everything the command
/// writes, whichever piped record read it: what <c>-Skip</c> still passes over, what <c>-First</c> still lets through,
/// and the <c>limit</c> a read sends so the server answers no more than that. A generated <c>Get-</c> pages the same way
/// in <see cref="ZabbixGetCmdlet{TEntity,TParameters}"/>.
/// </summary>
internal sealed class ZabbixPage
{
    private readonly bool _paged;
    private readonly bool _counted;
    private ulong _skipLeft;
    private ulong _firstLeft;

    /// <summary>Starts the page from the engine's paging parameters.</summary>
    /// <param name="paging">The command's <see cref="PSCmdlet.PagingParameters"/>.</param>
    public ZabbixPage(PagingParameters paging)
    {
        _skipLeft = paging.Skip;
        _firstLeft = paging.First;
        _paged = paging.First != ulong.MaxValue;
        _counted = paging.IncludeTotalCount.IsPresent;
    }

    /// <summary>Whether <c>-First</c> has let through all it allows: no read is needed for what comes next.</summary>
    public bool Exhausted => _paged && _firstLeft == 0;

    /// <summary>
    /// The <c>limit</c> a read sends: what <c>-First</c> still lets through plus what <c>-Skip</c> still passes over.
    /// None without <c>-First</c>, and none with <c>-IncludeTotalCount</c>, whose total counts every match.
    /// </summary>
    public int? Limit => !_paged || _counted ? null
        : (int)Math.Min(int.MaxValue, Math.Max(1UL, Math.Min(_firstLeft, int.MaxValue)) + Math.Min(_skipLeft, int.MaxValue));

    /// <summary>Whether the next object is written: <see langword="false"/> while <c>-Skip</c> passes over it, or once <c>-First</c> is spent.</summary>
    public bool Admit()
    {
        if (_skipLeft > 0)
        {
            _skipLeft--;
            return false;
        }
        if (!_paged) return true;
        if (_firstLeft == 0) return false;
        _firstLeft--;
        return true;
    }
}
