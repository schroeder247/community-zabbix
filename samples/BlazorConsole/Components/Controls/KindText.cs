// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using BlazorConsole.Management;

namespace BlazorConsole.Components.Controls;

/// <summary>Names each kind of agent and proxy, and says what it does.</summary>
public static class KindText
{
    extension(ComponentKind kind)
    {
        /// <summary>Gets the kind's name, as it stands inside a sentence.</summary>
        public string Label => kind switch
        {
            ComponentKind.ActiveAgent => "active agent",
            ComponentKind.PassiveAgent => "passive agent",
            ComponentKind.PushAgent => "push agent",
            ComponentKind.ActiveProxy => "active proxy",
            _ => "passive proxy",
        };

        /// <summary>Gets what sets the kind apart.</summary>
        public string Purpose => kind switch
        {
            ComponentKind.ActiveAgent
                => "Asks the server which items to read, and sends their values. Opens no port.",
            ComponentKind.PassiveAgent
                => "Listens on a port, and answers the server's polls.",
            ComponentKind.PushAgent
                => "Sends values of its own on a schedule, to trapper items. Opens no port.",
            ComponentKind.ActiveProxy
                => "Collects from agents and senders, and connects to the server to deliver.",
            _ => "Collects from agents and senders, and waits for the server to connect and fetch.",
        };
    }
}
