// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>An SLA's report, and its cells with the period and the service each is of.</summary>
public sealed partial record ZabbixSliReport
{
    /// <summary>
    /// The report's cells in order, each with its period and service, which <see cref="Sli"/> gives by position alone: every
    /// service of the first period, then of the next.
    /// </summary>
    /// <returns>A cell per period and service; none for an SLA no service matches.</returns>
    /// <exception cref="InvalidDataException">
    /// The report's lists don't match: <see cref="Sli"/> doesn't have a list per period with an SLI per service.
    /// </exception>
    public IEnumerable<(ZabbixSliPeriod Period, ZabbixServiceId ServiceId, ZabbixServiceSli Sli)> Cells()
    {
        IReadOnlyList<ZabbixSliPeriod> periods = Periods ?? [];
        IReadOnlyList<ZabbixServiceId> services = ServiceIds ?? [];
        IReadOnlyList<IReadOnlyList<ZabbixServiceSli>> rows = Sli ?? [];
        // CSla.php's calculateSli goes through the services, so with none it gives no row for any period.
        if (services.Count == 0 && rows.Count == 0) return [];
        if (rows.Count != periods.Count || rows.Any(row => row.Count != services.Count))
            throw new InvalidDataException("The report doesn't have an SLI for each of its services in each of its periods.");
        return periods.SelectMany((period, at) => services.Select((service, of) => (period, service, rows[at][of])));
    }
}
