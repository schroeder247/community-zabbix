// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>An object for the output stream.</summary>
/// <param name="Value">The object.</param>
/// <param name="Paced">Whether it holds a place of <see cref="ZabbixPipeline.ReadAhead"/>, which the drain gives back.</param>
internal sealed record OutputWrite(object? Value, bool Paced = false) : PipelineWrite;
