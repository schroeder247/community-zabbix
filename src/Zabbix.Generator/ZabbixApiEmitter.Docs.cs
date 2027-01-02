// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Community.Zabbix.Generator;

/// <summary>
/// The reader's side of a generated call's documentation. A summary opens with what the call does, in the object's own
/// words (<c>Reads the hosts that the parameters select.</c>), and only then names the API method it sends
/// (<c>Calls &lt;c&gt;host.get&lt;/c&gt; (reads).</c>), so IntelliSense and the reference say the task before the wire. Each
/// call links the Zabbix manual's page for its method, and the common calls carry a short example.
/// </summary>
internal sealed partial class ZabbixApiEmitter
{
    // The objects whose overlay has no help words (the PowerShell module has no cmdlets for them): how a reader names one,
    // and several where that is not the noun with an s.
    private static readonly Dictionary<string, (string One, string Many)> s_nouns = new(StringComparer.Ordinal)
    {
        ["apiinfo"] = ("API information", "API information"),
        ["apmlog"] = ("APM log record", "APM log records"),
        ["apmmetric"] = ("APM metric", "APM metrics"),
        ["apmspan"] = ("APM span", "APM spans"),
        ["apmtrace"] = ("APM trace", "APM traces"),
        ["authentication"] = ("authentication settings", "authentication settings"),
        ["autoregistration"] = ("autoregistration settings", "autoregistration settings"),
        ["configuration"] = ("configuration", "configuration"),
        ["graphitem"] = ("graph item", "graph items"),
        ["hanode"] = ("high-availability node", "high-availability nodes"),
        ["housekeeping"] = ("housekeeping settings", "housekeeping settings"),
        ["httptest"] = ("web scenario", "web scenarios"),
        ["serverinfo"] = ("server information", "server information"),
        ["settings"] = ("settings", "settings"),
        ["task"] = ("task", "tasks"),
        ["trend"] = ("trend", "trends"),
    };

    // What a call that is not a plain get, create, update or delete does, by its API method: the project's own words.
    private static readonly Dictionary<string, string> s_leads = new(StringComparer.Ordinal)
    {
        ["apiinfo.version"] = "Reads the server's API version.",
        ["ceprule.resettimewindows"] = "Resets the time windows of event processing rules.",
        ["configuration.export"] = "Exports configuration as text, in the format the request names.",
        ["configuration.import"] = "Imports configuration from text.",
        ["configuration.importcompare"] = "Compares configuration text with what the server has, without importing it.",
        ["device.init"] = "Initializes a device.",
        ["device.onboard"] = "Onboards a device.",
        ["device.offboard"] = "Offboards a device.",
        ["discoveryrule.copy"] = "Copies discovery rules to other hosts.",
        ["event.acknowledge"] = "Acknowledges events, or updates them: closes them, adds a message, or changes their severity.",
        ["history.clear"] = "Deletes the history of the given items.",
        ["history.push"] = "Sends values to items through the API.",
        ["hostinterface.replacehostinterfaces"] = "Replaces every interface of a host with the ones the request lists.",
        ["script.getscriptsbyhosts"] = "Reads the scripts that can run on each of the given hosts.",
        ["script.getscriptsbyevents"] = "Reads the scripts that can run for each of the given events.",
        ["script.execute"] = "Runs a script on a host or for an event.",
        ["sla.getsli"] = "Reads the service level indicators of an SLA.",
        ["token.generate"] = "Generates the secret of each given API token.",
        ["user.checkauthentication"] = "Checks a session and reads the user it belongs to.",
        ["user.login"] = "Logs on with a user name and password, and starts a session.",
        ["user.logout"] = "Ends the current session.",
        ["user.unblock"] = "Unblocks users that too many failed logons locked out.",
        ["user.provision"] = "Updates users from their user directory.",
        ["user.resettotp"] = "Resets the users' TOTP secrets, so each enrolls again at the next logon.",
        ["userdirectory.test"] = "Tests a user directory's settings by logging on with them.",
        ["usermacro.createglobal"] = "Creates global macros.",
        ["usermacro.updateglobal"] = "Changes global macros.",
        ["usermacro.deleteglobal"] = "Deletes the global macros with the given ids.",
    };

    /// <summary>How a reader names one of the service's objects, several of them, and one with its article.</summary>
    private static (string One, string Many, string WithArticle) Nouns(ServiceDescription service)
    {
        if (service.Help is { } help) return (help.Noun, help.Nouns, help.WithArticle);
        (string one, string many) = s_nouns.TryGetValue(service.Object, out (string One, string Many) known)
            ? known
            : (DocSentences.Words(service.Model ?? service.Property), DocSentences.Words(service.Model ?? service.Property) + "s");
        return (one, many, one == many ? "the " + one : ServiceHelp.Article(one) + " " + one);
    }

    /// <summary>
    /// The sentence a call's summary opens with: what it does to which objects. <see langword="null"/> where the method's
    /// name says no more than the API method does.
    /// </summary>
    /// <param name="service">The call's service.</param>
    /// <param name="m">The call's method.</param>
    /// <param name="parameterName">The call's parameter: <c>id</c>, <c>ids</c>, <c>request</c> or <c>requests</c>.</param>
    private static string? Lead(ServiceDescription service, MethodDescription m, string parameterName)
    {
        if (s_leads.TryGetValue(m.Api, out string? lead)) return lead;
        (string one, string many, string a) = Nouns(service);
        bool several = parameterName is "requests" or "ids";
        return m.Name switch
        {
            "CreateAsync" => several ? "Creates several " + many + " in one call." : "Creates " + a + ".",
            "UpdateAsync" => several ? "Changes several " + many + " in one call." : "Changes " + a + ".",
            "DeleteAsync" when parameterName == "id" => "Deletes the " + one + " with the given id.",
            "DeleteAsync" when parameterName == "ids" => "Deletes the " + many + " with the given ids.",
            "DeleteAsync" => "Deletes " + (several ? many : a) + ".",
            "MassAddAsync" => "Adds related objects to " + many + ", keeping the ones they already have.",
            "MassUpdateAsync" => "Replaces related objects on " + many + ".",
            "MassRemoveAsync" => "Removes related objects from " + many + ".",
            "PropagateAsync" => "Applies " + a + "'s permissions or tag filters to its subgroups.",
            _ => null,
        };
    }

    /// <summary>A summary that leads with <paramref name="lead"/>, then names the call: <c>Calls &lt;c&gt;host.create&lt;/c&gt; ...</c>.</summary>
    private static string Led(string? lead, string call)
        => lead is null ? call : lead + " Calls " + call;

    /// <summary>
    /// The Zabbix manual's page for the method, as a <c>seealso</c>: the newest version the description covers that still
    /// has the method.
    /// </summary>
    private string Manual(MethodDescription m)
    {
        string version = api.Newest;
        if (m.Removed is { } removed)
        {
            int at = api.Versions.ToList().IndexOf(removed);
            if (at > 0) version = api.Versions[at - 1];
        }
        int dot = m.Api.IndexOf('.');
        if (dot <= 0) return string.Empty;
        string page = "https://www.zabbix.com/documentation/" + version + "/en/manual/api/reference/" + m.Api.Substring(0, dot) + "/" + m.Api.Substring(dot + 1);
        return "    /// <seealso href=\"" + page + "\">" + m.Api + " in the Zabbix " + version + " manual</seealso>\n";
    }

    /// <summary>An <c>example</c> of C# lines, each escaped for the documentation comment.</summary>
    private static string Example(params string[] lines)
    {
        var code = new StringBuilder("    /// <example>\n    /// <code language=\"csharp\">\n");
        foreach (string line in lines.SelectMany(line => line.Split('\n')))
            code.Append("    /// ").Append(line.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")).Append('\n');
        return code.Append("    /// </code>\n    /// </example>\n").ToString();
    }

    /// <summary>An example's call: on one line, or, where an example's line (100 characters) has no room for it, with the call on its own.</summary>
    private static string Call(string client, string call)
        => client.Length + call.Length <= 100 ? client + call : client + "\n    " + call;

    /// <summary>A local's name for one of the service's objects: <c>host</c>, <c>hostGroup</c>.</summary>
    private static string Variable(ServiceDescription service)
    {
        string name = service.Model is { } model && !model.EndsWith("Record", StringComparison.Ordinal) && !model.EndsWith("Settings", StringComparison.Ordinal) ? model : service.Property.TrimEnd('s');
        string local = Local(name);
        // a keyword (event) reads better as a word than escaped (@event)
        return local.StartsWith("@", StringComparison.Ordinal) ? local.Substring(1) + "Record" : local;
    }
}
