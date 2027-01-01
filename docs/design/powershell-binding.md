<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# PowerShell binding: the native seams for a typed SDK module

The `Community.Zabbix` PowerShell module wraps a typed SDK in which every request and parameters type is a C# `record` with
`init` or settable properties and System.Text.Json source-generated metadata (wire-name remap, converters, `IReadOnlyList<T>`
nested lists, an `AdditionalFields` extension bag), 771 records in the merged model. A shell user writes hashtables,
`[pscustomobject]`s and arrays of them. This document surveys the seams PowerShell itself offers for turning one into
the other and back, with a verdict per seam, and closes with [what the module does](#what-the-module-does).

PowerShell SDK citations are PowerShell 7.6 (`view=powershellsdk-7.6.0` / `view=powershell-7.6`). Claims confirmed by
running code on pwsh 7.6 are marked **measured**; claims not backed by a Learn page or a measurement are marked
**unverified**. Where this document disagrees with the PowerShell cmdlet development guidelines or the shape of the
PowerShell team's own cmdlets, the guidelines win and this document is corrected ([the precedence
rule](decisions.md#precedence)).

---

## 1. `PSTypeConverter` / `Update-TypeData -TypeConverter` / `TypeConverterAttribute`

**APIs**
- `PSTypeConverter` (abstract, `System.Management.Automation`): `CanConvertFrom`/`ConvertFrom`/`CanConvertTo`/
  `ConvertTo`, all taking `(object value, Type type, IFormatProvider, bool ignoreErrors)`. It is associated with a
  target type by `Update-TypeData -TypeName <FullName> -TypeConverter <Type>`, by a `<TypeConverter>` entry in a
  `types.ps1xml` file, or by `[TypeConverter(typeof(MyConverter))]` on the target type.
  https://learn.microsoft.com/dotnet/api/system.management.automation.pstypeconverter?view=powershellsdk-7.6.0
- *"Unlike System.ComponentModel.TypeConverter, PSTypeConverter can be applied to a family of types (like all types
  derived from System.Enum)."* The family behaviour is the engine's own; for user types the association is one
  registration per concrete type. There is no wildcard `-TypeName`.
  https://learn.microsoft.com/powershell/scripting/developer/ets/typeconverters?view=powershell-7.6
- `LanguagePrimitives.ConvertTo(object, Type[, IFormatProvider])`: language-standard conversions first (they cannot be
  overridden; they include `IDictionary` → `Hashtable` and enumerable → array), then `TypeConverter` and
  `PSTypeConverter`, then `Parse` methods, single-argument constructors, cast operators and `IConvertible`.
  https://learn.microsoft.com/dotnet/api/system.management.automation.languageprimitives.convertto?view=powershellsdk-7.6.0

**Measured behaviour**

1. A hashtable binds to a record with `init`-only properties **with no converter at all**, for scalar properties:
   `[MyRecord]@{...}`, `LanguagePrimitives.ConvertTo($hashtable, [MyRecord])` and a `[MyRecord]$Param` parameter all
   succeed. The engine recurses into a nested collection property typed `T[]` or `List<T>` (an `object[]` of
   hashtables becomes an array of records). **measured**
2. It **fails on an `IReadOnlyList<T>` property** with `PSInvalidCastException: Cannot convert the "System.Object[]"
   value ... to type "System.Collections.Generic.IReadOnlyList`1[...]"`. The engine does not try to build a `List<T>`
   for an interface-typed collection. `IReadOnlyList<T>` is the shape the SDK's generator emits for every nested list,
   so the native path covers none of the SDK's nested lists. **measured**
3. A `PSTypeConverter` registered **on the nested element type** does not help: the binder fails at the collection
   before it asks for any element conversion. **measured**
4. A `PSTypeConverter` registered **on the outer type** does work, for casts and for parameter binding, because the
   converter's own `ConvertFrom` then owns the whole object graph and can build the `IReadOnlyList<T>` itself.
   **measured**
5. One shared converter class works for every record type. A record with no positional parameter list has a public
   parameterless constructor, so construction needs no special case. Two traps: a singleton hashtable given for a
   collection property is itself `IEnumerable` and is misread as a sequence of `DictionaryEntry` unless the converter
   tests for `IDictionary` first; and `LanguagePrimitives.ConvertTo(pscustomobject, typeof(Hashtable))` throws
   `PSInvalidCastException`, because the `IDictionary` → `Hashtable` conversion fires only for a source that already
   implements `IDictionary`, so a `[pscustomobject]` has to be flattened from its own properties. **measured**

**Verdict: fits, with one adaptation.** `PSTypeConverter` is the native seam for "many shapes for one type", and one
class serves every record: each registration points at the same converter. The converter, not the
engine, must own recursion into `IReadOnlyList<T>`. Changing the generator to emit `List<T>` or `T[]` for PowerShell's
sake would invert the layering and give up the read-only contract.

---

## 2. `IDynamicParameters` + `RuntimeDefinedParameterDictionary`

**APIs**
- `IDynamicParameters`: one method, `object? GetDynamicParameters()`.
  https://learn.microsoft.com/dotnet/api/system.management.automation.idynamicparameters?view=powershellsdk-7.6.0
- Timing, from Learn: *"This method will be called after all formal (command-line) parameters are set, but before
  `BeginProcessing()` is called and before any incoming pipeline objects are read. Therefore, parameters which allow
  input from the pipeline may not be set at the time this method is called, even if the parameters are mandatory."*
  https://learn.microsoft.com/dotnet/api/system.management.automation.idynamicparameters.getdynamicparameters?view=powershellsdk-7.6.0
- `RuntimeDefinedParameterDictionary : Dictionary<string, RuntimeDefinedParameter>` is the usual return type.
  https://learn.microsoft.com/dotnet/api/system.management.automation.runtimedefinedparameterdictionary?view=powershellsdk-7.6.0
- The canonical example is "a parameter that appears depending on another parameter's value", which is the shape of a
  `-Type`-dependent `details` block.
  https://learn.microsoft.com/powershell/scripting/developer/cmdlet/cmdlet-dynamic-parameters?view=powershell-7.6

**Consequences**
- The dynamic set can depend only on parameters bound from the command line, never on pipeline input (documented
  timing).
- Tab completion of a dynamic parameter after `-Type Http` works in practice, because the formal parameters are bound
  first. **unverified** here.
- `Get-Help` cannot show a dynamic parameter unless it is asked in a context where the revealing parameter's value is
  known, so discoverability and help quality drop relative to a static parameter set. **unverified**, and not
  contradicted by Learn.
- `GetDynamicParameters()` runs once per invocation, not per pipeline item; its cost is negligible next to an API call.

**Verdict: partial fit.** It is the sanctioned tool for "parameters vary by `-Type`", but it cannot follow pipeline
input, it weakens help, and it re-creates per-type parameter metadata that must still come from the records. Use it only
for narrow, high-value cases; first check whether a record-typed parameter, bound from a hashtable through §1's
converter, already is the `details` input.

---

## 3. `PSPropertyAdapter`: `AdditionalFields` as first-class properties

**APIs**
- `PSPropertyAdapter` (abstract, public): *"User-defined property adapter... used to expose a simplified version of the
  type adapter API."* Members include `GetProperty(object, string)`, `GetProperties(object)`,
  `GetPropertyTypeName(PSAdaptedProperty)`, `GetTypeNameHierarchy(object)`.
  https://learn.microsoft.com/dotnet/api/system.management.automation.pspropertyadapter?view=powershellsdk-7.6.0
- Precedent: `Microsoft.PowerShell.Cim.CimInstanceAdapter : PSPropertyAdapter` is how `Get-CimInstance` exposes a CIM
  instance's dynamic properties as `$ci.SomeProperty` without static .NET properties.
- Registration: `Update-TypeData -TypeAdapter <Type>` or a `<TypeAdapter>` entry in `types.ps1xml`.
  https://learn.microsoft.com/powershell/module/microsoft.powershell.utility/update-typedata?view=powershell-7.6

**Verdict: fits.** One adapter, registered for every read record with an `AdditionalFields` bag, surfaces each key of
the bag as an adapted property, so `$result.newfield` works for a field the model does not carry. The adapter must
return the record's CLR properties first and the bag's keys after them, or `Get-Member` and `Format-List` lose the
modelled properties.

One measured load-order fact: a `<TypeAdapter>` resolves its type name against already-loaded assemblies when the types
file is processed (a `<TypeConverter>` resolves lazily). The manifest's `RequiredAssemblies` loads before
`TypesToProcess`, so the assembly that holds the adapted record types must be listed there; without it every adapter
registration fails on a clean `Import-Module` with "The adapted type … is not valid." **measured**

---

## 4. ETS type data: `AliasProperty`, `ScriptProperty`, `DefaultDisplayPropertySet`, views

**APIs**
- `AliasProperty` (a new name for an existing property) and `ScriptProperty` (computed, `$this` in scope), declared in
  `types.ps1xml` or by `Update-TypeData -MemberType`.
  https://learn.microsoft.com/powershell/scripting/developer/cmdlet/extending-properties-for-objects?view=powershell-7.6
  https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_types.ps1xml?view=powershell-7.6
- `-DefaultDisplayPropertySet` on `Update-TypeData`, and table/list/wide views in a `format.ps1xml`, shape default
  output.
  https://learn.microsoft.com/powershell/module/microsoft.powershell.utility/update-typedata?view=powershell-7.6
- A `types.ps1xml` listed in the manifest's `TypesToProcess` is the packaging that "just works" on `Import-Module`.
- Security: *"Restricted endpoints, such as JEA, must not expose the `Update-TypeData` command... ScriptProperty members
  might be evaluated in FullLanguage mode, even when the session is configured to use a more restrictive language
  mode."* A module that may run in a constrained endpoint should not ship `ScriptProperty` members.

**Verdict: fits, for output.** Type data augments objects that already exist; it does not construct records from
hashtables (that is §1's job). Generated views replace hand-written ones.

---

## 5. `ArgumentTransformationAttribute` versus `PSTypeConverter`

**APIs**
- `ArgumentTransformationAttribute` (abstract): override `Transform(EngineIntrinsics, object)`. *"The transformation
  might change the object, convert the type, or even load a file or AD object based on the name... If multiple
  transformations are defined on a parameter, they will be invoked in series."*
  https://learn.microsoft.com/dotnet/api/system.management.automation.argumenttransformationattribute?view=powershellsdk-7.6.0
- Precedent: DSC's `ArgumentToConfigurationDataTransformationAttribute` turns a file path into a hashtable for
  `-ConfigurationData` and passes anything else through.
  https://learn.microsoft.com/dotnet/api/microsoft.powershell.desiredstateconfiguration.argumenttoconfigurationdatatransformationattribute?view=powershellsdk-7.6.0

**Where they differ.** A transformation attribute is scoped to one declared parameter on one command and runs before
that parameter's validation. A `PSTypeConverter` is scoped to a target type, everywhere the engine converts to it:
casts, and binding on any command that takes the type.

**Verdict: `PSTypeConverter` for record coercion.** Coercion is a property of the type, so it is declared once per type
(by the generator), not once per parameter on every command that takes the type. A transformation attribute stays the
tool for transforms that are genuinely about one parameter, such as a connection given by name or object, or the flat
`@{ env = 'x' }` tag shorthand.

---

## 6. `IValidateSetValuesGenerator`, `ArgumentCompletions`, `IArgumentCompleterFactory`

**APIs**
- `IValidateSetValuesGenerator` (PowerShell 6.0+): `string[] GetValidValues()`, passed to
  `ValidateSetAttribute(Type)`; values are computed at validation and completion time.
  `CachedValidValuesGeneratorBase` adds caching. Microsoft precedent: `ValidateCultureNamesGenerator`.
  https://learn.microsoft.com/dotnet/api/system.management.automation.ivalidatesetvaluesgenerator?view=powershellsdk-7.6.0
  https://learn.microsoft.com/dotnet/api/system.management.automation.cachedvalidvaluesgeneratorbase?view=powershellsdk-7.6.0
- `ArgumentCompletionsAttribute`: static completion, explicitly not validated.
  https://learn.microsoft.com/dotnet/api/system.management.automation.argumentcompletionsattribute?view=powershellsdk-7.6.0
- `IArgumentCompleterFactory` + `ArgumentCompleterFactoryAttribute` (7.2+): one parameterized completer class serving
  many parameters.
  https://learn.microsoft.com/dotnet/api/system.management.automation.iargumentcompleterfactory?view=powershellsdk-7.6.0

**Verdict, by use case**
- Wire enums (item type, interface type): a generated `enum` parameter; PowerShell validates and completes enum
  parameters natively.
- Names that exist only on the connected server (hosts, groups, templates): `IValidateSetValuesGenerator` (with
  `CachedValidValuesGeneratorBase`) fits when the set must be enforced; a completer factory fits when the value is only
  suggested. The module takes the second: `ZabbixCompleterAttribute<TEntity>`, an `ArgumentCompleterFactoryAttribute`,
  completes names against the connected server, and the server itself refuses a name that does not exist.
- Ids of those objects: the same completer, listing the objects by name and inserting the id
  (`ZabbixIdCompleterAttribute<TEntity>`), on every typed id parameter the generator emits and the hand-written ones.
- Item keys: the server's keys on the host the command names (`ZabbixItemKeyCompleterAttribute`, `item.get` with
  `search.key_`), and an agent's keys from its session or Zabbix's built-in set (`ZabbixAgentKeyCompleterAttribute`).
- Suggested but open values: `ArgumentCompletions` or a completer factory.

---

## 7. `-Filter`: a scriptblock or a hashtable

**APIs**
- `ScriptBlock.Ast` exposes a parsed `ScriptBlockAst`; the AST is public and walkable.
  https://learn.microsoft.com/dotnet/api/system.management.automation.language.scriptblockast.getscriptblock?view=powershellsdk-7.6.0
- `Where-Object { $_.Prop -eq 'x' }` is the PowerShell mental model of a filter.
  https://learn.microsoft.com/powershell/module/microsoft.powershell.core/where-object?view=powershell-7.6
- Precedent for a friendly server-side filter: the ActiveDirectory module's `-Filter <String>` ("the PowerShell
  Expression Language", parsed by the module) beside the raw `-LDAPFilter`.
  https://learn.microsoft.com/powershell/module/activedirectory/get-aduser?view=windowsserver2025-ps

**Comparison.** A hashtable maps one to one onto Zabbix's `filter`/`search` objects, which are themselves key →
value-or-array maps; it needs no parsing and loses nothing. A scriptblock reads better but must be walked, a recognized
subset (`$_.Prop -eq/-like/-in value`, `-and`) translated, and everything else refused, because a silent fall-back to
client-side filtering defeats server-side selection at scale. Zabbix's filter language is key → value matching, not a
boolean language, so most of what a scriptblock can say has no wire form.

**Verdict: keep the hashtable.** A scriptblock compiler is rejected. If one is ever wanted, it should recognize only the
subset above and fail loudly on anything else.

---

## 8. PowerShell's JSON and `PSObject` → `Hashtable`

- `ConvertTo-Json` is implemented on Newtonsoft Json.NET, a different JSON stack from the SDK's source-generated
  System.Text.Json contract. It writes C# property names, ignores `JsonPropertyName`, cannot see the records'
  converters (flags, ids, `ZabbixOutput<TRecord>`, `ZabbixInterval`), and `ConvertFrom-Json` turns an ISO-looking string into a `DateTime` the
  server never sent. A typed record nested in a hashtable and serialized through it is written with the wrong names
  (measured: `CreateMissing` instead of `createMissing`, which the wire contract then drops).
  https://learn.microsoft.com/powershell/module/microsoft.powershell.utility/convertto-json?view=powershell-7.6
- `Microsoft.PowerShell.Commands.JsonObject.ConvertToJson(object, ref ConvertToJsonContext)` is public, and so is the
  nested `ConvertToJsonContext` struct (`IsNestedPublic` is `True` on pwsh 7.6; `IsPublic` is always `False` for a
  nested type, which is easy to misread). It is callable, but it is the same Newtonsoft stack. **measured**
- There is no built-in "flatten any `PSObject` into a `Hashtable`" (§1, item 5); a module flattens
  `$obj.PSObject.Properties` itself.

**Verdict: PowerShell's JSON must never produce wire JSON.** The wire is the SDK's System.Text.Json contract, reached
from the module's C# code. `ConvertTo-Json` is for display only.

---

## What the module does

The module implements the verdicts above:

- **Input.** One `ZabbixRecordConverter : PSTypeConverter` is the `<TypeConverter>` of every request, parameters and
  nested-request record, registered by a generated `Community.Zabbix.types.ps1xml` (emitted by `Zabbix.Generator`'s
  `ZabbixTypesEmitter`) that the manifest loads through `TypesToProcess`. The records are `Zabbix.Api`'s generated
  output, so the registration lives in the module's types file, not in a `[TypeConverter]` attribute on the records.
  PowerShell's own parameter binder calls the converter for `-Filter`, a record-typed parameter, a nested record list
  and a `[Community.Zabbix.Requests.ZabbixHostCreateRequest]@{…}` cast; no cmdlet calls a binder. `-Filter` is the entity's typed
  `*GetParameters` record, to which a hashtable binds through the converter.
- **Inside the converter.** `ZabbixJsonBinder` remaps keys to wire names recursively, by C# name or `JsonPropertyName`,
  refuses a key the contract does not know with `ArgumentException`, and deserializes once through the SDK's JSON
  contract (`ZabbixJson.Options`, its source-generated context), which builds every `IReadOnlyList<T>` itself. Loose
  shell values (hashtable, `[ordered]`, `[pscustomobject]`, arrays of them, at any depth) are walked into
  System.Text.Json by `ZabbixJsonShape`; a typed record nested in a hashtable is written through its own `JsonTypeInfo`.
  PowerShell's `JsonObject` is not used.
- **Per-parameter shapes.** The flat tag hashtable (`@{ env = 'x'; role = 'y' }`, one tag per key) is pre-shaped by a
  transformation attribute and then bound by the converter. `-AdditionalProperty` merges last, over the named parameters,
  because a merge onto a built request is not a value conversion; two `-AdditionalProperty` keys that resolve to one wire field
  with different values are refused.
- **Untyped JSON fields.** A field whose shape Zabbix does not fix (schema kind `json`: `New-ZbxModule -Configuration`,
  `New-ZbxHttpTestStep -Posts`) is a `JsonElement` parameter, to which PowerShell has
  no conversion. The generator puts `ZabbixJsonAttribute`, a transformation, on every such parameter: a hashtable, an
  `[ordered]` dictionary, a `[pscustomobject]` or an array of them is walked by `ZabbixJsonShape`, a string is read as
  JSON text, a `JsonElement` passes through. A transformation, not a `PSTypeConverter` for `JsonElement`: the target is
  a BCL type, and a converter registered for it would change every module's conversions to it in the session.
- **Server addresses.** Every `-Server` (and `Connect-ZbxServer -Trapper`) is `DnsEndPoint[]`, the nodes of one
  HA cluster tried in order: `ZabbixEndPointAttribute` reads each string through `ZabbixEndPoint.Parse`, so `host`,
  `host:port`, an IPv6 address and `[ipv6]:port` need no `-Port`. `Start-ZbxActiveAgent -Server` is the `ServerActive`
  text: one string is that grammar (`'a;b'` fails over, `'a,b'` sends to two destinations), and a list is one HA
  cluster, as everywhere else (`ZabbixServerActiveAttribute`). `Get-ZbxAgentItem -Agent` is an agent's `DnsEndPoint`,
  whose port is 10050 when the text names none.
- **Text in Zabbix's grammars.** A parameter whose field is one of Zabbix's grammars (an update interval, a length of
  time, a port, the allowed hosts, an item key: `-Delay`, `-History`, `-Timeout`, `-Port`, `-TrapperHosts`, `-Key`, the
  housekeeper's periods) is the SDK's type for it (`ZabbixInterval`, `ZabbixDuration`, `ZabbixPort`, `ZabbixItemKey`;
  `-TrapperHosts` an array of `ZabbixPeer` entries), so `Get-Command` and the help name the type, and the value is read
  once, at binding. The engine's own conversion can't bind it: in argument mode PowerShell reads an unquoted `90d` as the
  decimal 90, `1y` as an sbyte and `30s` as a short ([about_Numeric_Literals](https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_numeric_literals)),
  and converting that number would bind `-History 90d` as 90 seconds, silently. So every such parameter carries
  `ZabbixValueAttribute<T>`, a transformation, which receives the argument before the engine converts it: the number
  comes wrapped with the text it was typed as, and the transformation reads that text with `T`. A `T` binds as given, a
  `TimeSpan` as the length Zabbix writes (`90d`), an `IPAddress` or an `IPNetwork` as the entry that allows it, and
  anything else as `T` reads its text; on `-TrapperHosts` text and an array's elements are joined with commas and read
  as the list Zabbix writes, and on a parameter that takes several values (`Copy-ZbxItem -Key`) an array binds element
  by element. Text `T` refuses is a `ParameterArgumentTransformationError` that names the parameter and carries the
  SDK's message, before the command runs. A user macro (`{$HISTORY}`) and an LLD macro (`{#DELAY}`) are values every
  one of these types holds, so they bind as before. The generator declares each grammar field's parameter so, `New-ZbxHost`'s
  one-interface `-InterfacePort` included, and the hand-written commands follow (`Set-ZbxHousekeeping`,
  `Set-ZbxAuthentication -JitProvisionInterval`, `New-` and `Set-ZbxHttpTest -Delay`). `ParameterShapeTests` holds
  every such parameter to the type and the attribute, by the type of the request record's member, and
  `GrammarParameterWireTests` sends each form a script writes through every one of them. A record piped into a `Set-`
  binds its own fields by property name, so they're read the same way: a value the SDK can't read stops that record's
  binding with the same error, where it used to be dropped before the request was built. Expression mode is the
  engine's own: an unquoted `90d` there is the decimal 90 before any binding (`@{ History = 90d }` sends 90), so text in
  a hashtable or a variable is quoted (`'90d'`). Every `-Key` that names an item by its key is a `ZabbixItemKey` bound
  the same way (`Send-ZbxData`, `Send-ZbxHistory`, `Copy-ZbxItem`, `Write-ZbxProxyHistory`, `Start-ZbxWatch`,
  `Get-ZbxAgentItem`, `Test-ZbxAgentItem`, `Initialize-ZbxAgentHost`), and none completes item names, which are not
  keys: a piped row whose key Zabbix would refuse is that row's one binding error, and the other rows go on. An agent
  handler is registered under a key's name, not a key, so its parameter is `-KeyName`, text (`New-`, `Register-` and
  `Unregister-ZbxAgentHandler`, and the binding's `KeyName`). A discovery check's key is `-CheckKey`, text: an SNMP OID
  for an SNMP check (`SNMPv2-MIB::sysDescr.0` is no item key), so `New-ZbxNetworkDiscoveryCheck` names it apart from
  every `-Key` (`cmdlets.builders.parameterNames` in `schema/overlay.json`).
- **Switches and Booleans from text.** A switch a generated command takes by property name (`New-ZbxHost -UseIP`, `New-ZbxTrigger
  -ManualClose`, `New-ZbxTriggerPrototype -ManualClose`) carries `ZabbixSwitchTextAttribute`, because an
  `Import-Csv` row carries every column as text and the binder converts no text to a switch: a row's `False` bound
  nothing, silently, and an empty cell bound as present. The transformation reads `True`, `False`, `1` and `0` (any
  case) as given, and any other text is the record's binding error. An empty cell is not given: a transformation cannot
  leave a parameter unbound (a refusal is a binding error, after which the binder binds the cell as present), so it binds
  the cell as false, and the `New-` and `Set-` bases unbind it before they read the record
  (`ZabbixPipedRecord.DropEmptyCells`): the field keeps its default and is not sent. A bare `-ManualClose` and
  `-ManualClose:$false` pass through as they are. A `bool?` field a generated command takes by property name
  (`-FollowRedirects`, `-AllowTraps`, `Set-ZbxTrigger -ManualClose`, …) carries `ZabbixBooleanTextAttribute` for the same reason: the
  binder converts no text to a `bool?`, so a row's `False` bound nothing and the object kept the server's value. It reads
  the same four words, binds an empty cell as `null` (the field is not sent, so no unbinding is needed), and refuses other
  text as the record's binding error. `ParameterShapeTests` holds every such parameter to it.
- **An empty cell is not given, whatever the column.** The binder casts `''` to `0` for a number, to an empty length of time and to
  a list of one empty element, so `DropEmptyCells` unbinds every parameter whose cell is empty, text included. A cell the binder can't cast (an
  enum's name) it passes over by itself, by property name only, but a transformation's refusal is the whole row's error. So a
  transformation hands empty text on instead of refusing it (`ZabbixPipedRecord.IsEmptyCell`), and the cast that fails after it leaves
  the parameter unbound in the pipeline and is a binding error on the command line. What is written on the command line is never
  dropped: `-Description ''` clears the field. `ParameterShapeTests.Empty_text_is_never_what_refuses_a_row` holds every parameter to it.
- **Numbers, dates and times under any culture.** A binary cmdlet's binding converts with the session's culture
  ([about_Type_Conversion](https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_type_conversion)),
  but the engine reads text as a number, and writes a number as text, in the invariant culture whatever the binder
  asks (`LanguagePrimitives`' `ConvertStringToReal` and `ConvertNumericToString`): a row's `99.9` binds `-Slo` as 99.9
  and `Send-ZbxData web-01 app.load 1.5` sends `1.5` under de-DE too, so no number parameter carries a transformation
  of its own, and `CultureBindingTests` holds the engine to it. Dates and times are not left to the binder:
  `ZabbixClockAttribute`, `ZabbixDurationAttribute`, `ZabbixTimeOfDayAttribute` and `ZabbixDateAttribute` (a report's
  `DateOnly`, which the binder read with the session's culture) read text in the invariant culture.
- **Selecting a read by ID.** Generated reads take the identifier in the default `All` set. That includes
  `-Id` on `Get-ZbxHost` and `-Item` on `Get-ZbxHistory`. Keeping the identifier in this set lets PowerShell
  bind the record's own ID alongside a reference such as the host of an item. A second set requiring the ID
  would have the same parameter names, and PowerShell would still select the default.
- **Naming a copy.** `Copy-ZbxHost web-01 web-02` and `Copy-ZbxHost -Id 42 web-02` take the new name in
  the next free position. When piping the source, write `$source | Copy-ZbxHost -NewName web-02`.
  `Copy-ZbxTemplate` follows the same rules.
- **Which objects a `Set-` or `Remove-` acts on.** They take them as `Get-` does (`ZabbixTargetCmdlet<TEntity>`), and so
  do the hand-written commands that act on the objects they are given (`Disable-ZbxHost`, `Copy-ZbxTemplate`,
  `Unblock-ZbxUser`, `Set-ZbxHttpTest`, …): `-Name` at position 0 (exact, as Zabbix stores the name, one object per name), `-Id` (`ulong[]`,
  the type `Get-`'s `-Id` has) or the pipeline, each its own parameter set, `Pipeline` the default. The pipeline goes
  through a hidden `-InputObject <PSObject[]>` in every set, the only parameter that takes a piped object by value
  (Learn, "Cmdlet Parameter Sets"); it routes each object through `ZabbixReference<T>.TryFrom` (the object, an id, a
  name, a record carrying the id), else a row's `Name`, so `Import-Csv` rows with a `Name` or a `HostId` column work.
  It is not typed as the object (`ZabbixHost[]`): PowerShell would make a read record of any row by its parameterless
  constructor, and the command could no longer tell a row, whose columns are changes, from a record, whose fields must
  not be sent back (`ZabbixPipedRecord`). A pipeline beside `-Name` or `-Id`, and a command given no objects, are each
  one terminating error before the connection is needed (`ZabbixTargetConflict`, `ZabbixTargetMissing`); `-Name`
  refuses a number or an object at binding (`ZabbixNameAttribute`, `Get-`'s `-Name` too), so an id written where a name
  goes is not looked up as a name. A `Set-`'s own name field is `-NewName`, named only, as `Rename-Item`'s. A
  relationship command names the objects it relates for what they are, by value at position 0, as `Add-LocalGroupMember
  -Member` does: `Add-ZbxHostGroupMember -Member`, `Add-ZbxHostTemplate -Host`, `Add-ZbxTag -Host` (or any tagged object from the
  pipeline, with the tag as `-Name` and `-Value` or as `-Tag`); none of them takes anything by property name, so a piped event's `Name` is never a
  tag.
- **An object with a second id space: global macros.** A global macro is a user macro record with an id of its own
  (`globalmacroid`, a `ZabbixGlobalMacroId`) and methods of its own (`usermacro.createglobal`, `updateglobal`,
  `deleteglobal`), so the user macro commands take it as a scope (`cmdlets.objects.usermacro.scope` in the overlay) and
  no second noun does: `Get-ZbxUserMacro -Global` already reads them, and Az and Graph put a scope on the command of the
  resource (`-Scope`, `-Global`). `New-ZbxUserMacro -Global` is a parameter set, `Global`, with the fields a global
  macro has; `-Host`, `-Template` and `-Configuration` are in the object's own sets only, so the binder refuses them
  beside the switch. `Set-` and `Remove-` have two sets for the scope: `Global`, where the switch is mandatory and
  `-Name` and `-GlobalMacroId` are optional (the command reads which was given, and both is `ZabbixTargetConflict`), and
  `GlobalById`, `-GlobalMacroId` alone. Three sets like the object's own (`GlobalPipeline`, `GlobalByName`,
  `GlobalById`) were built and measured: with the switch mandatory in more than one set and none of them the default,
  the engine can't tell which set a piped object is for and refuses `3 | Set-ZbxUserMacro -Global` as
  `AmbiguousParameterSet`. For the same reason `New-ZbxUserMacro` declares `-Global` only in the `Global` set.
  The default `Fields` set and `Global` both accept `-AdditionalProperty` directly. Each checks the required
  macro and value after binding each row.
  This lets a row supply just the description when the caller names both required fields. A record that
  `Get-ZbxUserMacro -Global` wrote is a global macro wherever it is piped, with or without the switch: the first piped
  object says which kind the command acts on, a record of the other kind is refused with the reason, and a parameter a
  global macro has no field for (`-Origin`) beside a piped global macro is `ZabbixParameterOutOfScope` for that object.
  `Remove-ZbxUserMacro -PassThru` writes the id of what it deleted, typed as what it is.
- **What a New- requires.** A field the server requires unconditionally is `Mandatory` in a generated `New-`'s default
  set (`Fields`), so a console asks for it and a script that leaves it out is refused at binding
  (`MissingMandatoryParameter`, or `InputObjectMissingMandatory` for a piped row without the column). `-AdditionalProperty`
  is its own set, mandatory there, in which every field parameter is optional: the hashtable may carry the field, and the
  command checks it once merged (`ZabbixRequiredFieldMissing`). A requirement that depends on another field (an item's
  `master_itemid` for a dependent item) stays optional.
- **A New-'s owner, a host or a template.** `-Host` and `-Template` are one choice that the command checks after
  binding, not two parameter sets: neither is `Mandatory`, both given is `ZabbixOwnerConflict`, and neither (with no
  `hostid` in `-AdditionalProperty`) is `ZabbixRequiredFieldMissing`. Sets were built and measured, and they make a
  piped template impossible. Every generated `New-` takes a piped object by value through the hidden `-InputObject`,
  which is in every set; the engine's first pipeline pass binds it without coercion, and the set check that follows a
  successful bind (`CmdletParameterBinderController.BindPipelineParametersPrivate`, then `ValidateParameterSets`)
  makes the default set current while it is still valid. The by-property-name passes then can't bind the other set's
  mandatory parameter, so `Get-ZbxTemplate -Id 10001 | New-ZbxItem …` fails per object with
  `InputObjectMissingMandatory` ("did not contain the information required to bind all mandatory parameters:
  HostReference"), and a template set as the default fails the same way for a piped host. `Get-Command -Syntax` shows
  both as optional, so the help of each says that exactly one of them is given.
- **References to one object and credentials.** `ZabbixReference<T>` carries a `[TypeConverter]` naming
  `ZabbixReferenceConverter`, a `PSTypeConverter` over `ZabbixReference<T>.TryFrom`, so the type casts from a name, an id,
  the object or a row carrying the id, and a script function can declare it; a command's own parameter keeps the
  transformation for its policy (id 0 dropped, a name refused where only ids will do). An id field of an object a name identifies on the whole server is a
  `ZabbixReference<T>` named for the object, resolved all or nothing before the call (`Set-ZbxHost -Proxy proxy-01`,
  `New-ZbxUser -Role 'User role'`), its id's name its alias (`-ProxyId`, which a piped proxy binds); ids of objects whose
  names repeat across hosts stay ids. A user name and a password the request carries as two fields are also one
  `PSCredential` with `[Credential]` (`-Credential`, `-IpmiCredential`, `-BindCredential`, `-HttpCredential`), never
  bound by property name, and refused beside either half of the pair (`ZabbixCredentialConflict`).
- **Parameter names and aliases.** A generated parameter is named by the words of its wire field
  (`schema/words.json`); no other spelling is kept as an alias, because an alias is permanent API once released. An alias stays only where it binds what a name cannot:
  `-Id` on a hand-written command's own object parameter where it has no `-Id` of its own (`Show-ZbxPage -InputObject`;
  a command that acts on the objects it is given takes a real `-Id`); a piped object's own id property on a reference
  filter, an owner or a reference to one object (`-HostId` on `Get-ZbxItem -Host`, `-TemplateId` on a `New-` that creates
  on a host or template, `-ProxyId` on `-Proxy`), which is how `Get-ZbxHost | Get-ZbxItem` binds by property name; the spelling of a name that would hide a `PSCmdlet` member
  (`-Host` for `-HostName`, `-HostReference`; the property's name is `cmdlets.objects.<object>.unhide` in
  `schema/overlay.json`, else the name followed by `Value`); the one name host-like objects share for a field (`-Name`,
  `-DisplayName`, for the objects `cmdlets.objects.<object>.names` lists) and, on their `New-`, the names their read records
  give it (`HostName`, `VisibleName`), so a row exported from `Get-ZbxHost` creates the host it names (a `Set-` takes no
  such alias: a row of read records would send back the visible name the host already has); and PowerShell's own path and
  computer aliases (`-PSPath`, `-LP`, `-ComputerName`).
  `ModuleShapeTests.Every_parameter_alias_binds_what_a_name_cannot` holds the rule.
  Above the words, the cmdlet guidelines decide the name ([Strongly Encouraged Development
  Guidelines](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/strongly-encouraged-development-guidelines),
  SD03 and SC01; [standard parameter names](https://learn.microsoft.com/powershell/scripting/developer/cmdlet/standard-cmdlet-parameter-names-and-types)):
  where a standard name fits (`-Name`, `-Id`, `-InputObject`, `-PassThru`, `-Force`, `-Credential`, `-Path` and
  `-LiteralPath`, `-ComputerName`), the parameter takes the standard name and a more specific name is its alias;
  parameter names are singular, also for arrays; one concept takes one name and one type on every command of the three
  modules; `-Name` names the resource the command's noun is, so a session's own commands take its name as `-Name`
  (`Stop-ZbxSession -Name`) and a command that acts on something in it as `-Session`
  (`Register-ZbxAgentHandler -Session`, `Initialize-ZbxAgentHost -Session`); and a file is `-Path` (wildcards, alias
  `-PSPath`) with a separate `-LiteralPath`, at position 0 on an
  `Import-` command as on `Import-Csv`. A machine to reach keeps its Zabbix name with `-ComputerName` as its alias
  (`Get-ZbxAgentItem -Agent`), as the PowerShell team's own `Test-Connection -TargetName` keeps `-ComputerName` as an
  alias. The
  commands that do not meet these rules yet are listed under [the documented
  divergences](decisions.md#documented-divergences-to-be-closed).
- **Output.** One `ZabbixAdditionalFieldsAdapter : PSPropertyAdapter` is the `<TypeAdapter>` of every read record, so
  an unmodelled wire field reads as `$obj.<field>`; it returns the CLR properties first, then the bag's keys. The
  manifest lists `Community.Zabbix.Api.dll` in `RequiredAssemblies` so the adapter registrations resolve. The same types
  file gives every read record a `DefaultKeyPropertySet` (`PSStandardMembers`), its name, or its id where it has none, so
  a bare `Sort-Object`, `Group-Object` or `Compare-Object` uses it rather than the records' text. A generated
  `Community.Zabbix.format.ps1xml` gives every read record a table, list and wide view of what a person reads, with no
  id, hash or secret in any of them ([ADR 0031](../adr/0031-human-centred-views.md)); the one `ScriptProperty` member is
  a user macro's bare `Name`.
- **Not used.** Hand-written coercion, `LanguagePrimitives.ConvertTo` as the binder, PowerShell's JSON as the wire
  contract, `ArgumentTransformationAttribute` as the general seam, module-wide `IDynamicParameters`, and a scriptblock
  `-Filter`.
