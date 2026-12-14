// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.IO.Pipelines;

namespace Community.Zabbix.Listening;

/// <summary>
/// An admitted connection: where the frame is read and the reply written, how it is protected, what to dispose, and the
/// TLS version a certificate handshake negotiated (<c>tls.protocol.version</c>'s value: <c>1.2</c>, <c>1.3</c>), or
/// <see langword="null"/>.
/// </summary>
internal readonly record struct ZabbixAcceptedConnection(IDuplexPipe Transport, ZabbixTlsAcceptModes Security, Stream? Owned, string? TlsProtocolVersion = null);
