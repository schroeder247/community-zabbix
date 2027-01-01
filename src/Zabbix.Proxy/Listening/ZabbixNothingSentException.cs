// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.Listening;

/// <summary>A peer connected and closed without sending a byte, as a TCP health probe does.</summary>
#pragma warning disable CA1032 // never rethrown to a caller: the listener makes it and catches it
internal sealed class ZabbixNothingSentException() : EndOfStreamException("The peer closed before sending anything.");
#pragma warning restore CA1032
