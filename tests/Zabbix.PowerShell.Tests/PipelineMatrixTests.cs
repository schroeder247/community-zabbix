// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
extern alias ZabbixGenerator;

using System.Collections;
using System.Management.Automation;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZabbixGenerator::Community.Zabbix.Generator;

namespace Community.Zabbix.PowerShell.Tests;

/// <summary>
/// The pipeline matrix, generated, not sampled.
/// Every parameter of every exported command that takes pipeline input and refers to a Zabbix object (a
/// <see cref="ZabbixReference{TEntity}"/>, a <see cref="ulong"/> naming an entity's id, or the hidden <c>-InputObject</c>
/// a <see cref="ZabbixTargetCmdlet{TEntity}"/> routes objects, ids and names of its entity through) is fed each input form —
/// (a) the typed entity, (b) a <c>[pscustomobject]</c> carrying the entity's id property, (c) a hashtable with that key,
/// (d) a bare id, (d') a bare name, (e) arrays of the id and of the entity, (f) an empty pipeline, (g) <c>$null</c> —
/// against a server that answers every method generically, and each form's outcome is decided from the parameter's own
/// metadata: bound means the piped id reaches the wire (and a name is resolved by one case-insensitive search first);
/// not bound means exactly <c>InputObjectNotBound</c>; empty sends no write; <c>$null</c> writes nothing. A form another
/// pipeline parameter of the same command takes instead is that parameter's case, not this one's.
/// </summary>
public sealed class PipelineMatrixTests
{
    private const string PipedId = "4711";
    private const string OtherId = "4712";
    private const string ServerId = "4242";
    private const string ServerName = "zbx-matrix";

    // A user macro's name is its macro, which the query types, so the server's one macro has a name a macro can have.
    private const string ServerMacro = "{$ZBX_MATRIX}";

    private static string NameOf(string api) => api == "usermacro" ? ServerMacro : ServerName;

    // The cases run in parts, each a test class of its own (PipelineMatrixCases0Tests to PipelineMatrixCases3Tests,
    // PipelineMatrixNames0Tests and PipelineMatrixNames1Tests, below): a class's tests run one
    // after another, and the 400 cases in this one class were the whole suite's longest path (110 s of a 137 s run).
    private const int CaseParts = 4;
    private const int NameParts = 2;

    /// <summary>One part of every (command, parameter) the matrix runs; the census below lists the ones it cannot and why.</summary>
    /// <param name="part">The part, from 0.</param>
    internal static TheoryData<string> CasesOf(int part) => [.. Matrix.All.Where(c => c.Skip is null).Select(c => c.Key).Where((_, index) => index % CaseParts == part)];

    // Builds every case's forms (6 s and more).
    [Trait("Category", "Slow")]
    [Fact]
    public void The_matrix_covers_every_reference_shaped_pipeline_parameter_or_says_why_not()
    {
        // The census: how many pipeline parameters exist, how many the matrix runs.
        IReadOnlyList<Matrix.Case> all = Matrix.All;
        string[] unexplained = [.. all.Where(c => c.Skip is { Length: 0 }).Select(c => c.Key)];

        Assert.Empty(unexplained);
        Assert.True(all.Count(c => c.Skip is null) >= 300, $"the matrix runs {all.Count(c => c.Skip is null)} cases");
        // A Set- or Remove- takes its objects through a hidden -InputObject typed PSObject (ZabbixTargetCmdlet routes
        // them), and so do the hand-written commands that act on what they are given (Disable-ZbxHost, Unblock-ZbxUser,
        // Set-ZbxHttpTest): the census reads it as a reference to the command's entity, or every one of them would leave
        // the matrix as "not a reference" without a test failing.
        string[] targets = [.. ModuleUnderTest.AllCmdlets.Where(type => Matrix.TargetOf(type) is not null).Select(type => type.GetCustomAttribute<CmdletAttribute>()!).Select(cmdlet => $"{cmdlet.VerbName}-{cmdlet.NounName}")];
        string[] routed = [.. all.Where(c => c.Skip is null && c.Key.EndsWith(" -InputObject", StringComparison.Ordinal)).Select(c => c.Key[..c.Key.IndexOf(' ', StringComparison.Ordinal)])];
        Assert.True(targets.Length >= 99, $"{targets.Length} commands take their objects through ZabbixTargetCmdlet");
        Assert.Empty(targets.Except(routed, StringComparer.Ordinal));
        var outcomes = all.Where(c => c.Skip is null).SelectMany(c => c.Forms()).GroupBy(f => f.Outcome).ToDictionary(g => g.Key, g => g.Count());
        // Currently 1,146 forms bind the piped id, 490 are refused and 614 are another parameter's case (a record
        // carrying the id binds by value). A Get-'s -Id does not take a piped id by value (ZabbixGetCmdlet's InputObject
        // takes ids and names, and its own tests cover them), and a generated New- and Set- take every field by property
        // name beside a hidden by-value InputObject (ZabbixPipedRecord); a Set-'s field refuses a typed record of another
        // object, which names nothing to change. The floor below keeps a regression from quietly shrinking the matrix.
        Assert.True(outcomes.GetValueOrDefault("bound") >= 1140 && outcomes.GetValueOrDefault("refused") >= 485,
            string.Join(", ", outcomes.Select(o => $"{o.Value} {o.Key}")));
    }

    // A_pipeline_parameter_takes_every_input_form_as_its_metadata_says, for one case.
    internal static async Task RunCaseAsync(string key)
    {
        Matrix.Case matrixCase = Matrix.All.Single(c => c.Key == key);
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        // The newest version the description covers, so no method is refused as not arrived yet. 8.0 keeps only
        // hostinterface.get of the interface methods, and the stand-ins for the others read the host's interfaces around
        // their write, which the generic server answers with the same one object every time (HostInterfaceEmulationTests
        // covers them): the interface commands meet 7.4, the newest version that has those methods.
        string command = matrixCase.Key[..matrixCase.Key.IndexOf(' ', StringComparison.Ordinal)];
        string version = command.EndsWith("-ZbxHostInterface", StringComparison.Ordinal) ? "7.4.16" : "8.0.0";
        server.On("apiinfo.version", "\"" + version + "\"").OnAny(Matrix.Answer);
        using Shell shell = Shell.Open();
        // With a trapper, for a command that answers with it (Resolve-ZbxTrapperEndpoint): the generic server's
        // hanode.get names no active node.
        shell.Connect(server, "-Trapper 127.0.0.1:10051");

        List<string> violations = [];
        foreach (Matrix.Form form in matrixCase.Forms())
        {
            int before = server.Calls.Count;
            Run run = shell.Invoke(form.Script, new Dictionary<string, object?> { ["piped"] = form.Input });
            (string Method, JsonElement Params, string? Authorization)[] calls = [.. server.Calls.Skip(before)];
            violations.AddRange(form.Check(run, calls).Select(v => $"{form.Name}: {v}"));
        }

        Assert.True(violations.Count == 0, key + "\n" + string.Join('\n', violations));
    }

    /// <summary>One part of every <c>Get-</c> that selects by <c>-Name</c>: the matrix's name rule, enumerated.</summary>
    /// <param name="part">The part, from 0.</param>
    internal static TheoryData<string> NamedGetsOf(int part) => [.. ModuleUnderTest.AllCmdlets
        .Where(type => type.GetProperty("Name")?.GetCustomAttributes<ParameterAttribute>(true).Any(use => use.ParameterSetName == ZabbixParameterSets.ByName) == true
            && type.BaseType is { IsGenericType: true } generic && generic.GetGenericTypeDefinition() == typeof(ZabbixGetCmdlet<,>))
        .Select(type => type.GetCustomAttribute<CmdletAttribute>()!)
        .Select(cmdlet => $"{cmdlet.VerbName}-{cmdlet.NounName}")
        .Order(StringComparer.Ordinal)
        .Where((_, index) => index % NameParts == part)];

    // A_name_that_matches_nothing_is_one_ObjectNotFound_and_a_pattern_is_none, for one command.
    internal static async Task RunNamedGetAsync(string command)
    {
        // Get-Service's rule: Get-X 'exact' that finds nothing writes ObjectNotFound (non-terminating, naming it); a
        // name with * or ? that finds nothing writes nothing (the generic server's one object is named otherwise).
        await using FakeZabbix server = await FakeZabbix.StartAsync();
        server.On("apiinfo.version", "\"8.0.0\"").OnAny(Matrix.Answer);
        using Shell shell = Shell.Open();
        shell.Connect(server);

        // A .get that requires an owner (hostdashboard.get's hostids) is given one.
        string owner = command == "Get-ZbxHostDashboard" ? " -Host " + ServerId : string.Empty;
        Run run = shell.Invoke($"{command} -Name 'zz-none', 'zz-*', 'z?-none'{owner}; 'after'");

        ErrorRecord error = Assert.Single(run.Errors);
        Assert.Equal(ErrorCategory.ObjectNotFound, error.CategoryInfo.Category);
        Assert.StartsWith("ZabbixNameNotFound,", error.FullyQualifiedErrorId, StringComparison.Ordinal);
        // As the command bound it (Get-ZbxUserMacro writes 'zz-none' as the macro {$ZZ-NONE}).
        Assert.Contains("zz-none", error.TargetObject?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("after", run.Output[^1].ToString());
    }

    /// <summary>The matrix's model: the cases, the forms, and the generic server.</summary>
    internal static class Matrix
    {
        private static readonly Lazy<IReadOnlyList<Case>> Built = new(Build);
        private static readonly Lazy<Dictionary<string, (string Id, string Name)>> Objects = new(ObjectFields);
        private static readonly Lazy<Dictionary<string, string>> Results = new(ResultShapes);

        public static IReadOnlyList<Case> All => Built.Value;

        /// <summary>The generic server: a get answers one object of its API object, a write answers its id.</summary>
        public static string Answer(string method, JsonElement parameters)
        {
            // An export is a document with one host and one template (Copy-ZbxItem narrows and retargets it; Copy-ZbxHost
            // and Copy-ZbxTemplate rename theirs).
            if (method == "configuration.export") return JsonSerializer.Serialize("""{"zabbix_export":{"hosts":[{"host":"zbx-matrix","items":[]}],"templates":[{"template":"zbx-matrix","name":"zbx-matrix"}]}}""");
            // What the description says the method answers: "ids:<key>" an id list under that key, "text" a string.
            if (Results.Value.TryGetValue(method, out string? result))
            {
                if (result.StartsWith("ids:", StringComparison.Ordinal)) return "{\"" + result[4..] + "\":[\"" + ServerId + "\"]}";
                if (result is "string" or "text") return "\"{}\"";
            }
            string api = method[..method.IndexOf('.', StringComparison.Ordinal)];
            if (!Objects.Value.TryGetValue(api, out (string Id, string Name) fields)) return "true";
            string verb = method[(api.Length + 1)..];
            if (verb == "get")
            {
                if (parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("countOutput", out JsonElement count) && count.ValueKind == JsonValueKind.True) return "\"1\"";
                // an object named by its id (an alert, a history row) answers the id under that one field
                var row = new Dictionary<string, string> { [fields.Name] = NameOf(api), [fields.Id] = ServerId };
                return "[" + JsonSerializer.Serialize(row) + "]";
            }
            return "{\"" + fields.Id + "s\":[\"" + ServerId + "\"]}";
        }

        private static Dictionary<string, (string Id, string Name)> ObjectFields()
        {
            ApiDescription description = ApiDescription.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "zabbix-api.json")));
            var fields = new Dictionary<string, (string Id, string Name)>(StringComparer.Ordinal);
            foreach (ServiceDescription service in description.Services)
            {
                if (description.Types.FirstOrDefault(t => t.Role == "read" && t.Object == service.Object) is not { } read) continue;
                if (ZabbixCmdletEmitter.EntityIdField(service, read) is not { } id) continue;
                fields[service.Object] = (id.Wire, ZabbixCmdletEmitter.EntityNameField(service.Object, read)?.Wire ?? id.Wire);
            }
            return fields;
        }

        private static Dictionary<string, string> ResultShapes()
        {
            ApiDescription description = ApiDescription.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "zabbix-api.json")));
            var results = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ServiceDescription service in description.Services)
                foreach (MethodDescription method in service.Methods)
                    results[method.Api] = method.Result;
            return results;
        }

        private static IReadOnlyList<Case> Build()
        {
            var cases = new List<Case>();
            foreach (Type type in ModuleUnderTest.AllCmdlets.OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                CmdletAttribute cmdlet = type.GetCustomAttribute<CmdletAttribute>()!;
                string name = cmdlet.VerbName + "-" + cmdlet.NounName;
                PipelineParameter[] pipeline = [.. PipelineParameters(type)];
                foreach (PipelineParameter parameter in pipeline)
                    cases.Add(new Case(name, type, cmdlet, parameter, pipeline));
            }
            return cases;
        }

        private static IEnumerable<PipelineParameter> PipelineParameters(Type type)
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>(true)];
                if (!uses.Any(u => u.ValueFromPipeline || u.ValueFromPipelineByPropertyName)) continue;
                string[] aliases = [.. property.GetCustomAttributes<AliasAttribute>(true).SelectMany(a => a.AliasNames)];
                yield return new PipelineParameter(property, uses, aliases, EntityOf(type, property), Routes(type, property));
            }
        }

        // The entity a parameter refers to: ZabbixReference<T>'s T; the hidden -InputObject a ZabbixTargetCmdlet<T> routes
        // (objects, ids and names of T) is T; an id (a ulong or a typed id) on a Get-'s -Id is the Get's entity; an id whose name or alias is
        // an entity's own id member (New-ZbxItem -HostId) is that entity.
        private static Type? EntityOf(Type cmdlet, PropertyInfo property)
        {
            Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (type.IsArray) type = type.GetElementType()!;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ZabbixReference<>)) return type.GetGenericArguments()[0];
            if (Routes(cmdlet, property)) return TargetOf(cmdlet);
            if (!IsId(type)) return null;                                          // a ulong, or the object's id type
            for (Type? t = cmdlet; t is not null; t = t.BaseType)
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ZabbixGetCmdlet<,>) && property.Name == "Id") return t.GetGenericArguments()[0];
            string[] names = [property.Name, .. property.GetCustomAttributes<AliasAttribute>(true).SelectMany(a => a.AliasNames)];
            return names.Select(n => n.EndsWith("Id", StringComparison.Ordinal) ? n[..^2] : null).Where(n => n is not null)
                .Select(n => typeof(ZabbixHost).Assembly.GetType("Community.Zabbix.Zabbix" + n)).FirstOrDefault(t => t is not null && Shape(t) is not null);
        }

        /// <summary>The entity a command acts on through <see cref="ZabbixTargetCmdlet{TEntity}"/>, or <see langword="null"/>.</summary>
        /// <param name="cmdlet">The command's type.</param>
        public static Type? TargetOf(Type cmdlet)
        {
            for (Type? t = cmdlet.BaseType; t is not null; t = t.BaseType)
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ZabbixTargetCmdlet<>)) return t.GetGenericArguments()[0];
            return null;
        }

        // The hidden router: the PSObject -InputObject a ZabbixTargetCmdlet takes its piped objects, ids and names through.
        private static bool Routes(Type cmdlet, PropertyInfo property) => property.Name == "InputObject" && TargetOf(cmdlet) is not null;

        /// <summary>Whether the entity's get takes its name field in <c>filter</c>: the shape's own answer.</summary>
        public static bool NameFilterable(Type entity)
        {
            object shape = typeof(ZabbixEntities).GetMethod(nameof(ZabbixEntities.Of))!.MakeGenericMethod(entity).Invoke(null, null)!;
            return (bool)shape.GetType().GetProperty("NameFilterable")!.GetValue(shape)!;
        }

        /// <summary>The entity's id and name members: C# property names read off the shape's wire fields.</summary>
        public static (string IdMember, string? NameMember)? Shape(Type entity)
        {
            MethodInfo tryGet = typeof(ZabbixEntities).GetMethod(nameof(ZabbixEntities.TryGet))!.MakeGenericMethod(entity);
            object?[] arguments = [null];
            if (!(bool)tryGet.Invoke(null, arguments)!) return null;
            object shape = arguments[0]!;
            string idField = (string)shape.GetType().GetProperty("IdField")!.GetValue(shape)!;
            string nameField = (string)shape.GetType().GetProperty("NameField")!.GetValue(shape)!;
            string? Member(string wire) => entity.GetProperties().FirstOrDefault(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name == wire)?.Name;
            return Member(idField) is { } idMember ? (idMember, Member(nameField)) : null;
        }

        public sealed record PipelineParameter(PropertyInfo Property, ParameterAttribute[] Uses, string[] Aliases, Type? Entity, bool Router = false)
        {
            public string Name => Property.Name;

            public bool ByValue => Uses.Any(u => u.ValueFromPipeline);

            public bool ByPropertyName => Uses.Any(u => u.ValueFromPipelineByPropertyName);

            // A ZabbixReference<T> takes an id, a name or the object, and so does the router, which makes one of each.
            public bool IsReference => Entity is not null && (Router || (Property.PropertyType.IsArray ? Property.PropertyType.GetElementType()! : Property.PropertyType).IsGenericType);

            public bool Answers(string property) => ByPropertyName && (string.Equals(Name, property, StringComparison.OrdinalIgnoreCase) || Aliases.Contains(property, StringComparer.OrdinalIgnoreCase));
        }

        public sealed record Form(string Name, string Script, object? Input, Func<Run, (string Method, JsonElement Params, string? Authorization)[], IEnumerable<string>> Check)
        {
            /// <summary>What the form asserts: bound (the id reaches the wire), refused, resolved by name, nothing written, or another parameter's case.</summary>
            public string Outcome { get; init; } = "nothing written";
        }

        public sealed class Case(string command, Type type, CmdletAttribute cmdlet, PipelineParameter parameter, PipelineParameter[] pipeline)
        {
            public string Key { get; } = command + " -" + parameter.Name;

            /// <summary>Why the matrix does not run this case (empty: no reason given, a defect of the matrix); null when it runs.</summary>
            public string? Skip { get; } = Reason(type, parameter);

            private static string? Reason(Type type, PipelineParameter parameter)
            {
                if (parameter.Entity is null) return "not a reference to a Zabbix object: bound by its own command's tests";
                if (Shape(parameter.Entity) is null) return "the entity has no shape (no id member)";
                if (!typeof(ZabbixServerCmdlet).IsAssignableFrom(type)) return "talks to no API server";
                if (type.GetProperty("Server")?.PropertyType == typeof(System.Net.DnsEndPoint[]))
                    return "speaks the server's own protocol past the API (a trapper): bound by its own command's tests";
                return null;
            }

            public IEnumerable<Form> Forms()
            {
                (string idMember, string? nameMember) = Shape(parameter.Entity!)!.Value;
                string call = Call();
                object typed = Entity(PipedId);
                var custom = new PSObject();
                custom.Properties.Add(new PSNoteProperty(idMember, PipedId));
                var hashtable = new Hashtable { [idMember] = PipedId };

                // A Set- takes the object it changes by value (its hidden -InputObject, which routes its own entity), which a
                // [pscustomobject] gives by carrying the changed object's id beside this one (an Import-Csv row of HostId and
                // ProxyId), so its other column binds.
                Type? changed = ChangedBy(type);
                // A Set- is told which objects to change by its pipeline, or by -Name/-Id, which a pipeline beside them is
                // refused for (ZabbixTargetCmdlet): a typed record of another object names none of the changed objects, so
                // the hidden -InputObject refuses it as the binder refuses an object no parameter takes, and none of its
                // properties reach the wire. (Before, the matrix wrote the changed object to -InputObject on the command
                // line and piped the other object for its properties alone.)
                bool foreign = changed is not null && !parameter.ByValue && parameter.Entity != changed;
                // A typed entity whose own property names a field another parameter requires, as another enum (a host
                // interface's Type, an InterfaceType, on New-ZbxItem, whose -Type is an ItemType), is refused for that
                // parameter by the binder before this one's value is used: the form is that parameter's case.
                bool clashes = parameter.Entity!.GetProperties().Any(property => pipeline.Any(other => other != parameter && other.Uses.Any(use => use.Mandatory) && other.Answers(property.Name)
                    && Nullable.GetUnderlyingType(property.PropertyType) is { IsEnum: true } given && Nullable.GetUnderlyingType(other.Property.PropertyType) is { IsEnum: true } taken && given != taken));
                bool typedBinds = !foreign && !clashes && (parameter.ByValue || parameter.Answers(idMember));
                // A record carrying the id by the entity's own id name binds by property name, and by value to a reference
                // parameter (ZabbixReference.TryFrom: an Import-Csv row of ids).
                bool customBinds = parameter.Answers(idMember) || (parameter.ByValue && parameter.IsReference);
                if (changed is not null && !parameter.ByValue && customBinds && Shape(changed) is { } target && target.IdMember != idMember)
                    custom.Properties.Add(new PSNoteProperty(target.IdMember, ServerId));
                bool valueBinds = parameter.ByValue;
                // A typed entity binds by property name through ANY property whose name the parameter answers to (a
                // trigger piped to New-ZbxTrigger binds its own Dependencies to -Dependency): what reaches the wire is
                // then that property, not the id, so such a form is the binder's documented behaviour, not this case's.
                string[] entityProperties = [.. parameter.Entity!.GetProperties().Select(p => p.Name)];
                bool typedByOther = !typedBinds && !foreign && entityProperties.Any(parameter.Answers);
                bool typedElsewhere = !foreign && (clashes || typedByOther || TakenElsewhere(p => p.ByValue || entityProperties.Any(p.Answers)));

                yield return Expect("a typed entity", "$piped | " + call, typed, typedBinds, typedElsewhere);
                yield return Expect("b [pscustomobject]", "$piped | " + call, custom, customBinds,
                    TakenElsewhere(p => p.Answers(idMember) || (p.ByValue && p.IsReference && Shape(p.Entity!)?.IdMember == idMember)));
                yield return Expect("c hashtable", "$piped | " + call, hashtable, bound: false, TakenElsewhere(p => false));
                yield return Expect("d bare id", "$piped | " + call, PipedId, valueBinds, TakenElsewhere(p => p.ByValue));
                // A command whose object no name identifies (no -Name: a problem, an event) refuses a bare name, as
                // ZabbixTargetCmdlet.Route does; PipedSelectionTests holds that refusal.
                bool named = type.GetProperty("Name")?.IsDefined(typeof(ParameterAttribute)) == true;
                if (parameter.IsReference && valueBinds && nameMember is not null && nameMember != idMember && named)
                    yield return new Form("d' bare name", "$piped | " + call, NameOf(parameter.Entity! == typeof(ZabbixUserMacro) ? "usermacro" : string.Empty), (run, calls) => ResolvedByName(run, calls, NameFilterable(parameter.Entity!), NameOf(parameter.Entity! == typeof(ZabbixUserMacro) ? "usermacro" : string.Empty))) { Outcome = "resolved by name" };
                // A copy names one copy, so it copies the first piped object and refuses the second
                // (ZabbixCopyNeedsOneSource): two imports under one -NewName would merge two objects into one copy.
                bool oneSource = type == typeof(Commands.CopyZbxHostCommand) || type == typeof(Commands.CopyZbxTemplateCommand);
                yield return Expect("e array of ids", "$piped | " + call, new object[] { PipedId, OtherId }, valueBinds, TakenElsewhere(p => p.ByValue), both: true, oneSource);
                // A Set- applies two records' values for the one object their own ids name as running them one by one would:
                // the later wins (the piped id is sent last), so only a by-value parameter sends both.
                bool lastWins = changed is not null && !parameter.ByValue;
                yield return Expect("e array of entities", "$piped | " + call, lastWins ? new[] { Entity(OtherId), typed } : new[] { typed, Entity(OtherId) }, typedBinds, typedElsewhere, both: !lastWins, oneSource);
                yield return new Form("f empty pipeline", "@() | " + call, null, (run, calls) => NoWrite(calls).Concat(run.Errors.Select(e => "error " + e.FullyQualifiedErrorId)));
                yield return new Form("g $null", "$null | " + call, null, (run, calls) => NoWrite(calls));

                object Entity(string id)
                {
                    object entity = Activator.CreateInstance(parameter.Entity!)!;
                    // As the server sends it: every other id the object carries is 0 when it has none, never absent.
                    foreach (PropertyInfo other in parameter.Entity!.GetProperties().Where(p => p.CanWrite && IsId(p.PropertyType) && p.Name.EndsWith("Id", StringComparison.Ordinal)))
                        other.SetValue(entity, IdOf(other.PropertyType, 0UL));
                    PropertyInfo own = parameter.Entity!.GetProperty(idMember)!;
                    own.SetValue(entity, IdOf(own.PropertyType, ulong.Parse(id, null)));
                    if (nameMember is not null && nameMember != idMember && parameter.Entity.GetProperty(nameMember) is { CanWrite: true } nameProperty && nameProperty.PropertyType == typeof(string))
                        nameProperty.SetValue(entity, ServerName + "-" + id);
                    return entity;
                }
            }

            // The object a generated Set- changes (the entity its hidden InputObject routes), or null for any other command.
            private static Type? ChangedBy(Type cmdlet)
            {
                for (Type? t = cmdlet.BaseType; t is not null; t = t.BaseType)
                    if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ZabbixSetCmdlet<,>)) return t.GetGenericArguments()[0];
                return null;
            }

            private bool TakenElsewhere(Func<PipelineParameter, bool> takes) => pipeline.Any(p => p != parameter && takes(p));

            private static Form Expect(string name, string script, object? input, bool bound, bool elsewhere, bool both = false, bool oneSource = false)
                => new(name, script, input, (run, calls) =>
                    bound ? oneSource && both ? OneSourceReached(run, calls) : Reached(run, calls, both)
                    : elsewhere ? []
                    : NotBound(run, calls))
                {
                    Outcome = bound ? "bound" : elsewhere ? "another parameter's case" : "refused",
                };

            private static IEnumerable<string> Reached(Run run, (string Method, JsonElement Params, string? Authorization)[] calls, bool both)
            {
                foreach (ErrorRecord error in run.Errors) yield return "error " + error.FullyQualifiedErrorId + ": " + error.Exception.Message;
                string wire = string.Join('\n', calls.Select(c => c.Method + " " + c.Params.GetRawText()));
                if (!wire.Contains(PipedId, StringComparison.Ordinal)) yield return "the piped id never reached the wire: " + Short(wire);
                if (both && !wire.Contains(OtherId, StringComparison.Ordinal)) yield return "the second piped id never reached the wire: " + Short(wire);
            }

            // The first piped object is copied and the second is one ZabbixCopyNeedsOneSource error that names it.
            private static IEnumerable<string> OneSourceReached(Run run, (string Method, JsonElement Params, string? Authorization)[] calls)
            {
                foreach (string problem in Reached(run with { Errors = [.. run.Errors.Where(e => !e.FullyQualifiedErrorId.StartsWith("ZabbixCopyNeedsOneSource,", StringComparison.Ordinal))] }, calls, both: false))
                    yield return problem;
                if (run.Errors.Count(e => e.FullyQualifiedErrorId.StartsWith("ZabbixCopyNeedsOneSource,", StringComparison.Ordinal) && e.Exception.Message.Contains(OtherId, StringComparison.Ordinal)) != 1)
                    yield return "the second piped object was not refused as a second source";
            }

            private static IEnumerable<string> ResolvedByName(Run run, (string Method, JsonElement Params, string? Authorization)[] calls, bool filterable, string lookup)
            {
                foreach (ErrorRecord error in run.Errors) yield return "error " + error.FullyQualifiedErrorId + ": " + error.Exception.Message;
                // A name is matched as Zabbix stores it: a .get whose filter names it, or, where the get's filter refuses the
                // name field (mfa.get, userdirectory.get), whose search names it, the module comparing what it answers.
                string condition = filterable ? "filter" : "search";
                if (!calls.Any(c => c.Method.EndsWith(".get", StringComparison.Ordinal) && c.Params.ValueKind == JsonValueKind.Object
                        && c.Params.TryGetProperty(condition, out JsonElement selected) && selected.GetRawText().Contains(lookup, StringComparison.Ordinal)))
                    yield return $"the name was not resolved by a {condition}: " + Short(string.Join('\n', calls.Select(c => c.Method + " " + c.Params.GetRawText())));
                if (!calls.Any(c => c.Params.GetRawText().Contains(ServerId, StringComparison.Ordinal) && !c.Params.GetRawText().Contains(lookup, StringComparison.Ordinal)))
                    yield return "the resolved id never reached the wire";
            }

            private static IEnumerable<string> NotBound(Run run, (string Method, JsonElement Params, string? Authorization)[] calls)
            {
                // Not bound: the binder says so (InputObjectNotBound), or the parameter's own transformation refuses the value
                // with its reason ("... is not a reference to a ZabbixHost: give its id, its name, or the object itself"). A
                // Get-'s, a Set-'s or a Remove-'s hidden InputObject takes every piped object, so the binder never refuses one
                // there: the command refuses it itself under the binder's own id (ZabbixPipedRecord.EngineInputNotBound), so a
                // script sees one id;
                // where a Get-'s piped parameter is mandatory (Get-ZbxHostDashboard -Host), the binder bound the object to
                // InputObject and refuses the record for the mandatory parameter it left unbound (InputObjectMissingMandatory).
                if (!run.Errors.Any(e => e.FullyQualifiedErrorId.StartsWith("InputObjectNotBound", StringComparison.Ordinal)
                        || e.FullyQualifiedErrorId.StartsWith("InputObjectMissingMandatory", StringComparison.Ordinal)
                        || e.FullyQualifiedErrorId.StartsWith("ParameterArgumentTransformationError", StringComparison.Ordinal)))
                    yield return "expected InputObjectNotBound or the transformation's refusal, got " + (run.Errors.Count == 0 ? "no error" : string.Join(", ", run.Errors.Select(e => e.FullyQualifiedErrorId)));
                foreach (string write in NoWrite(calls)) yield return write;
            }

            private static IEnumerable<string> NoWrite((string Method, JsonElement Params, string? Authorization)[] calls)
                => calls.Where(c => !c.Method.EndsWith(".get", StringComparison.Ordinal) && c.Method != "apiinfo.version").Select(c => "wrote " + c.Method);

            private static string Short(string text) => text.Length > 400 ? text[..400] + "…" : text;

            // The command with what its parameter set needs besides the piped parameter: a mandatory parameter gets a
            // plain value of its type, a change runs unprompted, a New- gets its required fields through -AdditionalProperty
            // (its own set, in which no field parameter is mandatory).
            private string Call()
            {
                string set = parameter.Uses.Select(u => u.ParameterSetName).FirstOrDefault(s => s != ParameterAttribute.AllParameterSets) ?? cmdlet.DefaultParameterSetName ?? ParameterAttribute.AllParameterSets;
                if (cmdlet.VerbName == VerbsCommon.New && type.GetProperty("AdditionalProperty") is not null)
                    set = ZabbixParameterSets.AdditionalProperty;
                var arguments = new List<string> { command };
                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (property.Name == parameter.Name || (property.Name == "AdditionalProperty" && set == ZabbixParameterSets.AdditionalProperty)) continue;
                    ParameterAttribute[] uses = [.. property.GetCustomAttributes<ParameterAttribute>(true)];
                    if (!uses.Any(u => u.Mandatory && (u.ParameterSetName == set || u.ParameterSetName == ParameterAttribute.AllParameterSets))) continue;
                    arguments.Add("-" + property.Name + " " + ValueOf(property.PropertyType));
                }
                if (cmdlet.SupportsShouldProcess) arguments.Add("-Confirm:$false");
                if (type.GetProperty("Force") is not null) arguments.Add("-Force");
                if (set == ZabbixParameterSets.AdditionalProperty)
                    arguments.Add("-AdditionalProperty @{ " + string.Join("; ", RequiredFields()) + " }");
                return string.Join(' ', arguments);
            }

            private string[] RequiredFields()
            {
                ApiDescription description = ApiDescription.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "zabbix-api.json")));
                string noun = type.Name["New".Length..^"Command".Length];
                TypeDescription? request = description.Types.FirstOrDefault(t => t.Role == "request" && t.Method?.EndsWith(".create", StringComparison.Ordinal) == true
                    && ("Zabbix" + t.Name) == "Zabbix" + noun + "CreateRequest");
                request ??= description.Types.FirstOrDefault(t => t.Role == "request" && t.Name == noun.Replace("Zbx", string.Empty, StringComparison.Ordinal) + "CreateRequest");
                if (request is null) return [];
                // A template is the owner a New- creates on in place of a host (-Template beside -Host): it fills hostid, as
                // templates share the host table.
                bool owner = parameter.Entity == typeof(ZabbixTemplate);
                return [.. request.Fields.Where(f => f.Required && f.Name != parameter.Name && !parameter.Aliases.Contains(f.Name) && !(owner && f.Wire == "hostid"))
                    .Select(f => f.Wire + " = " + Dummy(f.Kind))];
            }

            private static string Dummy(string kind) => kind switch
            {
                "string" => "'zbx-x'",
                // a typed grammar's text: what the record's type reads (ZabbixTypedFields)
                "itemkey" => "'zbx.x'",
                "usermacro" => "'ZBX_X'",
                "lldmacro" => "'ZBX_X'",
                "port" => "'10050'",
                "interval" or "duration" => "'1m'",
                "int" or "long" or "double" or "bool" => "0",
                "id" => "'1'",
                _ when kind.StartsWith("enum:", StringComparison.Ordinal) => "0",
                _ when kind.StartsWith("list:", StringComparison.Ordinal) => "@()",
                _ => "@{}",
            };

            private static string ValueOf(Type type)
            {
                Type t = Nullable.GetUnderlyingType(type) ?? type;
                if (t.IsArray) t = t.GetElementType()!;
                if (t == typeof(string)) return "'zbx-x'";
                if (t == typeof(System.Security.SecureString)) return "(ConvertTo-SecureString 'x' -AsPlainText -Force)";
                if (t == typeof(PSCredential)) return "([pscredential]::new('probe', (ConvertTo-SecureString 'x' -AsPlainText -Force)))";
                if (t.IsEnum) return "'" + Enum.GetNames(t)[0] + "'";
                if (IsId(t) || t.IsGenericType) return "'1'";
                if (t == typeof(int) || t == typeof(long)) return "1";
                if (t == typeof(Hashtable)) return "@{}";
                return "$null";
            }
        }
    }

    // An id property's value: a ulong, or the object's id type (docs/adr/0034-typed-ids.md), nullable or not.
    private static bool IsId(Type type) => (Nullable.GetUnderlyingType(type) ?? type) is var bare && (bare == typeof(ulong) || typeof(IZabbixId).IsAssignableFrom(bare));

    private static object IdOf(Type type, ulong value) => (Nullable.GetUnderlyingType(type) ?? type) is var bare && bare != typeof(ulong) ? Activator.CreateInstance(bare, value)! : value;
}

/// <summary>The first quarter of the matrix's cases.</summary>
public sealed class PipelineMatrixCases0Tests
{
    public static TheoryData<string> Cases => PipelineMatrixTests.CasesOf(0);

    [Theory, MemberData(nameof(Cases))]
    public Task A_pipeline_parameter_takes_every_input_form_as_its_metadata_says(string key) => PipelineMatrixTests.RunCaseAsync(key);
}

/// <summary>The second quarter of the matrix's cases.</summary>
public sealed class PipelineMatrixCases1Tests
{
    public static TheoryData<string> Cases => PipelineMatrixTests.CasesOf(1);

    [Theory, MemberData(nameof(Cases))]
    public Task A_pipeline_parameter_takes_every_input_form_as_its_metadata_says(string key) => PipelineMatrixTests.RunCaseAsync(key);
}

/// <summary>The third quarter of the matrix's cases.</summary>
public sealed class PipelineMatrixCases2Tests
{
    public static TheoryData<string> Cases => PipelineMatrixTests.CasesOf(2);

    [Theory, MemberData(nameof(Cases))]
    public Task A_pipeline_parameter_takes_every_input_form_as_its_metadata_says(string key) => PipelineMatrixTests.RunCaseAsync(key);
}

/// <summary>The last quarter of the matrix's cases.</summary>
public sealed class PipelineMatrixCases3Tests
{
    public static TheoryData<string> Cases => PipelineMatrixTests.CasesOf(3);

    [Theory, MemberData(nameof(Cases))]
    public Task A_pipeline_parameter_takes_every_input_form_as_its_metadata_says(string key) => PipelineMatrixTests.RunCaseAsync(key);
}

/// <summary>The first half of the <c>Get-</c> commands that select by <c>-Name</c>.</summary>
public sealed class PipelineMatrixNames0Tests
{
    public static TheoryData<string> NamedGets => PipelineMatrixTests.NamedGetsOf(0);

    [Theory, MemberData(nameof(NamedGets))]
    public Task A_name_that_matches_nothing_is_one_ObjectNotFound_and_a_pattern_is_none(string command) => PipelineMatrixTests.RunNamedGetAsync(command);
}

/// <summary>The second half of the <c>Get-</c> commands that select by <c>-Name</c>.</summary>
public sealed class PipelineMatrixNames1Tests
{
    public static TheoryData<string> NamedGets => PipelineMatrixTests.NamedGetsOf(1);

    [Theory, MemberData(nameof(NamedGets))]
    public Task A_name_that_matches_nothing_is_one_ObjectNotFound_and_a_pattern_is_none(string command) => PipelineMatrixTests.RunNamedGetAsync(command);
}
