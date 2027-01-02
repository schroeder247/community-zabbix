// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Community.Zabbix.Generator;

/// <summary>
/// <c>EnumerateAsync</c> by ids (ADR 0033): the lazy twin of <c>ListAsync</c> on every list get that has no moving filter
/// but takes its own ids as an IN list. The first call reads only the ids the parameters select, in their order; each page
/// after it reads 5,000 whole objects by those ids, through <c>ZabbixIdRead</c>.
/// </summary>
internal sealed partial class ZabbixApiEmitter
{
    /// <summary>What an <c>EnumerateAsync</c> by ids is written from: the read record's id, the get's own ids option, and the select options the ids' call leaves out.</summary>
    private sealed record IdPagedRead(string Record, FieldDescription Id, FieldDescription Ids, FieldDescription Output, FieldDescription? Limit, bool Sorts, bool SortsById, IReadOnlyList<FieldDescription> Selects);

    /// <summary>
    /// Only where the description bears it out: a list get, not one with a required option, whose record has an id of its
    /// own (as <c>FindAsync</c> asks) typed as an id, whose parameters take that id's list (<c>hostids</c>) and a typed
    /// output that can name it.
    /// </summary>
    private IdPagedRead? EnumeratedByIds(ServiceDescription service, MethodDescription m, TypeDescription? get)
    {
        if (get is null || m.Shape != "get-list" || get.Fields.Any(f => f.Required) || !HasOwnId(service, get)) return null;
        if (!m.Result.StartsWith("list:object:", StringComparison.Ordinal) || !_types.TryGetValue(m.Result[12..], out TypeDescription? read)) return null;
        if (ZabbixCmdletEmitter.EntityIdField(service, read) is not { Kind: "id" } id) return null;
        if (get.Fields.FirstOrDefault(f => f.Wire == id.Wire + "s" && f.Kind == "list:id") is not { } ids) return null;
        if (get.Fields.FirstOrDefault(f => f.Wire == "output" && f.Kind.StartsWith(ZabbixTypedFields.Output + "object:", StringComparison.Ordinal)) is not { } output) return null;
        FieldDescription? limit = get.Fields.FirstOrDefault(f => f.Wire == "limit" && f.Kind == "int");
        bool sorts = get.Fields.Any(f => f.Wire == "sortfield");
        IReadOnlyList<FieldDescription> selects = [.. get.Fields.Where(f => f.Wire.StartsWith("select", StringComparison.Ordinal) && f.Wire.Length > 6 && char.IsUpper(f.Wire[6]))];
        return new IdPagedRead(Qualified(read.Name), id, ids, output, limit, sorts, sorts && get.Sortable.Contains(id.Wire), selects);
    }

    /// <summary>
    /// How a service's list get pages, for the module's <c>Get-</c> commands: on a cursor (whose <c>EnumerateAsync</c> owns
    /// the sort), by ids, or not at all. The same rules <c>EmitGet</c> uses, so a command streams exactly where the client can.
    /// </summary>
    internal ZabbixPaging Paging(ServiceDescription service)
    {
        MethodDescription? m = service.Methods.FirstOrDefault(method => method.Name == "GetAsync" && method.Shape == "get-list");
        if (m is null) return ZabbixPaging.None;
        string record = m.Parameters.StartsWith("object:", StringComparison.Ordinal) ? m.Parameters[7..] : m.Parameters;
        if (!_types.TryGetValue(record, out TypeDescription? get)) return ZabbixPaging.None;
        if (Enumerated(service, m, get) is not null) return ZabbixPaging.Cursor;
        return EnumeratedByIds(service, m, get) is not null ? ZabbixPaging.ByIds : ZabbixPaging.None;
    }

    /// <summary>The <c>ListAsync</c> remarks of a get that <see cref="EnumeratedByIds"/> pages: one reply still, and the method that reads it page by page instead.</summary>
    internal static string EnumeratedByIdsPage(string ids, string parameters) => "The reply is read whole, bounded by <see cref=\"global::Community.Zabbix.ZabbixClientOptions.MaxResponseContentBytes\"/>; "
        + "<see cref=\"EnumerateAsync(" + parameters.Replace("global::", string.Empty) + ", System.Threading.CancellationToken)\"/> reads what the parameters select page by page instead, by their ids (<c>" + ids + "</c>).";

    /// <param name="code">The client's code.</param>
    /// <param name="service">The service.</param>
    /// <param name="m">The get.</param>
    /// <param name="p">What the read is written from.</param>
    /// <param name="parameters">The parameters' type.</param>
    /// <param name="required">Whether the parameters must be given, so that there is no form without them.</param>
    /// <param name="validation">The statements <c>ListAsync</c> checks its parameters with, before it sends them.</param>
    /// <param name="throws">The get's exceptions.</param>
    private void EmitEnumerateByIds(StringBuilder code, ServiceDescription service, MethodDescription m, IdPagedRead p, string parameters, bool required, string validation, string throws)
    {
        string nouns = Nouns(service).Many;
        string item = Variable(service);
        string idMember = Member(p.Id.Name);
        // the ids are read as numbers and sent back as the object's id type (docs/adr/0034-typed-ids.md)
        string idValue = idMember + (_ids.ClrType(service.Object, p.Id.Wire) is null ? string.Empty : "?.Value");
        string idsMember = Member(p.Ids.Name);
        string output = Member(p.Output.Name);
        string field = p.Record + "Fields." + idMember;
        string order = p.Sorts ? "in the order the parameters sort them" + (p.SortsById ? ", by <c>" + p.Id.Wire + "</c> when they set none" : ", or the server's when they set none") : "in the server's order";
        string limitDoc = p.Limit is null ? string.Empty : " A limit caps the total.";
        string calls = p.Limit is null ? "</c> once for their ids, then once for each 5,000 of them.</summary>\n" : "</c> for the first 5,000; when there are more, once for their ids and once for each 5,000 of the rest.</summary>\n";
        string head = p.Limit is null ? string.Empty : "The first page is the get itself, sorted and limited to 5,000: a read that fits in it is one call. When it comes back full, ";
        string remarks = "    /// <remarks>The API has no offset or cursor here, but <c>" + m.Api + "</c> takes the objects' ids. " + head + (p.Limit is null ? "So the first call" : "the next call") + " reads only the ids the parameters select (<c>output: [\""
            + p.Id.Wire + "\"]</c>, no selects): a few bytes an object, read into a list of ids, not into records. Each page after it is a <c>" + m.Api + "</c> with the same parameters and <c>"
            + p.Ids.Wire + "</c> set to the next 5,000 of those ids not yet read, put back in their order. An object deleted between the calls is skipped; one created after the ids' call isn't read. "
            + "The exceptions of each call are thrown by the enumeration. <see cref=\"ListAsync(" + parameters.Replace("global::", string.Empty) + ", System.Threading.CancellationToken)\"/> reads one reply instead.</remarks>\n";

        if (!required)
            EmitEnumerateEverything(code, m, p.Record, parameters, "Reads every " + Nouns(service).One + ", page by page, as they're enumerated. Calls <c>" + m.Api + calls.Replace("</summary>\n", string.Empty),
                order, throws + remarks, service, item);

        code.Append("\n    /// <summary>Reads the ").Append(nouns).Append(" that the parameters <paramref name=\"configure\"/> fills select, page by page, as they're enumerated. Calls <c>").Append(m.Api)
            .Append(calls);
        code.Append("    /// <param name=\"configure\">Fills the parameters: what to select and what to return.").Append(limitDoc).Append("</param>\n");
        code.Append("    /// <param name=\"cancellationToken\">Stops the next request.</param>\n");
        code.Append("    /// <returns>The objects, ").Append(order).Append("; each page is read when the enumeration reaches it.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"configure\"/> is <see langword=\"null\"/>.</exception>\n");
        if (p.Limit is not null) code.Append("    /// <exception cref=\"global::System.ArgumentOutOfRangeException\">The limit is below 1.</exception>\n");
        code.Append(throws);
        code.Append(remarks);
        code.Append(Example(Call("await foreach (var " + item + " in zabbix." + service.Property, ".EnumerateAsync(q => q." + output + " = ZabbixOutput.Extend))"), "{", "    // each 5,000 are read when the loop reaches them", "}"));
        code.Append(Manual(m));
        code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        code.Append("    public virtual global::System.Collections.Generic.IAsyncEnumerable<").Append(p.Record).Append("> EnumerateAsync(global::System.Action<").Append(parameters).Append("> configure, ").Append(Token).Append(" cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(configure);\n");
        code.Append("        var parameters = new ").Append(parameters).Append("();\n        configure(parameters);\n");
        code.Append("        return EnumerateAsync(parameters, cancellationToken);\n    }\n");

        code.Append("\n    /// <summary>Reads the ").Append(nouns).Append(" that <paramref name=\"parameters\"/> select, page by page, as they're enumerated. Calls <c>").Append(m.Api)
            .Append(calls);
        code.Append("    /// <param name=\"parameters\">What to select and what to return.").Append(limitDoc).Append(" They're read when the call is made, not changed.</param>\n");
        code.Append("    /// <param name=\"cancellationToken\">Stops the next request.</param>\n");
        code.Append("    /// <returns>The objects, ").Append(order).Append("; each page is read when the enumeration reaches it.</returns>\n");
        code.Append("    /// <exception cref=\"global::System.ArgumentNullException\"><paramref name=\"parameters\"/> is <see langword=\"null\"/>.</exception>\n");
        if (p.Limit is not null) code.Append("    /// <exception cref=\"global::System.ArgumentOutOfRangeException\">The limit is below 1.</exception>\n");
        code.Append(throws);
        code.Append(remarks);
        code.Append(Manual(m));
        code.Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        if (!required) code.Append("    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]\n");
        code.Append("    public virtual global::System.Collections.Generic.IAsyncEnumerable<").Append(p.Record).Append("> EnumerateAsync(").Append(parameters).Append(" parameters, ").Append(Token).Append(" cancellationToken = default)\n    {\n");
        code.Append("        global::System.ArgumentNullException.ThrowIfNull(parameters);\n");
        if (p.Limit is { } limit)
            code.Append("        if (parameters.").Append(Member(limit.Name)).Append(" is < 1) throw new global::System.ArgumentOutOfRangeException(nameof(parameters), parameters.").Append(Member(limit.Name))
                .Append(", \"A limit is at least 1; leave it unset to read every object.\");\n");
        // a page reads its ids whole, unsorted and unlimited, and names the id in its output so the page can be put in order
        code.Append("        ").Append(parameters).Append(" page = parameters with { ").Append(output).Append(" = global::Community.Zabbix.ZabbixHistoryRead.Including(parameters.").Append(output).Append(", ").Append(field).Append(')');
        if (p.Sorts) code.Append(", Sort = null");
        if (p.Limit is not null) code.Append(", ").Append(Member(p.Limit.Name)).Append(" = null");
        code.Append(" };\n");
        // the first page is the get itself, in the order the ids' call reads, capped at a page: a read that fits costs one call
        string first = "null";
        if (p.Limit is not null)
        {
            code.Append("        ").Append(parameters).Append(" head = parameters").Append(p.SortsById ? " with { Sort = parameters.Sort ?? [" + field + "] }" : string.Empty).Append(";\n");
            first = "(limit, token) => ListAsync(head with { " + Member(p.Limit.Name) + " = limit }, token)";
        }
        string total = p.Limit is null ? "null" : "parameters." + Member(p.Limit.Name);
        code.Append("        return global::Community.Zabbix.ZabbixIdRead.ByIdsAsync<").Append(p.Record).Append(">(").Append(first).Append(", ").Append(total).Append(", token => ").Append(IdsMethod(service)).Append("(parameters, token), (ids, token) => ListAsync(page with { ")
            .Append(idsMember).Append(" = [.. ids] }, token), static found => found.").Append(idValue).Append(", cancellationToken);\n    }\n");

        // the ids' call: ListAsync's own checks on the caller's parameters, then the same parameters with only the id as output
        code.Append("\n    private async global::System.Threading.Tasks.Task<global::System.Collections.Generic.IReadOnlyList<ulong>> ").Append(IdsMethod(service)).Append('(').Append(parameters).Append(" parameters, ").Append(Token).Append(" cancellationToken)\n    {\n");
        code.Append(validation);
        if (p.Selects.Count > 0) code.Append("#pragma warning disable CS0618, ZBX1001 // a deprecated select is cleared, not set\n");
        code.Append("        ").Append(parameters).Append(" ids = parameters with { ").Append(output).Append(" = [").Append(field).Append(']');
        if (p.SortsById) code.Append(", Sort = parameters.Sort ?? [").Append(field).Append(']');
        foreach (FieldDescription select in p.Selects) code.Append(", ").Append(Member(select.Name)).Append(" = null");
        code.Append(" };\n");
        if (p.Selects.Count > 0) code.Append("#pragma warning restore CS0618, ZBX1001\n");
        // a client built for mocking has no transport: its ids are those of the records its ListAsync answers
        code.Append("        if (_transport is null) return await global::Community.Zabbix.ZabbixIdRead.IdsOfAsync(ListAsync(ids, cancellationToken), static found => found.").Append(idValue).Append(").ConfigureAwait(false);\n");
        code.Append("        return await Transport.SendAsync(").Append(Lit(m.Api)).Append(", ids, ").Append(Root(parameters)).Append(", global::Community.Zabbix.ZabbixIdRead.Ids(").Append(Lit(p.Id.Wire)).Append("), cancellationToken).ConfigureAwait(false);\n    }\n");
    }

    private static string IdsMethod(ServiceDescription service) => "Read" + service.Property + "IdsAsync";

    // EnumerateAsync() reads everything, as ListAsync() does: the parameters' form with none set, which a test double overrides.
    private void EmitEnumerateEverything(StringBuilder code, MethodDescription m, string record, string parameters, string summary, string order, string details, ServiceDescription service, string item)
    {
        code.Append("\n    /// <summary>").Append(summary).Append("</summary>\n    /// <param name=\"cancellationToken\">Stops the next request.</param>\n");
        code.Append("    /// <returns>The objects, ").Append(order).Append("; each page is read when the enumeration reaches it.</returns>\n").Append(details);
        code.Append(Example("await foreach (var " + item + " in zabbix." + service.Property + ".EnumerateAsync())", "{", "    // each page is read when the loop reaches it", "}"));
        code.Append(Manual(m)).Append(Versioning(m.Since, m.Removed, m.Replacement, "    "));
        code.Append("    public virtual global::System.Collections.Generic.IAsyncEnumerable<").Append(record).Append("> EnumerateAsync(").Append(Token).Append(" cancellationToken = default)\n        => EnumerateAsync(new ").Append(parameters).Append("(), cancellationToken);\n");
    }
}

/// <summary>How a list get's <c>EnumerateAsync</c> pages, if it has one.</summary>
internal enum ZabbixPaging
{
    /// <summary>It has none: the get reads one reply.</summary>
    None,

    /// <summary>On the API's moving filter (ADR 0018, section 6): the method sets the sort, so a caller's sort reads one reply.</summary>
    Cursor,

    /// <summary>By ids (ADR 0033): the caller's sort and limit apply to the ids.</summary>
    ByIds,
}
