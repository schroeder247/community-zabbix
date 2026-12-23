// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0

namespace Community.Zabbix;

/// <summary>What a builder's <c>Use…Store</c> chose, which decides what the component's options may ask of it.</summary>
internal enum ZabbixStoreKind
{
    /// <summary>The in-memory store, the default.</summary>
    Memory,

    /// <summary>A store of the application's, which says itself what it refuses.</summary>
    Custom,

    /// <summary>A durable store, which refuses <c>DropNewest</c>.</summary>
    Durable,

    /// <summary>Memory in front of a durable store, which refuses <c>DropNewest</c>.</summary>
    Hybrid,
}
