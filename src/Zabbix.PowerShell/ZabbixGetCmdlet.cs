// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. Copyright (c) 2026 Community Zabbix contributors. SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Globalization;
using System.Management.Automation;
using System.Reflection;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of every <c>Get-Zbx&lt;Entity&gt;</c> cmdlet (the generator emits the derived classes). Four
/// parameter sets, one <c>.get</c>: <c>-Id</c>, <c>-Name</c> (exact, or a search when it holds <c>*</c>), <c>-Filter</c>
/// taking the entity's typed <typeparamref name="TParameters"/>, or nothing. The derived class supplies the
/// <c>-Name</c> parameter (its completer is keyed on the entity, and an attribute cannot take a type parameter) and the
/// one call.
/// </summary>
/// <typeparam name="TEntity">The read model.</typeparam>
/// <typeparam name="TParameters">The entity's <c>*GetParameters</c>.</typeparam>
public abstract class ZabbixGetCmdlet<TEntity, TParameters> : ZabbixServerCmdlet
    where TParameters : IZabbixGetParameters
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixGetCmdlet()
    {
    }

    /// <summary>The objects' names; the derived class declares it with <c>[Parameter(Mandatory = true, Position = 0, ParameterSetName = ByName)]</c>, <c>[ZabbixName]</c> (a number or an object is no name) and <c>[ZabbixCompleter&lt;TEntity&gt;]</c>.</summary>
    public abstract string[]? Name { get; set; }

    /// <summary>
    /// The objects' ids. Abstract for the same reason <see cref="Name"/> is: the derived class declares it with
    /// <c>[Parameter(Mandatory = true, ParameterSetName = ById, ValueFromPipelineByPropertyName = true)]</c> and the
    /// entity's own id member as an alias (<c>HostId</c> on <c>Get-ZbxHost</c>), so piped objects carrying the id
    /// (<c>[pscustomobject]@{ HostId = '10084' } | Get-ZbxHost</c>) bind; a piped id itself is <see cref="InputObject"/>.
    /// </summary>
    public abstract ulong[]? Id { get; set; }

    /// <summary>
    /// A piped id or name, as <c>Get-Service</c> takes a piped name: a decimal id selects by id
    /// (<c>@('10084','10085') | Get-ZbxHost</c>), any other text by name (<c>'web-*' | Get-ZbxHost</c>), and a record
    /// that binds no other parameter by property name selects by its <c>Name</c> (<c>Import-Csv</c> with a <c>Name</c>
    /// column), unless it is a Zabbix record, whose <c>Name</c> names its own object. A record that binds another
    /// parameter (its <c>HostId</c>, its <c>GroupId</c>) is read through those. A piped object that selects nothing (a
    /// <c>$null</c>, an id of 0, a record whose ids are all 0 and that binds no other filter) is refused, as the binder
    /// refuses an object no parameter takes; it is never read as every object.
    /// </summary>
    /// <remarks>
    /// Its own parameter, in every set, rather than <c>ValueFromPipeline</c> on <c>-Name</c> and <c>-Id</c>: the binder
    /// tries a piped value by value with conversion before it tries properties with conversion, so a by-value
    /// <c>string[]</c> would take any record as its text (<c>@{HostId=7}</c>) ahead of the record's own
    /// <c>HostId</c>, and two by-value parameters in two sets leave a piped id no set to choose.
    /// </remarks>
    [Parameter(ValueFromPipeline = true, DontShow = true)]
    public PSObject? InputObject { get; set; }

    /// <summary>
    /// The full selection, as the entity's typed <c>.get</c> parameters. Abstract for the same reason <see cref="Name"/>
    /// is (an attribute cannot take a type parameter): the derived class declares it with
    /// <c>[Parameter(Mandatory = true, ParameterSetName = ByFilter)]</c> and no transformation attribute: a bare
    /// <c>-Filter @{ hostid = '1' }</c> hashtable binds through PowerShell's own parameter binder, which dispatches to
    /// <see cref="ZabbixRecordConverter"/> (registered for every <c>*GetParameters</c> in the generated
    /// <c>Community.Zabbix.types.ps1xml</c>) and so remaps its keys to wire names the same way <c>-AdditionalProperty</c> does.
    /// </summary>
    public abstract TParameters? Filter { get; set; }

    /// <summary>
    /// At most this many objects. Abstract for the reason <see cref="Name"/> is: the derived class declares it in the
    /// <c>All</c> set, and in <c>ByName</c> only when the entity has a name, so a name-less entity (history, trends,
    /// alerts) has no <c>ByName</c> set that differs from <c>All</c> by nothing.
    /// </summary>
    public abstract int? Limit { get; set; }

    // Seven of the ten options IZabbixGetParameters<TRecord> guarantees every *GetParameters carries (CommonGetOptions,
    // ZabbixApiEmitter) — all but Output/Filter (already ByFilter's whole -Filter) and Limit (above): the sort, as
    // -SortField and -SortOrder, search, and count-instead-of-objects. Declared with no ParameterSetName, so they compose
    // with every one of -Id/-Name/-Filter/no-selection at once (all fold into the same request object -Filter builds)
    // rather than gating a fifth exclusive set.

    /// <summary>
    /// Sort by these fields, in order (<c>sortfield</c>). Abstract for the reason <see cref="Name"/> is: the derived class
    /// declares it with <c>[Parameter]</c> and <c>[ArgumentCompletions]</c> naming the fields <typeparamref name="TParameters"/>
    /// sorts by (its <c>SortableFields</c>), so Tab completes them rather than file names.
    /// </summary>
    public abstract string[]? SortField { get; set; }

    /// <summary>
    /// Ascending or descending, one per <c>-SortField</c> field (<c>sortorder</c>); a list shorter than
    /// <c>-SortField</c> leaves the rest at the API's own default (ascending).
    /// </summary>
    [Parameter]
    public System.ComponentModel.ListSortDirection[]? SortOrder { get; set; }

    /// <summary>Substring matches (<c>search</c>): a hashtable of wire field name to a substring or an array of substrings.</summary>
    [Parameter]
    public Hashtable? Search { get; set; }

    /// <summary>The <c>-Search</c> terms are OR-ed (<c>searchByAny</c>); the API's own default is AND.</summary>
    [Parameter]
    public SwitchParameter SearchByAny { get; set; }

    /// <summary><c>-Search</c> matches only at the start of the field (<c>startSearch</c>).</summary>
    [Parameter]
    public SwitchParameter StartSearch { get; set; }

    /// <summary>Return what does <em>not</em> match <c>-Search</c> (<c>excludeSearch</c>).</summary>
    [Parameter]
    public SwitchParameter ExcludeSearch { get; set; }

    /// <summary><c>*</c> in a <c>-Search</c> term is a wildcard (<c>searchWildcardsEnabled</c>).</summary>
    [Parameter]
    public SwitchParameter SearchWildcardsEnabled { get; set; }

    /// <summary>Writes the number of matching objects instead of the objects themselves (<c>countOutput</c>).</summary>
    /// <remarks>
    /// A plain <see cref="SwitchParameter"/>, not a <c>ZabbixOutput</c>-shaped value: <c>countOutput</c> is a plain
    /// <c>apibool</c> on the wire, not an <c>output</c> field, so unlike <c>-Select*</c> there is no field-list form to
    /// accept.
    /// </remarks>
    [Parameter]
    public SwitchParameter CountOutput { get; set; }

    /// <summary>
    /// The sort <see cref="SortField"/> and <see cref="SortOrder"/> say, over <paramref name="current"/>, the sort
    /// <see cref="Selection"/> or <c>-Filter</c> already set; <see langword="null"/> when neither is bound, or when there is
    /// no field to sort by. <see cref="SortField"/> names the fields, each the field of that name of
    /// <typeparamref name="TEntity"/>, and <see cref="SortOrder"/> their directions by position, a field it leaves off
    /// ascending; either one not bound keeps <paramref name="current"/>'s, as the API's two lists would. A plain helper,
    /// not folded here: <c>with</c> (the only way to change one member of an existing record instance without losing every
    /// other member <see cref="Selection"/> or <c>-Filter</c> already set) needs a compile-time record type, which the
    /// generic <typeparamref name="TParameters"/> is not (CS8858, "the receiver type 'TParameters' is not a valid record
    /// type") even though every <c>*GetParameters</c> record it stands for is one. <see cref="ApplyEntityFilters"/>,
    /// overridden where <typeparamref name="TParameters"/> is concrete again, calls this and folds the result with
    /// <c>with</c>.
    /// </summary>
    /// <param name="current">The sort the parameters hold.</param>
    /// <returns>The sort to send, or <see langword="null"/> to keep <paramref name="current"/>.</returns>
    /// <exception cref="ArgumentException">A name in <see cref="SortField"/> is empty.</exception>
    private protected IReadOnlyList<ZabbixSort<TEntity>>? SortWire(IReadOnlyList<ZabbixSort<TEntity>>? current)
    {
        if (SortField is not { Length: > 0 } && SortOrder is not { Length: > 0 }) return null;
        ZabbixField<TEntity>[] fields = SortField is { Length: > 0 } ? [.. SortField.Select(name => new ZabbixField<TEntity>(name))] : [.. (current ?? []).Select(sort => sort.Field)];
        if (fields.Length == 0) return null;
        var sorted = new ZabbixSort<TEntity>[fields.Length];
        for (int i = 0; i < sorted.Length; i++)
        {
            System.ComponentModel.ListSortDirection direction = SortOrder is { Length: > 0 } orders
                ? i < orders.Length ? orders[i] : System.ComponentModel.ListSortDirection.Ascending
                : current is { } held && i < held.Count ? held[i].Direction : System.ComponentModel.ListSortDirection.Ascending;
            sorted[i] = new(fields[i], direction);
        }
        return sorted;
    }

    /// <summary>The bound <see cref="Search"/> hashtable as the wire's own field-name/value dictionary, or <see langword="null"/> when not bound.</summary>
    private protected IReadOnlyDictionary<string, ZabbixFieldValue>? SearchDictionary()
    {
        if (Search is not { Count: > 0 }) return null;
        var search = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Search)
        {
            string key = entry.Key.ToString() ?? string.Empty;
            search[key] = ToFieldValue(key, entry.Value);
        }
        return search;
    }

    // A search term is text: a string or a number (written invariantly), or a flat list of them — the "one or
    // several" the wire's search grammar takes. Anything else (a nested list, a hashtable, a date, an object) has no
    // text the caller wrote and would be sent as its type name ("System.Object[]"), so it is refused, naming the key.
    private static ZabbixFieldValue ToFieldValue(string key, object? value)
    {
        object? given = value is PSObject wrapped ? wrapped.BaseObject : value;
        if (given is null) return string.Empty;
        if (Term(given) is { } single) return single;
        if (given is IEnumerable list and not IDictionary)
        {
            var terms = new List<string>();
            foreach (object? item in list)
                terms.Add(Term(item is PSObject inner ? inner.BaseObject : item) ?? throw Refused(key, item));
            return terms.ToArray();
        }
        throw Refused(key, given);
    }

    private static string? Term(object? value) => value switch
    {
        string text => text,
        sbyte or byte or short or ushort or int or uint or long or ulong or decimal or double or float => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    private static ZabbixParameterException Refused(string key, object? value)
        => new("ZabbixSearchValueInvalid", nameof(Search),
            $"-Search '{key}': a term is a string, a number or a flat list of them, not {value?.GetType().Name ?? "null"}");

    /// <summary>
    /// Folds every bound option that only <c>with</c> on a concrete record can apply without losing whatever
    /// <see cref="Selection"/> or <c>-Filter</c> already set: the eight common options this class declares besides <see cref="Limit"/>
    /// (<see cref="SortField"/> and <see cref="SortOrder"/> as one sort/<see cref="Search"/>/<see cref="SearchByAny"/>/
    /// <see cref="StartSearch"/>/<see cref="ExcludeSearch"/>/<see cref="SearchWildcardsEnabled"/>/
    /// <see cref="CountOutput"/> — composing with every one of <c>-Id</c>/<c>-Name</c>/<c>-Filter</c>/no-selection
    /// alike) and, when the entity has any, its own <c>-Select*</c>/<c>-Editable</c> (not on
    /// <see cref="IZabbixGetParameters"/> — mined per entity instead). The base folds nothing; every generated
    /// <c>Get-</c> cmdlet and the hand-written <c>Get-ZbxHost</c> override it.
    /// </summary>
    /// <param name="parameters">The selection so far.</param>
    private protected virtual TParameters ApplyEntityFilters(TParameters parameters) => parameters;

    /// <summary>The <c>.get</c> parameters the bound parameter set selects.</summary>
    /// <exception cref="ParameterBindingException">A piped object selects nothing (<see cref="InputObject"/>).</exception>
    private protected TParameters Selection()
    {
        ZabbixEntityShape<TEntity> shape = ZabbixEntities.Of<TEntity>();
        _namesHere = null;
        _unfound = null;
        if (PipedSelection(shape) is { } piped) return piped;
        return ParameterSetName switch
        {
            ZabbixParameterSets.ByFilter => Filter!,
            ZabbixParameterSets.ByName => NameSelection(shape, Name!),
            // shape.BuildIdSelection, not always Filter[shape.IdField] — some objects' .get rejects a filter-based id
            // lookup outright (template.get {"filter":{"templateid":[...]}} answers [] even for a real id) but accepts
            // their own top-level *ids option (templateids), which the shape's delegate (generator-supplied,
            // ZabbixCmdletEmitter.EmitEntities) uses when the entity has one. The cast
            // is safe: the delegate this shape was built from (ZabbixEntityShape.Create<TEntity,TParameters>) only
            // ever returns an instance of exactly this TParameters.
            // Id 0 is Zabbix's "none" (a graph's or a host's templateid when it has none), the same rule the reference
            // parameters apply (ZabbixReferenceAttribute), so it is dropped: an object piped for another parameter binds
            // its own TemplateId "0" to Get-ZbxTemplate -Id by property name, and templateids: [0] would empty the
            // result. -Id alone, or a piped record's own id bound by property name in the default set (the derived -Id's
            // second use).
            _ when Id is { Length: > 0 } && Id.Any(id => id != 0) => (TParameters)shape.BuildIdSelection([.. Id.Where(id => id != 0)]),
            // Every object, narrowed by the reference filters bound: for a command no pipeline feeds and no -Id of zeros
            // names (ProcessRecord reads nothing for one), or a piped record that narrows by a reference filter of its own
            // (a row's HostId beside its TemplateId "0"). A piped record that selects nothing else is refused.
            _ when (!Piped && _written?.Contains(nameof(Id)) != true) || RecordNarrows() => (TParameters)shape.Materialize(new ZabbixGetSelection { Limit = ServerLimit }),
            _ => throw new ParameterBindingException(MyInvocation.BoundParameters.ContainsKey(nameof(Id))
                ? $"The piped object binds no parameter: the id it carries is 0, Zabbix's id for no {shape.Noun}, and it carries no other filter to read by."
                : $"The piped object binds no parameter: it carries no {shape.Api} id, name or filter to read by."),
        };
    }

    // Whether the command reads piped objects (or a hidden -InputObject given on the command line), each a selection
    // of its own, rather than the one selection the command line makes.
    private bool Piped => MyInvocation.ExpectingInput || _written?.Contains(nameof(InputObject)) == true;

    // Whether the piped record bound a reference filter of its own by property name (an Import-Csv row's HostId, a host
    // piped to Get-ZbxItem): what still narrows the read when the record's ids are 0.
    private bool RecordNarrows() => MyInvocation.BoundParameters.Keys.Any(key => _written?.Contains(key) != true && !_foreign.Contains(key)
        && GetType().GetProperty(key) is { PropertyType: { IsArray: true } type } property && type.GetElementType() is { IsGenericType: true } element
        && element.GetGenericTypeDefinition() == typeof(ZabbixReference<>)
        && property.GetValue(this) is not null);                                     // an empty cell binds no reference, and narrows nothing

    // The parameters written on the command line: what the pipeline binds is what a record adds to them.
    private HashSet<string>? _written;

    /// <inheritdoc/>
    protected override void BeginProcessing()
    {
        _written = [.. MyInvocation.BoundParameters.Keys];
        RefuseEmptyReferences();
        // The engine's paging (-First, -Skip, -IncludeTotalCount), counted here (Admits) across every query and every piped
        // record: -Skip passes over the first objects, then -First lets through at most its count. A query asks the server
        // for no more than that (ServerLimit).
        _firstLeft = PagingParameters.First;
        _skipLeft = PagingParameters.Skip;
        base.BeginProcessing();
    }

    // A reference filter written with $null, an empty name or 0 (a variable that held no host: -Host $h.HostId) names
    // nothing, and read as not given it would read every object, which a Remove- after it would delete. Refused, as -Id
    // $null and -Name '' are. A piped record's empty cell is another matter: it binds nothing (ZabbixPipedRecord).
    private void RefuseEmptyReferences()
    {
        foreach ((string key, object? value) in MyInvocation.BoundParameters)
        {
            if (value is not null || !MyInvocation.MyCommand.Parameters.TryGetValue(key, out ParameterMetadata? parameter) || !IsReference(parameter.ParameterType)) continue;
            ThrowTerminatingError(ZabbixErrors.From(new ZabbixParameterException("ZabbixReferenceEmpty", key,
                $"-{key} was given $null, an empty name or 0, which names no {Concept(key)}: reading without it would read every {ZabbixEntities.Of<TEntity>().Noun}. Leave -{key} out to read them all."), null));
        }

        static bool IsReference(Type type) => (type.IsArray ? type.GetElementType()! : type) is { IsGenericType: true } element
            && element.GetGenericTypeDefinition() == typeof(ZabbixReference<>);

        static string Concept(string parameter) => parameter.ToLowerInvariant();
    }

    // The objects -Skip still passes over.
    private ulong _skipLeft;

    // The objects -First still lets through; ulong.MaxValue (the engine's value when -First is not given) is no bound.
    private ulong _firstLeft;

    // Whether -First was given.
    private bool Paged => PagingParameters.First != ulong.MaxValue;

    // Whether -First has let through all it allows: no query is sent for the objects of a later record.
    private bool Exhausted => Paged && _firstLeft == 0;

    /// <summary>
    /// The <c>limit</c> the next query sends: <c>-Limit</c> when it is given; else, with <c>-First</c>, what <c>-First</c>
    /// can still let through plus what <c>-Skip</c> still passes over. No query needs more than that, so the limit cuts
    /// off nothing that a later record or query would have written. None when this side matches the names (the
    /// server's limit would count candidates, not matches), and none from <c>-First</c> for a count.
    /// </summary>
    private protected int? ServerLimit => _namesHere is not null ? null
        : Limit ?? (!Paged || CountOutput.IsPresent ? null
            : (int)Math.Min(int.MaxValue, Math.Max(1UL, Math.Min(_firstLeft, int.MaxValue)) + Math.Min(_skipLeft, int.MaxValue)));

    // The reference filters this record bound by a property it only shares the name of (DropForeignReferences).
    private HashSet<string> _foreign = [];

    /// <summary>
    /// Unbinds the reference filters a piped Zabbix record of another object bound by property name, and returns their
    /// names. The binder matches a property by its name alone, and the same name means different things on different
    /// records: an item's <c>TemplateId</c> is the template item it was inherited from, not a template, and a host's
    /// <c>ProxyId</c> is not a filter on its items. A reference filter takes a piped record's id only from a record of
    /// the filter's own object (<c>Get-ZbxHost | Get-ZbxItem</c>); a record that is not a Zabbix read record (a CSV
    /// row, a <c>[pscustomobject]</c>) names its references as the user wrote them, and binds them all.
    /// </summary>
    private HashSet<string> DropForeignReferences()
    {
        if (InputObject?.BaseObject is not { } piped || !ZabbixEntities.IsEntity(piped.GetType())) return [];
        HashSet<string> dropped = [];
        foreach (string key in MyInvocation.BoundParameters.Keys.ToArray())
        {
            if (_written?.Contains(key) == true) continue;
            PropertyInfo? property = GetType().GetProperty(key);
            if (property?.PropertyType is { IsArray: true } type && type.GetElementType() is { IsGenericType: true } element
                && element.GetGenericTypeDefinition() == typeof(ZabbixReference<>) && element.GetGenericArguments()[0] != piped.GetType())
            {
                property.SetValue(this, null);
                dropped.Add(key);
            }
        }
        if (piped is TEntity || !Route(piped)) return dropped;
        // The record selects through its own object's filter, so an -Id it bound by property name is an id of its own
        // object under another name (an item's TemplateId is the template item it came from, a discovery rule's ItemId is
        // the rule), never an id of this command's object. A command with no filter of the record's object keeps it: a
        // history read's -Id takes an item's ItemId.
        if (_written?.Contains(nameof(Id)) != true && MyInvocation.BoundParameters.ContainsKey(nameof(Id)))
        {
            Id = null;
            dropped.Add(nameof(Id));
        }
        return dropped;
    }

    // The reference filter a piped record set by its object rather than by a property name (Route), cleared after the record.
    private PropertyInfo? _routed;

    /// <summary>
    /// Whether the command has a reference filter of the piped record's own object, and gives the record to it when no
    /// property of the record bound it by name: a discovery rule's id is its <c>ItemId</c>, not the <c>-Discovery</c>
    /// filter's <c>DiscoveryId</c> alias, so <c>Get-ZbxDiscoveryRule | Get-ZbxItemPrototype</c> reads the rule's
    /// prototypes, as its help says.
    /// </summary>
    private bool Route(object piped)
    {
        foreach (PropertyInfo property in GetType().GetProperties())
        {
            if (property.PropertyType is not { IsArray: true } type || type.GetElementType() is not { IsGenericType: true } element
                || element.GetGenericTypeDefinition() != typeof(ZabbixReference<>) || element.GetGenericArguments()[0] != piped.GetType()
                || !property.IsDefined(typeof(ParameterAttribute))) continue;
            if (MyInvocation.BoundParameters.ContainsKey(property.Name)) return true;                // bound by name already
            object?[] arguments = [piped, null];
            if (element.GetMethod("TryFrom", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, arguments) is not true) continue;
            Array value = Array.CreateInstance(element, 1);
            value.SetValue(arguments[1], 0);
            property.SetValue(this, value);
            MyInvocation.BoundParameters[property.Name] = value;                         // forgotten with the record's other bindings
            _routed = property;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The selection a piped <see cref="InputObject"/> makes, or <see langword="null"/> when nothing is piped or the record
    /// bound other parameters by property name (the parameter set reads those).
    /// </summary>
    /// <exception cref="ParameterBindingException">
    /// The piped object selects nothing: a <see langword="null"/>, an id of 0, or a record that binds nothing and names
    /// nothing (a Zabbix record's <c>Name</c> is its own object's, never this command's object).
    /// </exception>
    private TParameters? PipedSelection(ZabbixEntityShape<TEntity> shape)
    {
        object? piped = InputObject?.BaseObject;
        if (piped is null)
        {
            // A piped $null names nothing, as the target commands refuse it (ZabbixTargetCmdlet); without a pipeline there
            // is nothing piped, and the command line selects.
            if (Piped) throw new ParameterBindingException($"The piped object binds no parameter: it is $null, which names no {shape.Noun}.");
            return default;
        }
        bool named = MyInvocation.MyCommand.Parameters.ContainsKey(nameof(Name));
        string? text = piped switch
        {
            string value => value,
            ulong id => id.ToString(CultureInfo.InvariantCulture),
            byte or ushort or uint or ulong or sbyte or short or int or long => Convert.ToString(piped, CultureInfo.InvariantCulture),
            _ => null,
        };
        if (text is null)
        {
            // A record: what it bound by property name selects. One that bound nothing selects by its Name, unless it is a
            // Zabbix record: a proxy piped to Get-ZbxHost names the proxy, never a host that shares its name.
            if (MyInvocation.BoundParameters.Keys.Any(key => key != nameof(InputObject) && _written?.Contains(key) != true && !_foreign.Contains(key))) return default;
            RefuseWrittenSelector(shape);
            bool zabbix = ZabbixPipedRecord.IsZabbixRecord(piped);
            text = named && !zabbix ? InputObject!.Properties["Name"]?.Value?.ToString() : null;
            if (text is null)
            {
                throw new ParameterBindingException("The piped object binds no parameter: " + piped switch
                {
                    TEntity => $"the {shape.Noun} carries no {shape.IdField}: read it with an output that includes the id.",
                    _ when zabbix => ZabbixPipedRecord.WhyUnbound(piped) + ".",
                    _ => $"it is not an id or a name, and it carries no {shape.Api} id{(named ? " or name" : string.Empty)}.",
                });
            }
            return NameSelection(shape, [text]);
        }
        RefuseWrittenSelector(shape);
        if (ulong.TryParse(text, CultureInfo.InvariantCulture, out ulong parsed))
        {
            return parsed != 0 ? (TParameters)shape.BuildIdSelection([parsed])
                : throw new ParameterBindingException($"The piped object binds no parameter: 0 is Zabbix's id for no {shape.Noun}.");
        }
        if (!named)
            throw new ParameterBindingException($"'{text}' is not a {shape.Api} id, and a {shape.Api} has no name to select by.");
        return NameSelection(shape, [text]);
    }

    // A piped id or name selects the objects itself: a -Id, -Name or -Filter written beside it would be dropped without a
    // word, and an object it filtered out acted on (piped on to Remove-), so the two are refused together, as the target
    // commands refuse them (ZabbixTargetCmdlet). A filter on piped objects is Where-Object's.
    private void RefuseWrittenSelector(ZabbixEntityShape<TEntity> shape)
    {
        string? selector = _written is null ? null : Array.Find([nameof(Id), nameof(Name), nameof(Filter)], _written.Contains);
        if (selector is null) return;
        ThrowTerminatingError(ZabbixErrors.From(new ZabbixParameterException("ZabbixTargetConflict", selector,
            $"-{selector} and the pipeline both say which {shape.Noun} to get: give one of them, or filter the piped objects with Where-Object."), MyInvocation.BoundParameters.GetValueOrDefault(selector)));
    }

    private ZabbixNamePattern[]? _namesHere;
    private int _admitted;

    // The -Name values written without a wildcard that no object written so far has matched (Get-Service's rule: a
    // name that finds nothing is an ObjectNotFound error, a pattern that finds nothing is not).
    private List<(string Written, ZabbixNamePattern Pattern)>? _unfound;

    /// <summary>
    /// <c>-Name</c> as a selection (<see cref="ZabbixNamePattern"/>). Names with no wildcard alone are one <c>filter</c>
    /// on the entity's name field: a name is matched exactly, as Zabbix stores it, as the SDK's tree and every
    /// resolution match it. A pattern is one <c>search</c> with <c>searchWildcardsEnabled</c> and <c>searchByAny</c>
    /// (<c>zbx_db_search</c> joins a field's patterns with the same glue as its fields), which ignores case. What the
    /// server cannot say — a <c>?</c>, an escaped <c>`*</c>, a name with no wildcard beside a pattern (the search ignores
    /// its case), or any name next to a caller's own <c>-Search</c>, which needs the fields AND-ed — is matched here
    /// instead (<see cref="Admits"/>), and <c>-Limit</c> then counts what is admitted rather than what the server sent.
    /// </summary>
    private TParameters NameSelection(ZabbixEntityShape<TEntity> shape, string[] names)
    {
        _admitted = 0;                                                                  // -Limit counts per query, as the server's limit does
        ZabbixNamePattern[] patterns = [.. names.Select(ZabbixNamePattern.Parse)];
        _unfound = [.. names.Zip(patterns).Where(name => !name.Second.HasWildcard)];
        bool callerSearch = Search is { Count: > 0 };
        if (!callerSearch && shape.NameFilterable && patterns.All(pattern => !pattern.HasWildcard))
        {
            return (TParameters)shape.Materialize(new ZabbixGetSelection
            {
                Filter = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal) { [shape.NameField] = patterns.Select(pattern => pattern.Literal).ToArray() },
                Limit = ServerLimit,
            });
        }
        if (callerSearch || patterns.Any(p => !p.Precise || !p.HasWildcard)) _namesHere = patterns;
        if (callerSearch) return (TParameters)shape.Materialize(new ZabbixGetSelection());
        return (TParameters)shape.Materialize(new ZabbixGetSelection
        {
            Search = new Dictionary<string, ZabbixFieldValue>(StringComparer.Ordinal) { [shape.NameField] = patterns.Select(p => p.Server).ToArray() },
            SearchWildcardsEnabled = true,
            SearchByAny = true,
            Limit = ServerLimit,
        });
    }

    /// <inheritdoc/>
    private protected override bool Admits(object? item)
    {
        if (item is not TEntity entity) return true;
        if (_namesHere is not null || _unfound is { Count: > 0 })
        {
            string? name = ZabbixEntities.Of<TEntity>().NameOf(entity);
            if (_namesHere is not null)
            {
                if (!_namesHere.Any(pattern => pattern.IsMatch(name))) return false;
                if (Limit is { } limit && ++_admitted > limit) return false;
            }
            _unfound?.RemoveAll(unfound => unfound.Pattern.IsMatch(name));
        }
        // The engine's paging, over everything the command writes, whichever query or piped record read it.
        if (_skipLeft > 0)
        {
            _skipLeft--;
            return false;
        }
        if (!Paged) return true;
        if (_firstLeft == 0) return false;
        _firstLeft--;
        return true;
    }

    /// <summary>The engine's error id for a piped object that binds no parameter (<c>ParameterBinderStrings.InputObjectNotBound</c>).</summary>
    internal const string EngineInputNotBound = ZabbixPipedRecord.EngineInputNotBound;

    // The ids piped records selected by, read together (TryBuffer).
    private readonly List<ulong> _pipedIds = [];

    /// <summary>How many piped ids one <c>.get</c> reads at most.</summary>
    internal const int PipedIdBatch = 100;

    /// <summary>
    /// Holds a piped record's id for one <c>.get</c> with the ids of the records around it, as <c>Set-</c> and
    /// <c>Remove-</c> batch theirs: <c>.get</c> takes a list of ids, and twenty piped ids would otherwise be twenty calls. Only a record
    /// that differs from the others by its id alone is held: one that bound anything else by property name (a history
    /// read's <c>ValueType</c>, a reference filter) reads on its own, and so does a count or a limited read, whose
    /// answer is per record, and a record whose ids are 0, which names no object and is refused on its own.
    /// </summary>
    private bool TryBuffer()
    {
        if (Limit is not null || CountOutput.IsPresent || PagingParameters.IncludeTotalCount.IsPresent || _written is null) return false;
        if (_written.Contains(nameof(Id)) || _written.Contains(nameof(Name)) || _written.Contains(nameof(Filter))) return false;
        if (MyInvocation.BoundParameters.Keys.Any(key => key is not (nameof(Id) or nameof(InputObject)) && !_written.Contains(key) && !_foreign.Contains(key))) return false;
        ulong[] ids;
        if (MyInvocation.BoundParameters.ContainsKey(nameof(Id)) && Id is { Length: > 0 })
        {
            ids = [.. Id.Where(id => id != 0)];
        }
        else
        {
            object? piped = InputObject?.BaseObject;
            string? text = piped switch
            {
                string value => value,
                ulong id => id.ToString(CultureInfo.InvariantCulture),
                byte or ushort or uint or ulong or sbyte or short or int or long => Convert.ToString(piped, CultureInfo.InvariantCulture),
                _ => null,
            };
            if (!ulong.TryParse(text, CultureInfo.InvariantCulture, out ulong parsed) || parsed == 0) return false;
            ids = [parsed];
        }
        if (ids.Length == 0) return false;
        _pipedIds.AddRange(ids);
        if (_pipedIds.Count >= PipedIdBatch) ReadPipedIds();
        return true;
    }

    // One .get for the held ids, the command line's other parameters applied as each record's would have been.
    private void ReadPipedIds()
    {
        if (_pipedIds.Count == 0) return;
        ulong[] ids = [.. _pipedIds.Distinct()];
        _pipedIds.Clear();
        // -First has let through all it allows: the held records' objects would not be written.
        if (Exhausted) return;
        _namesHere = null;
        _unfound = null;
        TParameters parameters = ApplyEntityFilters((TParameters)ZabbixEntities.Of<TEntity>().BuildIdSelection(ids));
        if (HasReferenceFilters)
        {
            if (!TryRun(cancellationToken => ApplyReferenceFiltersAsync(parameters, cancellationToken), out TParameters? refined, parameters)) return;
            parameters = refined;
        }
        Query(ZabbixClient, parameters);
    }

    /// <inheritdoc/>
    protected override void EndProcessing()
    {
        ReadPipedIds();
        base.EndProcessing();
    }

    /// <inheritdoc/>
    protected override void ProcessRecord()
    {
        try
        {
            ReadRecord();
        }
        finally
        {
            // The next record's keys are its own (ZabbixPipedRecord.Forget): what a record bound by property name decides
            // what it selects, and a key an earlier record left would make one that bound nothing read every object.
            if (_routed is { } routed)
            {
                routed.SetValue(this, null);
                _routed = null;
            }
            ZabbixPipedRecord.Forget(this, _written ?? []);
        }
    }

    // One record's read: the command line's, or one piped object's.
    private void ReadRecord()
    {
        // An -Id of zeros alone selects nothing: 0 is Zabbix's id for none, and no object has it.
        if (_written?.Contains(nameof(Id)) == true && Id is { } given && given.All(id => id == 0))
        {
            if (CountOutput.IsPresent) WriteObject(0L);
            else if (PagingParameters.IncludeTotalCount.IsPresent) WriteObject(PagingParameters.NewTotalCount(0, 1.0));
            return;
        }
        // -First has let through all it allows: a later record reads nothing more (only its count, when one is asked for).
        if (Exhausted && !PagingParameters.IncludeTotalCount.IsPresent) return;
        TParameters parameters;
        _foreign = DropForeignReferences();
        if (TryBuffer()) return;
        // A record read on its own reads after the ones held before it, so the output keeps the input's order.
        ReadPipedIds();
        try
        {
            parameters = ApplyEntityFilters(Selection());
        }
        catch (ZabbixParameterException refused)
        {
            ThrowTerminatingError(ZabbixErrors.From(refused, Search));
            return;
        }
        catch (ParameterBindingException unbound)
        {
            // One piped record that selects nothing: its error, and the next record. The engine's own id: InputObject
            // takes what the binder would have refused, so the refusal is the binder's, as on every other command.
            WriteError(new ErrorRecord(unbound, EngineInputNotBound, ErrorCategory.InvalidArgument, InputObject));
            return;
        }
        if (_namesHere is not null && CountOutput.IsPresent)
        {
            ThrowTerminatingError(new ErrorRecord(
                new PSArgumentException("-CountOutput counts on the server, which cannot match this -Name (a '?', an escaped '`*', or -Name with -Search); count the objects instead: (Get-... | Measure-Object).Count", nameof(CountOutput)),
                "ZabbixCountOutputNameNotServerSide", ErrorCategory.InvalidArgument, Name));
        }
        if (HasReferenceFilters)
        {
            if (!TryRun(cancellationToken => ApplyReferenceFiltersAsync(parameters, cancellationToken), out TParameters? refined, parameters)) return;
            parameters = refined;
        }
        // -IncludeTotalCount: the count of this query's selection, before -First and -Skip, written before its objects, as
        // the engine's paging writes it ("the number of objects in the data set ... followed by the objects").
        if (PagingParameters.IncludeTotalCount.IsPresent && !CountOutput.IsPresent
            && TryRun(cancellationToken => CountAsync(ZabbixClient, parameters, cancellationToken), out long total, parameters))
        {
            WriteObject(PagingParameters.NewTotalCount((ulong)total, 1.0));
        }
        if (Exhausted) return;
        Query(ZabbixClient, parameters);
        // A name with no wildcard that matched nothing is ObjectNotFound, non-terminating, once per name — unless the
        // read failed (its error says why) or counted, or -Limit or -First may have cut the match off.
        if (LastRunFailed || CountOutput.IsPresent || Limit is not null || Paged) return;
        string noun = ZabbixEntities.Of<TEntity>().Noun;
        foreach ((string written, _) in _unfound ?? [])
        {
            WriteError(new ErrorRecord(new ItemNotFoundException($"no {noun} named '{written}' was found on {Connected.Name}"),
                "ZabbixNameNotFound", ErrorCategory.ObjectNotFound, written));
        }
    }

    /// <summary>The one call: <c>WriteAll(cancellationToken =&gt; client.&lt;Entities&gt;.GetAsync(parameters, cancellationToken), parameters)</c>.</summary>
    /// <param name="client">The server.</param>
    /// <param name="parameters">The selection.</param>
    private protected abstract void Query(ZabbixClient client, TParameters parameters);

    /// <summary>
    /// Counts the objects <paramref name="parameters"/> selects (<c>countOutput</c>), for <c>-IncludeTotalCount</c>:
    /// <c>client.&lt;Entities&gt;.CountAsync(parameters, cancellationToken)</c>.
    /// </summary>
    /// <param name="client">The server.</param>
    /// <param name="parameters">The selection.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    private protected abstract Task<long> CountAsync(ZabbixClient client, TParameters parameters, CancellationToken cancellationToken);

    /// <summary>
    /// Whether any reference filter parameter (<c>item.get</c>'s <c>hostids</c>, <c>groupids</c>, ...) is bound — gates the extra resolution round
    /// trip in <see cref="ProcessRecord"/> so an ordinary call with none of them bound pays no extra <c>.get</c> and no
    /// second telemetry span. The base answers <see langword="false"/>; a generated <c>Get-</c> cmdlet with at least
    /// one reference filter parameter overrides it (and <see cref="ApplyReferenceFiltersAsync"/>) together.
    /// </summary>
    private protected virtual bool HasReferenceFilters => false;

    /// <summary>
    /// Resolves this command's reference filter parameters into the matching <c>*Ids</c> member
    /// of <paramref name="parameters"/> — one <see cref="ZabbixServerCmdlet.ResolveAsync{TEntity}"/> per distinct
    /// referenced entity type, before <see cref="Query"/> runs, so <c>-Filter</c> and a reference filter parameter
    /// compose (the reference parameters set the ids options this fills in; <c>-Filter</c>, still <see cref="Filter"/>
    /// itself, carries everything else). <typeparamref name="TParameters"/> is a record with <c>init</c> members (the
    /// same shape <see cref="Selection"/> builds with an object initializer), so each bound filter is folded in with
    /// <c>with</c> rather than a property set. Only called when <see cref="HasReferenceFilters"/> is
    /// <see langword="true"/>. The base returns <paramref name="parameters"/> unchanged; a generated <c>Get-</c>
    /// cmdlet with a reference filter parameter overrides it.
    /// </summary>
    /// <param name="parameters">The selection <see cref="Query"/> will run.</param>
    /// <param name="cancellationToken">The operation's token.</param>
    private protected virtual Task<TParameters> ApplyReferenceFiltersAsync(TParameters parameters, CancellationToken cancellationToken) => Task.FromResult(parameters);
}
