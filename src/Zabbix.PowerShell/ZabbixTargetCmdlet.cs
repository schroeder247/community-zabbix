// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Management.Automation;

namespace Community.Zabbix.PowerShell;

/// <summary>
/// Provides the base of a command that acts on objects of one kind it is given (every <c>Set-</c> and <c>Remove-</c>, and
/// the hand-written commands such as <c>Disable-ZbxHost</c>, <c>Unblock-ZbxUser</c> and <c>Clear-ZbxHistory</c>), in
/// <c>Get-</c>'s shape: three parameter sets, one for each way to say which objects. <c>-Name</c>
/// names them (<c>ByName</c>: exact, as Zabbix stores the name, one object per name), <c>-Id</c> gives their ids
/// (<c>ById</c>), and the default set (<c>Pipeline</c>) takes them from the pipeline through the hidden
/// <see cref="InputObject"/>: objects of <typeparamref name="TEntity"/>, ids, names, and records that carry an id or a
/// <c>Name</c> (an <c>Import-Csv</c> row). Only one of the three may say it: a pipeline beside <c>-Name</c> or
/// <c>-Id</c> is refused, and so is a command given none.
/// </summary>
/// <typeparam name="TEntity">The object acted on.</typeparam>
public abstract class ZabbixTargetCmdlet<TEntity> : ZabbixServerCmdlet
{
    /// <summary>Initializes the command; only the modules' own commands derive from this class.</summary>
    private protected ZabbixTargetCmdlet()
    {
    }

    /// <summary>
    /// The objects' names, each matched exactly, as Zabbix stores it. Abstract because its completer is keyed on the entity, and an
    /// attribute cannot take a type parameter: the derived class declares it with
    /// <c>[Parameter(Mandatory = true, Position = 0, ParameterSetName = ByName)]</c>, <c>[ZabbixName]</c> and
    /// <c>[ZabbixCompleter&lt;TEntity&gt;]</c>, or leaves it no <c>[Parameter]</c> when no name identifies the object.
    /// </summary>
    public abstract string[]? Name { get; set; }

    /// <summary>
    /// The objects' ids. Abstract for the reason <see cref="Name"/> is: the derived class declares it with
    /// <c>[Parameter(Mandatory = true, ParameterSetName = ById)]</c>, at position 0 when the object has no <c>-Name</c>.
    /// </summary>
    // -Id itself is the derived class's, typed as its object's id (ZabbixHostId[] on a host's command) so a piped record's
    // typed id binds as itself; the base reads and clears it as numbers here.
    private protected abstract ulong[]? IdValues { get; set; }

    /// <summary>The <c>-Id</c> parameter's name.</summary>
    private protected const string IdParameter = "Id";

    /// <summary>
    /// The parameter that says which objects, by its name: <see cref="Name"/> in the set <see cref="ZabbixParameterSets.ByName"/>,
    /// <c>-Id</c> in <see cref="ZabbixParameterSets.ById"/>, and none when the pipeline brings them. A command whose objects
    /// have a second id space reads its own sets too (<c>-GlobalMacroId</c>, and <c>-Name</c> beside <c>-Global</c>, on
    /// <c>Set-ZbxUserMacro</c>). Read once <see cref="Written"/> is set.
    /// </summary>
    private protected virtual string? Selector
        => ParameterSetName == ZabbixParameterSets.ByName ? nameof(Name) : ParameterSetName == ZabbixParameterSets.ById ? IdParameter : null;

    /// <summary>
    /// Why a piped object of <typeparamref name="TEntity"/> that carries no id the command's shape reads is not one of
    /// its objects, where the command knows more than that the id is missing (a host's macro piped to a command that is
    /// changing global macros); <see langword="null"/> for the general reason.
    /// </summary>
    /// <param name="entity">The piped object.</param>
    private protected virtual string? WhyNotATarget(TEntity entity) => null;

    /// <summary>
    /// The objects to act on, from the pipeline: an object a <c>Get-</c> command wrote, an id (a decimal text or an
    /// integer), or, where a name identifies the object, any other text as its name; a record without the object's id
    /// names it by its <c>Name</c>, so an <c>Import-Csv</c> row with an id or a <c>Name</c> column works.
    /// </summary>
    /// <remarks>
    /// Hidden, as <c>Get-</c>'s <c>InputObject</c> is: <c>-Name</c> and <c>-Id</c> are what a user writes, and a piped object
    /// is routed here (<see cref="Route"/>), the object of <typeparamref name="TEntity"/>, an id or a name as
    /// <see cref="ZabbixReference{TEntity}.TryFrom(object?, out ZabbixReference{TEntity}?)"/> reads it.
    /// The only parameter that takes a piped object by value, in every set (Learn, "Strongly Encouraged Development
    /// Guidelines", "Support Parameter Sets"): typed as the object itself, PowerShell would make a read record of any
    /// row it is given (a row's columns are changes, a record's fields are not), and two by-value parameters leave a
    /// piped id no set to choose. It also keeps the piped object for <see cref="ZabbixPipedRecord.DropForeign"/>.
    /// </remarks>
    [Parameter(ValueFromPipeline = true, DontShow = true)]
    public PSObject[]? InputObject { get; set; }

    /// <summary>What the command does to the objects, as its messages say it: <c>change</c>, <c>remove</c>.</summary>
    private protected abstract string Doing { get; }

    /// <summary>
    /// A piped record of another kind that is the same object, as its reference (a problem's event, which has the problem's
    /// id); <see langword="null"/> when <paramref name="value"/> is none. The base knows none.
    /// </summary>
    /// <param name="value">The piped object, unwrapped.</param>
    private protected virtual ZabbixReference<TEntity>? Equivalent(object value) => null;

    /// <summary>The parameters written on the command line: what the pipeline binds is what a record adds to them.</summary>
    private protected IReadOnlySet<string> Written { get; private set; } = new HashSet<string>();

    // Whether the command takes -Name: an object no name identifies (a host interface, a frontend module) has only -Id.
    private bool _named;

    /// <inheritdoc/>
    /// <remarks>
    /// Says which objects first, as a binding error would, before the connection is required: a pipeline beside
    /// <c>-Name</c> or <c>-Id</c> (<c>… | Set-ZbxHostGroup -Name new</c>, the rename a script wrote before <c>-NewName</c>)
    /// and a command given no objects at all are one terminating error each.
    /// </remarks>
    protected override void BeginProcessing()
    {
        Written = new HashSet<string>(MyInvocation.BoundParameters.Keys);
        _named = MyInvocation.MyCommand.Parameters.ContainsKey(nameof(Name));
        RefuseUnlessOneSource();
        base.BeginProcessing();
    }

    private void RefuseUnlessOneSource()
    {
        string noun = ZabbixEntities.Of<TEntity>().Noun;
        bool piped = MyInvocation.ExpectingInput;
        bool written = Written.Contains(nameof(InputObject));
        string? selector = Selector;
        // Two selectors bind together only in a set that has both as optional (a scope's): the binder refuses the rest.
        if (selector is not null && selector != nameof(Name) && Written.Contains(nameof(Name)))
        {
            ThrowTerminatingError(ZabbixErrors.From(new ZabbixParameterException("ZabbixTargetConflict", selector,
                $"-{nameof(Name)} and -{selector} both say which {noun} to {Doing}: give one of them."), MyInvocation.BoundParameters.GetValueOrDefault(selector)));
        }
        string? other = selector is null ? null : piped ? "the pipeline" : written ? "-" + nameof(InputObject) : null;
        if (selector is null && piped && written) (selector, other) = (nameof(InputObject), "the pipeline");
        if (selector is not null && other is not null)
        {
            string rename = selector == nameof(Name) && MyInvocation.MyCommand.Parameters.ContainsKey("NewName") ? $" To rename {Article(noun)}, give its new name to -NewName." : string.Empty;
            ThrowTerminatingError(ZabbixErrors.From(new ZabbixParameterException("ZabbixTargetConflict", selector,
                $"-{selector} and {other} both say which {noun} to {Doing}: give one of them.{rename}"), MyInvocation.BoundParameters.GetValueOrDefault(selector)));
        }
        if (selector is null && !piped && InputObject is not { Length: > 0 })
        {
            string ways = _named ? "its name to -Name, its id to -Id," : "its id to -Id";
            ThrowTerminatingError(ZabbixErrors.From(new ZabbixParameterException("ZabbixTargetMissing", _named ? nameof(Name) : IdParameter,
                $"Say which {noun} to {Doing}: give {ways} or pipe it in.")));
        }
    }

    /// <summary>
    /// The objects this record names, as references, routed by the parameter set: <c>-Name</c>'s names, <c>-Id</c>'s ids,
    /// or the piped objects. A piped Zabbix record keeps only what is its own of what it bound by property name
    /// (<see cref="ZabbixPipedRecord"/>), so a host's own fields are never sent back as changes. A piped object that names
    /// no <typeparamref name="TEntity"/> is refused as the binder refuses one (<c>InputObjectNotBound</c>), one error
    /// for each.
    /// </summary>
    /// <param name="references">The references the record names.</param>
    /// <returns>Whether the record names any object: <see langword="false"/> when every object it brought was refused.</returns>
    private protected bool TryTargets(out List<ZabbixReference<TEntity>> references)
    {
        references = [];
        string? selector = Selector;
        if (selector == nameof(Name))
        {
            references.AddRange((Name ?? []).Select(ZabbixReference<TEntity>.ByName));
            Progress.Select(references.Count);
            return references.Count > 0;
        }
        if (selector is not null)
        {
            references.AddRange((IdValues ?? []).Select(ZabbixReference<TEntity>.ById));
            Progress.Select(references.Count);
            return references.Count > 0;
        }
        // A piped $null binds the list as nothing at all, and is refused as one object.
        PSObject?[] given = InputObject is { } list ? list : new PSObject?[1];
        Progress.Select(given.Length);
        foreach (PSObject? item in given)
        {
            if (item?.BaseObject is { } piped && ZabbixPipedRecord.IsZabbixRecord(piped))
                ZabbixPipedRecord.DropForeign(this, piped.GetType(), Written, nameof(InputObject));
            if (Route(item, out string why) is { } reference)
            {
                references.Add(reference);
                continue;
            }
            WriteError(new ErrorRecord(new ParameterBindingException("The input object cannot be bound to any parameter of the command: " + why + "."),
                ZabbixPipedRecord.EngineInputNotBound, ErrorCategory.InvalidArgument, item));
        }
        return references.Count > 0;
    }

    // ZabbixReference.TryFrom's spellings (the object, an id, a name, a row carrying the id), then a row's Name; null and
    // why when the object names none. Id 0 is Zabbix's "none", never an object to act on.
    private ZabbixReference<TEntity>? Route(PSObject? item, out string why)
    {
        ZabbixEntityShape<TEntity> shape = ShapeOf<TEntity>();
        why = string.Empty;
        object? value = item?.BaseObject;
        if (value is null)
        {
            why = $"it is $null, which names no {shape.Noun}";
            return null;
        }
        if ((ZabbixReference<TEntity>.TryFrom(item, shape, out ZabbixReference<TEntity>? reference) ? reference : Equivalent(value)) is { } found)
        {
            // A command whose object no name identifies (a problem, an event) takes no name from the pipeline either: piped
            // text that is not an id would otherwise resolve as a name, and act on whatever object has it.
            if (found.Id is null && !_named)
            {
                why = $"'{found.Name}' is not {Article(shape.Noun)} id, and no name identifies {Article(shape.Noun)}";
                return null;
            }
            if (found.Id is not 0) return found;
            why = $"0 is Zabbix's id for no {shape.Noun}";
            return null;
        }
        if (value is PSCustomObject && _named && item!.Properties[nameof(Name)]?.Value is { } column
            && (column is PSObject wrapped ? wrapped.BaseObject : column) is string text && !string.IsNullOrWhiteSpace(text))
        {
            return ZabbixReference<TEntity>.ByName(text);
        }
        why = value switch
        {
            string => $"an empty text names no {shape.Noun}",
            TEntity entity => WhyNotATarget(entity) ?? $"the {shape.Noun} carries no {shape.IdField}: read it with an output that includes the id",
            System.Collections.IDictionary => ZabbixPipedRecord.WhyUnbound(value),
            PSCustomObject => $"it carries no {shape.IdField}{(_named ? " or Name" : string.Empty)}",
            _ => $"{Article(value.GetType().Name)} is not {Article(shape.Noun)}, its id{(_named ? " or its name" : string.Empty)}",
        };
        return null;
    }

    // The word with "a" or "an" by the sound it starts with, as the generated help writes it (ServiceHelp.Article): a vowel
    // letter but not the "you" of "user", or an acronym whose first letter's name starts with a vowel (an API token).
    private static string Article(string word)
    {
        string first = word.Split(' ')[0];
        bool an = first.Length > 1 && first.All(char.IsUpper)
            ? "AEFHILMNORSX".Contains(first[0], StringComparison.Ordinal)
            : char.ToLowerInvariant(word[0]) == 'u' ? word.StartsWith("un", StringComparison.OrdinalIgnoreCase) : "aeio".Contains(char.ToLowerInvariant(word[0]), StringComparison.Ordinal);
        return (an ? "an " : "a ") + word;
    }
}
