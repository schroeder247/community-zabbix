// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix.PowerShell;

/// <summary>
/// Fills in what a part of an object needs and the caller left out: the fields the server requires although its frontend
/// writes them itself. What the caller gives is never changed. The description names the parts
/// (<c>cmdlets.builders.defaults</c>), with the sentence each parameter's help says about it.
/// </summary>
internal static class ZabbixBuilderDefaults
{
    /// <summary>
    /// A whole interface, as <c>host.create</c> requires it: type, address, port and whether it is the default one of its
    /// type (<c>CHostInterface::checkInput</c>), and an SNMP one's details. An interface that names its id is a change to
    /// one that exists, and stays as given.
    /// </summary>
    public static ZabbixHostInterfaceRequest Complete(ZabbixHostInterfaceRequest request)
    {
        if (request.InterfaceId is not null) return request;
        ZabbixInterfaceType type = request.Type ?? ZabbixInterfaceType.Agent;
        // A DNS name without an address means connect by DNS: useip=1 on 127.0.0.1 would never reach the named host.
        ZabbixHostInterfaceUseIP useIP = request.UseIP ?? (string.IsNullOrEmpty(request.Dns) || !string.IsNullOrEmpty(request.IP) ? ZabbixHostInterfaceUseIP.IP : ZabbixHostInterfaceUseIP.Dns);
        return request with
        {
            Type = type,
            UseIP = useIP,
            IP = request.IP ?? (useIP == ZabbixHostInterfaceUseIP.IP ? "127.0.0.1" : string.Empty),
            Dns = request.Dns ?? string.Empty,
            Port = request.Port ?? type switch
            {
                ZabbixInterfaceType.Snmp => 161,
                ZabbixInterfaceType.Ipmi => 623,
                ZabbixInterfaceType.Jmx => 12345,
                _ => 10050,
            },
            Main = request.Main ?? ZabbixInterfacePriority.Primary,
            Details = request.Details ?? (type == ZabbixInterfaceType.Snmp
                ? new ZabbixHostInterfaceDetailRequest { Version = ZabbixSnmpVersion.V2c, Community = "{$SNMP_COMMUNITY}" }
                : null),
        };
    }

    /// <summary>
    /// A step with its error handler, which the server requires of a step that may fail and takes as 0 of any other. A
    /// check for a value that is not supported has no default one: the step is the handling.
    /// </summary>
    public static ZabbixPreprocessingStepRequest Complete(ZabbixPreprocessingStepRequest request)
        => request.ErrorHandler is null && request.Type != ZabbixPreprocessingType.ValidateNotSupported
            ? request with { ErrorHandler = ZabbixPreprocessingErrorHandler.Default }
            : request;

    /// <summary>
    /// A message with a text of its own does not use the media type's, which is what the server assumes when nothing says
    /// so, and then refuses the subject.
    /// </summary>
    public static ZabbixActionOperationMessageRequest Complete(ZabbixActionOperationMessageRequest request)
        => request.DefaultMessage is null && (request.Subject is not null || request.Message is not null)
            ? request with { DefaultMessage = false }
            : request;
}
