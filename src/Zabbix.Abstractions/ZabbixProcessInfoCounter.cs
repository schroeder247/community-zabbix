// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

/// <summary>Which counter of a Windows process to read.</summary>
public enum ZabbixProcessInfoCounter
{
    /// <summary>The memory committed to it, in kilobytes.</summary>
    VirtualSizeKilobytes,

    /// <summary>Its working set, in kilobytes.</summary>
    WorkingSetKilobytes,

    /// <summary>How many page faults it has had.</summary>
    PageFaults,

    /// <summary>Its time running kernel code, in milliseconds.</summary>
    KernelTimeMilliseconds,

    /// <summary>Its time running its own code, in milliseconds.</summary>
    UserTimeMilliseconds,

    /// <summary>How many GDI objects it holds.</summary>
    GdiObjects,

    /// <summary>How many USER objects it holds.</summary>
    UserObjects,

    /// <summary>The bytes it has read.</summary>
    IOReadBytes,

    /// <summary>The read operations it has done.</summary>
    IOReadOperations,

    /// <summary>The bytes it has written.</summary>
    IOWriteBytes,

    /// <summary>The write operations it has done.</summary>
    IOWriteOperations,

    /// <summary>The bytes it has moved in operations other than reads and writes.</summary>
    IOOtherBytes,

    /// <summary>The operations it has done other than reads and writes.</summary>
    IOOtherOperations,
}
