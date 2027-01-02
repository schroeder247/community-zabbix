<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Building and testing

How to build the repository, run the test suites, and run the live tests against real Zabbix servers. Every gate below
is also run by CI (`.github/workflows/ci.yml`).

## The tiers

| Tier | When | What runs | Command or job |
| --- | --- | --- | --- |
| Inner loop | On your machine, any time | Both suites without the slow tests and those that start a process ([Traits](#traits)), with no floor | `dotnet test --solution Zabbix.slnx -p:ZabbixInnerLoop=true` |
| Push | Every push to `main` | Build and both suites on Linux (Release), Windows and macOS (Debug), each suite on `net10.0` and on `net11.0`. Linux checks repository tests, format, the clean tree, [security regressions](#security-regression-gate), packaging, versions and module installation. CI also runs the Native AOT smoke for each target, the PowerShell 7.7 import and a live smoke against Zabbix 8.0. | `ci.yml` jobs `scope`, `build`, `aot`, `powershell-7-7`, `smoke` |
| Pull request | Every pull request; a new commit cancels the run of the one before it | The same without macOS, whose runners queue longest (main runs it on every push). A pull request that changes only the site's documents (`docs/`, the top-level Markdown, `docfx.json`, `toc.yml`) builds and tests on Linux alone, which still runs the tests that read the documents and the pack | `ci.yml` jobs `scope`, `build`, `aot`, `powershell-7-7`, `smoke` |
| Nightly | 03:17 UTC, only when `main` moved since the last nightly that passed | The live matrix on 7.0, 7.4 and 8.0, every Get-Help example included | `ci.yml` jobs `changes`, `live` |
| On demand | A dispatch of `ci.yml` | The live matrix, whatever moved; with its `live` input cleared, as the nightly decides | `ci.yml` jobs `changes`, `live` |
| Release | A `v*` tag | Release build, both suites with PostgreSQL, pack, publish | `release.yml` |

On your machine:

```bash
dotnet test --solution Zabbix.slnx -p:ZabbixInnerLoop=true    # the inner loop: no Category=Slow, no Category=Process, no floor
dotnet test --project tests/Zabbix.Tests -p:ZabbixInnerLoop=true  # the SDK's suite alone, when you change only the libraries
dotnet test --solution Zabbix.slnx                            # both suites whole, with their floors, as CI runs them on your system
dotnet test --solution Zabbix.slnx -c Release                 # the same on the Release build, as CI's Linux leg and the release run it
```

- **The PowerShell suite** sets the inner loop's pace: each of its tests opens a runspace with the three modules, and most
  start a server of their own, so it takes about two minutes however it's filtered; `Zabbix.Tests` alone takes a fraction of that.
- **A new pull request commit** cancels the preceding run for that pull request. Pushes, scheduled runs and dispatches let an active run finish.
- **The live smoke** (`smoke`) starts the lab's Zabbix 8.0 and PostgreSQL on the runner and runs
  `tests/lab/live.sh --versions 8.0 csharp pester sweep`: the C# live classes, the Pester live suite and the leak sweep,
  without the Get-Help examples, which take most of a live job.
- **The nightly** first reads this workflow's runs (job `changes`, with the run's own token and `actions: read`): when the
  last scheduled run that passed tested the commit `main` is at, the live matrix doesn't run. A nightly that failed
  doesn't count, so the next one runs again.
- **Test failures** show as annotations, and each suite's job summary lists its results and its slowest tests
  (`--report-gh`, from `Microsoft.Testing.Extensions.GitHubActionsReport`). Run as an executable, a suite prints its
  slowest tests itself with `--show-slowest-tests 25`; under `dotnet test` the SDK draws the summary and leaves them out.
- **NuGet packages** are cached by every job that restores, keyed by the lock files (`actions/setup-dotnet`'s `cache`).

## Build and the gates

The .NET 11 SDK is pinned by `global.json`. Every package and both suites build for `net10.0` and `net11.0`
([ADR 0029](adr/0029-target-frameworks.md)), and `dotnet test` runs each suite's two builds, so the `net10.0` runs need
the .NET 10 runtime and the ASP.NET Core 10 runtime in the SDK's folder; installing the .NET 10 SDK beside the pinned one
brings both, as CI does (`setup-dotnet` with `dotnet-version: 10.0.x`). `tests/lab/linux.sh` installs them into its
container.

```bash
dotnet build Zabbix.slnx -warnaserror                        # every analyzer rule is an error, CS1591 included
dotnet format whitespace Zabbix.slnx --verify-no-changes     # the format gate: the build enforces the rest
dotnet test --solution Zabbix.slnx                           # both suites, with their executed-test floors
dotnet pack Zabbix.slnx -c Release -warnaserror              # package validation
dotnet pack Zabbix.slnx -c Release -warnaserror -m:1 -p:ZabbixSbom=true  # as CI packs: with each package's SPDX SBOM
```

The format gate checks whitespace only. The build already fails on every style and analyzer rule
(`EnforceCodeStyleInBuild` and warnings as errors, `Directory.Build.props`), so a full `dotnet format --verify-no-changes`
only ran those rules a second time: two minutes of CI's Linux leg. A full `dotnet format` is still how to apply their
fixes while you work. CI's Linux leg builds once, in Release, and checks that build: it runs the format gate, tests it,
and packs it with `--no-build`:

```bash
dotnet build Zabbix.slnx -c Release -warnaserror
dotnet format whitespace Zabbix.slnx --verify-no-changes
results=$(mktemp -d)
dotnet test --solution Zabbix.slnx -c Release --no-build --max-parallel-test-modules 2 \
  -p:ZabbixRepositoryTests=true --results-directory "$results" -- --report-trx
python3 -B tests/checks/test_check_controls.py
python3 -I tests/checks/check_controls.py "$results"
dotnet pack Zabbix.slnx -c Release --no-build -warnaserror -m:1 -p:ZabbixSbom=true
```

- **The clean-tree gate.** The JSON serializer context, the module manifests' export lists, the MAML help and the
  types and format views are written under `obj/` and `bin/`; the cmdlet reference pages are written to the committed
  `docs/reference/` ([ADR 0004](adr/0004-conventions.md)). After a Debug or Release build and the format check,
  `git status` must be empty, so a help change must commit its regenerated reference pages; CI fails the build and names
  the files otherwise.
- **The public-API baseline.** Each library tracks its surface in `PublicAPI.Shipped.txt`/`PublicAPI.Unshipped.txt`
  (RS0016/RS0017 are errors). After an intentional change run `tools/refresh-public-api.sh [project ...]` and review
  the diff. Do not run `dotnet format analyzers` without `--diagnostics RS0016 RS0017`: it would also apply other
  analyzers' code fixes. `PublicAPI.Shipped.txt` stays empty until the first release; the release commit runs
  `tools/promote-public-api.sh`, which moves every library's Unshipped surface into Shipped (CONTRIBUTING.md,
  "Releasing").
- **The Native AOT composition.** The trim and AOT analyzers see each library alone. `tests/probes/Zabbix.AotSmoke`
  composes the API client, the agent with a trapper listener and the sender in one console; CI's `aot` job publishes
  it once per target with `dotnet publish tests/probes/Zabbix.AotSmoke/Zabbix.AotSmoke.csproj -c Release -f net10.0
  -warnaserror` and again with `-f net11.0` (any IL2xxx or IL3xxx warning fails), and runs each binary, which must print
  `aot smoke: ok`.
- **The package smoke.** CI and the release check the packed .nupkg files as a consumer gets them before anything is
  published. To run it locally, pack and then run the script on the folder:
  `dotnet pack Zabbix.slnx -c Release -m:1 -p:ZabbixSbom=true -o packages`, then
  `pwsh tools/Test-ZbxPackages.ps1 -Packages packages`.
- **The Gallery's checks.** `tools/Test-ZbxScriptAnalysis.ps1 -Stage <stage>` runs the checks the PowerShell Gallery
  runs on the modules `tools/Stage-ZbxModules.ps1` staged. It needs the PSScriptAnalyzer module installed.
- **The locked probes.** `tests/probes/Zabbix.AotSmoke` and `tests/probes/Zabbix.Analyzers.Probe` have lock files and
  are outside `Zabbix.slnx`. When a package or project reference changes, restore each by path with
  `dotnet restore <probe csproj> --force-evaluate` and commit its `packages.lock.json`; CI restores them in locked
  mode. The single-file samples in `samples/SingleFile` are the same: each program has its own `<Program>.lock.json`, which
  `dotnet restore samples/SingleFile/<Program>.cs --force-evaluate` rewrites, and CI's build job builds each in locked mode.
- **The documentation site.** Run `dotnet tool restore` for the pinned DocFX, then
  `dotnet tool run docfx -- docfx.json --warningsAsErrors`. This builds the API reference from the Release build of
  the libraries and the cmdlet reference from the Release build of the modules; build those first, as
  `.github/workflows/docs.yml` does. On Linux, `python3 tests/checks/check_xml.py` compiles the XML examples
  after the Release build. `bash tests/checks/run-probe.sh` exercises the embedded PowerShell engine on both runtimes.
  The live matrix also checks the README selections and runs the SDK quickstart with a successful and a canceled send.

## Security regression gate

The Linux build in `.github/workflows/ci.yml` and the release build in
`.github/workflows/release.yml` require `tests/checks/check_controls.py` to pass
before packaging. This includes documentation-only pull requests to `main`.
The Windows and macOS jobs omit repository cases. The nightly and manual live jobs
exercise Zabbix separately and do not generate the four offline reports.

The required GitHub Actions check for merges into `main` is
`Security regressions (Linux, .NET 10 and .NET 11)`. It covers the whole Linux
build, including both test suites and the checker. When reviewing a failure, open
the Linux job and find the first failing step. If you rename the job, update
the required status check in the repository ruleset at the same time.

To reproduce the gate, use Python 3.9 or newer, the [PostgreSQL fixture](#postgresql-for-the-ef-store)
and the Linux Release commands above. Use a fresh results directory for each run.
The checker needs one TRX file for each combination of `Zabbix.Tests` and
`Zabbix.PowerShell.Tests` with `net10.0` and `net11.0`. It reads the individual reports,
ignoring the merged report and the sample suite. Keep the raw reports private.

A missing, duplicate, incomplete or mismatched report fails the build. So does
a missing required method or any skipped or failed row for that method, even
if both projects meet their test floors. Inspect the named framework and method,
then rerun both suites. When a control test moves or changes name, update its entry
in `CONTROLS` in the same change. Preserve the behavior described in
`docs/design/security-controls.md`.

## The suites

| Project | What it covers | Floor (`ZabbixTestFloor` in the `.csproj`) |
| --- | --- | --- |
| `tests/Zabbix.Tests` | The SDK: the API client and model, the tree, the wire, the hosts and listeners, the stores, telemetry, and the design conformance tests (layout, public API, the dependency policy, enforcement, telemetry, source comments, licence headers); and the samples that hold more than a `Program.cs` ([below](#the-samples)) | `tests/Zabbix.Tests/Zabbix.Tests.csproj` |
| `tests/Zabbix.PowerShell.Tests` | The three modules, in-process: binding, the generated cmdlets, help, manifests, format views | `tests/Zabbix.PowerShell.Tests/Zabbix.PowerShell.Tests.csproj` |
| `tests/Zabbix.PowerShell.Pester` | `Live.Tests.ps1`: the modules against a live server; `Samples.Tests.ps1`: the PowerShell proxy sample against it (both run by `live.sh`) | — |
| `tests/probes/Zabbix.Analyzers.Probe` | Not a suite and not in `Zabbix.slnx`: a library-shaped project whose every marked line breaks a rule the build claims to enforce. `DesignConformanceTests` builds it, expects the build to fail, and holds each `// expect: ID` mark to the error reported at that line | — |

Each test project pins its floor, `ZabbixTestFloor` in its `.csproj`, to the exact number of tests it executes (skipped
tests not counted, as the platform counts them and as the TRX's "passed" does), and passes it as
`--minimum-expected-tests`; a run that executes fewer fails. Each target framework's run is held to it: the two runs
execute the same tests, a test that asserts what one target does differently included. Both projects pin one number per system: `Zabbix.Tests`
because each system skips the platform calls of the others, and `Zabbix.PowerShell.Tests` because Windows has no FIFO
for the connector stream's test to read and no SIGTERM for the session script's test to send. The numbers are what CI's runners execute; a machine that lacks something
they have, such as an older .NET runtime for the attach tests, executes fewer and fails the floor. Each project also pins the count of its `Scope=Repository` tests,
`ZabbixRepositoryTestCount`, which a run without them subtracts ([Traits](#traits)). `dotnet test` applies the floor.
When a test project is run as a DLL, pass the floor yourself, read from the same `.csproj` so the number lives in one
place:

```bash
floor=$(dotnet msbuild tests/Zabbix.Tests/Zabbix.Tests.csproj -getProperty:ZabbixTestFloor)
dotnet exec tests/Zabbix.Tests/bin/Debug/net10.0/Zabbix.Tests.dll --minimum-expected-tests "$floor"
dotnet exec tests/Zabbix.Tests/bin/Debug/net11.0/Zabbix.Tests.dll --minimum-expected-tests "$floor"
```

| Floor | Linux | Windows | macOS |
| --- | --- | --- | --- |
| `Zabbix.Tests`, whole | 5723 | 5708 | 5708 |
| `Zabbix.Tests`, without `Scope=Repository` | 4930 | 4915 | 4915 |
| `Zabbix.PowerShell.Tests`, whole | 3399 | 3397 | 3399 |
| `Zabbix.PowerShell.Tests`, without `Scope=Repository` | 3266 | 3264 | 3266 |

On Linux the `Zabbix.Tests` floor counts the EF store's PostgreSQL tests: set `ZABBIX_TEST_POSTGRES` (below) to the lab's
PostgreSQL (`tests/lab/zbxtest-postgres.yaml`, started by `tests/lab/lab.sh start pg`) before running it. Without it
those 14 tests skip and the run fails its floor; CI's `build` job starts its own PostgreSQL for them on Linux. The
Windows and macOS floors leave them out, as those legs have no PostgreSQL.

When you add tests, raise the floor in the same change, and the repository count when they read only the repository.
Both suites run under
`Microsoft.Testing.Extensions.HangDump`: a run in which no test finishes for 10 minutes writes a dump, fails and names
the tests still running.

Test code is under its own banned-symbol list, `tests/BannedSymbols.txt` (RS0030 is an error): no `Thread.Sleep`, no
`Task.Delay(int)` polling loop and no local-clock read. A test waits on a signal the code under test gives: a log
record through `FakeLogCollector.GetLogsAsync`, a `TaskCompletionSource` a fake completes, a channel. A site with no
signal to wait on carries a `#pragma warning disable RS0030` with the reason beside it. The list also bans
`MetadataReference.CreateFromFile`, which copies a whole assembly into the native heap until the collector finalizes the
reference: a test compiles against `MetadataReferences.Shared` (an installed assembly, opened once for the run) and
`MetadataReferences.Built` (an assembly the test built, held in the managed heap so it can be deleted).

CI's `build` job runs on Linux, Windows and macOS on a push to `main`, and on Linux and Windows on a pull request (Linux
alone when it changes only documents). Linux builds and tests the Release configuration with PostgreSQL;
Windows and macOS build Debug, so the Debug-only checks run too, and run both suites without PostgreSQL and without the
`Scope=Repository` tests, on the paths only they reach: the sockets, SChannel, the bundled items' platform calls and the
modules under their pwsh. The gates that read or package the tree (shellcheck, the format check, the clean-tree gate,
the pack, the versions and the module install) run on Linux.

`DotNetAttachTests` compile a small .NET application with Roslyn, start it with the runtime the tests run on, and read it
over its diagnostics port as an agent does: its meter, its runtime's measures, its exit, and a dotnet-counters-style session
beside the agent's; an ASP.NET Core one, compiled against the ASP.NET Core shared framework the tests run on, serves two routes
through Kestrel. One of them reads a .NET 8 application's event counters, which needs a .NET 8 runtime installed beside the
running one: every CI leg installs the runtime alone (`dotnet-install` with `--runtime dotnet --channel 8.0`, no SDK) into
the SDK's folder, so the test executes on all three systems and each floor counts it. It skips where no .NET 8 runtime sits
beside the running one. To run it on your machine, install a .NET 8 runtime into the folder of the SDK `global.json` pins.

Apart from that PostgreSQL, the default run touches no external system. Every live test reads its servers from the
environment below; when a variable is unset the test is skipped, with the remedy in the skip message.

### Both target frameworks

Each test project builds for `net10.0` and `net11.0`, and each build tests that target's build of every package: an
application on .NET 11 runs the `net11.0` one. `dotnet test` runs both; `--framework` picks one:

```bash
dotnet test --project tests/Zabbix.Tests --framework net11.0
dotnet run --project tests/Zabbix.PowerShell.Tests --framework net10.0 -- --filter-class "*.ProcessTests"
```

The module suite hosts, on each target, the PowerShell built on that runtime: PowerShell 7.6.8 on `net10.0` and 7.7.0 on
`net11.0` (its `Directory.Packages.props` sets them per target framework). Both load the same modules, built for `net10.0`.
Its process-hosted tests start the first `pwsh` on `PATH` from either build; CI's `powershell-7-7` job puts pwsh 7.7 first
and runs them from the `net11.0` build.

A test that asserts what the two targets do differently (`TargetFrameworkTests`, the frame tests' allocation bounds, the
process lookup) does so under `#if NET11_0_OR_GREATER`, and runs on both.

A proxy provider can upload a row by item ID before the proxy has a configuration. Tests that also write
to its store by host and key set `WaitForServerAtStart` and check the item mapping before writing. A separate
test holds back configuration and checks that the store reports the early write as dropped.

The PowerShell request probes run in the nonparallel stress collection. Each family keeps the three-minute
script deadline. If a probe times out, the failure names the family and the command, parameter or scenario
it reached. The report omits the script and its argument values.

## Traits

Both suites mark tests with xunit traits, which a run selects by with the test application's `--filter-trait` and
`--filter-not-trait` options (repeated `--filter-not-trait` options are ANDed):

| Trait | What it marks | Left out by |
| --- | --- | --- |
| `Scope=Repository` | A class that reads only the repository and so answers the same on every system: the design conformance tests, the documents' samples and links, the generator, the analyzers probe build, the modules' source and public-API rules, the help text | CI's Windows and macOS legs: `-p:ZabbixRepositoryTests=false` |
| `Category=Slow` | A test that still takes over about 2 seconds: the libraries' call graph, a real DNS or service timeout, a pipeline that sleeps by design, the first `Get-Help` of a runspace, a retry interval on the real clock | The inner loop: `-p:ZabbixInnerLoop=true` |
| `Category=Process` | A test that starts a process: pwsh (`ProcessTests`), the probe's `dotnet build`, `git ls-files`, `mkfifo`, `ln`, a .NET application an agent attaches to (`DotNetAttachTests`) | The inner loop: `-p:ZabbixInnerLoop=true` |

The two switches are MSBuild properties `tests/Directory.Build.props` reads: `dotnet test` passes `-p:` through to the
evaluation that builds each project's test arguments. Run as a DLL, a suite takes the same filters itself:

```bash
tests/Zabbix.Tests/bin/Debug/net10.0/Zabbix.Tests --filter-not-trait Category=Slow --filter-not-trait Category=Process
```

A test that waits on a production default sets a short one instead (a drain, a flush deadline, a flush interval), and a
deadline the test isn't about runs on a `FakeTimeProvider`, so neither needs a trait.

## Property tests

`tests/Zabbix.Tests/PropertyTests.cs` states the laws between the parsers and their formatters as properties over
generated inputs, with [CsCheck](https://github.com/AnthonyLloyd/CsCheck): an item key made from its parts reads back
as the same parts; a frame reads back as its payload, compressed or not, whole or split across segments, and every
proper prefix asks for more; a `ServerActive` list formats and reads back as itself; an update interval is due strictly
after now and moves by whole weeks with the clock; an exact instant keeps a date to the tick and orders as
`(seconds, nanoseconds)`; a record written with `ZabbixJson.Options` reads back equal; a PSK reads back as its bytes.
The same class fuzzes the frame reader: mutated frames and random bytes are answered with a payload, a request for
more, or an `InvalidDataException`, and nothing else. A failing property is shrunk to its smallest input and printed
with a seed; `CsCheck_Seed=<seed>` in the environment replays it.

## PostgreSQL for the EF store

`ZABBIX_TEST_POSTGRES` is a connection string to a PostgreSQL database the tests own (never a Zabbix database). When it
is unset, the `ZabbixEntityFrameworkStore<T>` tests run on SQLite only, and the PostgreSQL ones skip (so, on Linux, the
`Zabbix.Tests` floor is not met). `tests/lab/lab.sh start pg` starts one on port 55432
(`tests/lab/zbxtest-postgres.yaml`):

```bash
export ZABBIX_TEST_POSTGRES='Host=127.0.0.1;Port=55432;Database=zbxtest;Username=zbxtest;Password=zbxtest;Timeout=3'
```

## The samples

`Zabbix.Tests` references the nine C# samples that hold more than a `Program.cs`, and reaches their types, internal ones too.
Their portable parts are tested on every system, with fakes for what they call: WindowsServices' restart policy,
WindowsHostDiscovery's plan and loop, the queries, searches and inventory, CustomProxy's scheduler, DatabaseExplorer's
queries, and the settings and restarts of BlazorConsole's agents and proxies. Their Windows types run on the Windows leg only,
on Windows' own counters, services and WMI. The two proxies run against the lab: `LiveSampleProxyTests` and
`tests/Zabbix.PowerShell.Pester/Samples.Tests.ps1`, in the smoke and the nightly. `Zabbix.PowerShell.Tests` parses every
sample script.

Four tests reach a system CI doesn't have, and run only when their variable names it:

| Variable | Form | Runs |
| --- | --- | --- |
| `ZABBIX_TEST_RESTART_SERVICE` | a service's name | WindowsServices' restarter on that service, on Windows. The account must be allowed to stop and start it |
| `ZABBIX_TEST_WMI_MACHINE` | a machine's name | WmiQueries' `os` query on that machine over DCOM, as this account, or as `ZABBIX_WMI_USER` with `ZABBIX_WMI_PASSWORD` |
| `ZABBIX_TEST_AD_DOMAIN` | a domain, or one of its controllers | WindowsHostDiscovery's Active Directory reader on that domain, on Windows, as this account. It creates a computer account named `ZBXTEST-…`, disables it and deletes it, in `CN=Computers` or in the unit `ZABBIX_TEST_AD_UNIT` names (`OU=Lab`), where this account must be allowed to |
| `ZABBIX_TEST_LDAP` | a file | LdapDirectory's searches, from a file shaped as `searches.json`, against its directory, with `ZABBIX_LDAP_PASSWORD` for a simple bind |

## The lab

The active agent tests check item history and heartbeat availability separately. One test interrupts only heartbeats,
checks that new values still arrive while the host is unavailable, then requires the same agent to restore availability.
A failed wait reports the observed states and poll count. Set `ZABBIX_TEST_LOG_LEVEL=Debug` to see outgoing
notifications (event 1107). A write to the socket alone cannot tell you whether the server accepted a heartbeat.

The agent and remote command tests that wait for `active_available` share the nonparallel `LiveAvailability`
collection. On the three pinned releases, a proxy upload carrying `host data` can clear a direct agent's pending
availability update before the server writes it to the database. Repeated heartbeats refresh the timestamp in memory.
The server queues another write when the state changes. See `src/libs/zbxavailability/avail_manager.c` in Zabbix,
particularly `flush_proxy_hostdata` and `process_new_active_check_heartbeat`. Run only one live suite per lab.

`tests/lab/lab.sh` creates throwaway Zabbix servers with `podman kube play`: 7.0.33 (API port 18070, trapper 18051),
7.4.17 (18074, 18053) and 8.0.1 (18080, 18052), plus the PostgreSQL above, and makes an Admin API token for each. Each
server is the release `tools/zabbix-sources.lock` names, its images pinned by their index digests, and its pod's
`zabbix-release` label names that release. The token is the built-in Admin's, a Super admin: on 8.0 the other built-in
roles have no API access until a role grants it, so a live test that calls the API as another user gives that user a
role with `api.access` on.

```bash
tests/lab/lab.sh start [7.0|7.4|8.0|pg|all ...]   # create what is missing and wait until it answers
eval "$(tests/lab/lab.sh env)"                    # export the environment contract for what answers
tests/lab/lab.sh status                           # what answers, and what the script created
tests/lab/lab.sh stop                             # remove only the pods the script created
tests/lab/live.sh                                 # every live suite against every server, then the leak sweep
tests/lab/linux.sh                                # CI's Linux leg in the .NET SDK's container
```

`tests/lab/Lab.psm1` is the lab from PowerShell, for the Pester live suite and `live.sh`: `Get-LabServer` reads the
environment contract below, `Get-LabServerToken` a server's token, and `Invoke-LabLeakSweep -ServerId 7.0 -Prefix
zbx-it-` finds (and, without `-ReportOnly`, deletes) every object whose name starts with the prefix, over
raw JSON-RPC, so it works however broken the module under test is.

A server whose port already answers is reused and never removed, and the live suites create and delete objects on it. You
must check that nothing else on your machine answers on the lab's ports. If something does, such as another project's Zabbix, set
`ZBX_LAB_TARGETS` to free ports:

```bash
export ZBX_LAB_TARGETS='7.0|zabbix-7.0.yaml|zbxlab-70|28070|28051;7.4|zabbix-7.4.yaml|zbxlab-74|28074|28053;8.0|zabbix-8.0.yaml|zbxlab-80|28080|28052'
```

On macOS, install Podman and start its VM (`podman machine init --memory 6144`, then `podman machine start`), and set
`ZBX_LAB_STATE` to a folder under `/private` or your home folder, which the VM can read: its `/tmp` isn't the Mac's. Run one
version at a time with `--versions`, as CI does.

A server the script creates gets every table's row in
the `ids` table at its start (the frontend creates one on the first insert into a table, and the live suites' parallel
first inserts would collide on it, answering "Database error occurred."). The state (tokens, the lab's PKI, the list of pods
the script created) lives in `$ZBX_LAB_STATE`, `/tmp/zbxlab` by default.

`live.sh [--no-build] [--versions 7.0,7.4,8.0] [csharp|pester|examples|learn|sweep ...]` builds what the suites run
(`Zabbix.Tests` and the modules) unless `--no-build`, then runs the C# live classes (the live streams' tests read the lab's
PostgreSQL), the Pester live suite, every Get-Help example (below), the PowerShell learning path's solutions (below) and a
sweep for objects a live test, an example or the path left behind; results (CTRF JSON, NUnit XML, examples, learn and sweep
JSON) land in `$LIVE_RESULTS`. It exits 0 only when nothing
failed and the sweep found nothing. CI's `smoke` job runs `live.sh --versions 8.0 csharp pester sweep` on every push and
pull request that changes more than documents, and its `live` job runs every suite against each version nightly and on demand. The EF store's PostgreSQL
tests are the `build` job's, on Linux.

`linux.sh [-- <test arguments>]` runs CI's Linux leg on a machine that isn't Linux. It copies the working tree, without
its `bin` and `obj` folders, into the container image `mcr.microsoft.com/dotnet/sdk` of the version `global.json` pins,
and runs the `build` job's Linux steps in their order: the .NET 8 runtime for the attach test, restore, the Release build
under `-warnaserror`, the whitespace check, the clean-tree gate, every test project on both target frameworks with the
repository's tests, the pack
with SBOMs, the versions, the modules' install and Gallery checks, and the package smoke. shellcheck runs first, on your
machine, since the image has none. It is how the paths only Linux reaches run before a push: the bundled items' Linux
files and calls, a socket peer's credentials, PID namespaces, a case-sensitive file system. With the lab's PostgreSQL up,
the EF store's tests run against it. Nothing is written back to the tree; NuGet's packages stay in the volume
`zbx-linux-nuget-docs`, with the XML documentation the image would skip and the configuration schema reads. The .NET 10
runtimes the `net10.0` builds run on, the .NET 8 runtime, PSScriptAnalyzer and the package smoke's restore come from the
network, as on CI.
Test arguments after `--` run only restore, the build and the test projects, the arguments going to each, without the
floors, and a project the filter leaves empty doesn't fail: `tests/lab/linux.sh -- --filter-class '*.PlatformItemsTests'`.

The container is named `zbx-linux-leg` and its memory is capped, swap included, at `LINUX_MEMORY` (`3g`), so a test
process that runs away is killed inside it and never beside the lab's pods or anything else the engine's VM runs. The test
projects run one at a time. No collector setting is passed: a process in the container takes the cap as its machine's
memory, and the collector's heap limit is 75% of it ([Learn, garbage collector
settings](https://learn.microsoft.com/dotnet/core/runtime-config/garbage-collector#heap-hard-limit-percent)). The leg uses
podman, else docker (`CONTAINER_ENGINE`), and `LINUX_BUILD_NODES` MSBuild nodes (3).

## The environment contract

`lab.sh env` prints these variables; `tests/Zabbix.Tests/LiveMatrix.cs` reads them.

| Variable | Form | Meaning |
| --- | --- | --- |
| `ZABBIX_TEST_APIS` | `label=url\|token;…` | The servers, labelled `7.0`, `7.4`, `8.0`. A token starting with `@` is read from that file, so the secret is never in the environment |
| `ZABBIX_TEST_TRAPPERS` | `label=host:port;…` | Each server's trapper |
| `ZABBIX_TEST_FEATURES` | `label=cert,connector;…` | What a server was started with beyond the image defaults |
| `ZABBIX_TEST_PKI` | folder | The lab CA (`ca.crt`, `client.crt`, `client.key`) |
| `ZABBIX_TEST_HOST_FROM_SERVER` | host name | How a server inside its pod reaches a listener on this machine (`host.containers.internal` under rootless podman; the listener must bind `0.0.0.0`) |
| `ZABBIX_TEST_POSTGRES` | connection string | The EF store's database |

Set `LIVE_CONFIGURATION=Release` to use the Release build throughout, including Pester. Explicit paths in
`ZBX_MODULE`, `ZBX_AGENT_MODULE` and `ZBX_PROXY_MODULE` take precedence for Pester when testing staged modules.

For an 8.0 lab with a configured ClickHouse APM database, set `ZABBIX_TEST_APM=1` before running `live.sh`.
This is an opt-in test setting. The default lab checks the missing-database refusal. With the flag, all four
typed APM reads must succeed and the PowerShell examples and paging checks run on 8.0. A successful empty
read checks the request only. Seed recent logs, gauge metrics and traces to exercise result conversion.
To set one up, run ClickHouse inside the 8.0 pod, without a published port. Create a `zabbix` database, and initialize it
with the OpenTelemetry schema in `database/clickhouse` of the Zabbix source (`bash otel_all.sh -d zabbix`). Point the
frontend's `apm_global_db` at `http://127.0.0.1:8123` and that database.

### Independent agent and proxy peers

On the Linux machine running the disposable lab, set `ZABBIX_TEST_UPSTREAM_PEERS=1`
before running `tests/lab/live.sh --versions 7.0,7.4,8.0 csharp sweep`. The peer
tests in `tests/Zabbix.Tests/LiveUpstreamPeerTests.cs` use local Podman and
digest-pinned server, agent, Agent 2 and SQLite proxy images. They use the host network
to reach loopback listeners. No host directories are mounted. Allow a free loopback
port between 20000 and 32767 for the official proxy. Use an isolated test workstation.

- Official `zabbix_get` reads a Unicode value from the SDK passive agent over JSON and
  framed plaintext.
- The classic agent, Agent 2 and `zabbix_sender` deliver through an SDK active proxy.
  Each agent reports its release on its own host.
- The SDK sender and active agent deliver through the official SQLite proxy.

The tests verify stored values on the corresponding Zabbix server for both proxy
directions.

### Elasticsearch history and mobile enrollment

For a fresh disposable lab, install Python 3 with PyYAML alongside the usual lab tools. Allow an
additional Elasticsearch process per pod. The following flags also enable the C# and Pester checks.
Use free lab ports and a new state directory. The fixture only changes pods created by this start.

```bash
export ZBX_LAB_STATE="$(mktemp -d)"
export ZBX_LAB_PROVIDERS=1 ZABBIX_TEST_ELASTICSEARCH=1 ZABBIX_TEST_MOBILE=1
tests/lab/lab.sh start 7.0 7.4 8.0
tests/lab/live.sh --versions 7.0,7.4,8.0 csharp pester sweep
tests/lab/lab.sh stop
```

The optional fixture in `tests/lab/providers.py` puts character history (`str`) in Elasticsearch
7.17.29 for Zabbix 7.x or 8.19.8 for Zabbix 8.0. Other history stays in PostgreSQL. For an existing
lab, set `ZABBIX_TEST_ELASTICSEARCH=1` only if both the server and frontend route character history
to Elasticsearch. The test sends twelve Unicode values and reads them with an explicit limit. On
7.0.33 and 7.4.17, `history.get` with `countOutput` can return one page of rows. The SDK rejects
this reply with `InvalidDataException` and `Get-ZbxHistory -IncludeTotalCount` reports the error.
On 8.0.1 both interfaces check the server's total.

`ZABBIX_TEST_MOBILE=1` exercises device initialization, onboarding, lookup and offboarding on
8.0. The local bridge in `tests/lab/mobile-bridge.py` answers only `device.init` and
`device.deactivate` on pod loopback. The SDK reads the bridge key object as JSON text in
`BridgeAdapterEncryptionKey`. The tests create fresh P-256 keys, send only public components,
use synthetic push identifiers and remove the device by UUID in a `finally` block. Use a
disposable account and bridge. These tests leave hosted bridge registration, phone pairing and
push delivery outside their scope.

The standard sweep removes named `zbx-it-` fixtures. Check `device.get` separately if a run was
interrupted during enrollment, since a device initially has no name.

## The API model and its pinned sources

`schema/zabbix-api.json`, the description the generator builds the API model from, is extracted from the Zabbix sources
`tools/zabbix-sources.lock` pins (a tag and its commit per version, from `https://github.com/zabbix/zabbix`, the
official mirror of git.zabbix.com):

```bash
tools/regenerate-schema.sh            # fetch the pinned sources, extract, merge, verify; review git diff schema/
tools/regenerate-schema.sh --check    # the same, failing when the model is not what the pinned sources give
```

`tools/fetch-zabbix-sources.sh` makes a shallow, sparse clone of each pinned commit into `.zabbix-sources/<version>`
(ignored by git; about 15 MB a version: `ui/include/*.php`, `ui/include/classes/` and `create/src/schema.tmpl`) and
refuses a commit or a tag that does not match the lock. The per-version facts the extractor writes
(`zabbix-api-<version>.json`) land there too; they are intermediates. CI's `schema-drift` workflow
(`.github/workflows/schema-drift.yml`, weekly, on demand, and on every pull request that changes `schema/`, the
extractor or the lock) runs the check, so a pin that no longer gives the
committed model shows up as a failed run with the diff. It needs only `git` and `python3`.

## The Zabbix templates

`templates/dotnet-applications/` holds the ".NET applications by SDK agent" templates and `templates/aspnetcore/` the "ASP.NET
Core by SDK agent" ones, each passive and active, in Zabbix's 7.0 export format
([ADR 0016](adr/0016-dotnet-application-monitoring.md), §4). `tests/Zabbix.Tests/DotNetTemplate.cs` and `AspNetCoreTemplate.cs`
write them from the package's own keys, meters and counter map over one model, `ZabbixTemplateModel.cs`, and
`ZabbixTemplateYaml.cs` writes YAML as Zabbix's export does:

```bash
tools/regenerate-templates.sh            # build the tests and write the templates; review git diff templates/
tools/regenerate-templates.sh --check    # fail when a committed template is not what its generator writes
```

`DotNetTemplateTests` and `AspNetCoreTemplateTests` (`Scope=Repository`) hold the files to their generators, check every uuid
the way Zabbix's API does, across all four files, and check that every macro, key, graph and widget a template names is one it
holds. `DotNetTemplateTests` walk every JSONPath through the JSON the package writes for .NET 10, 8, 7 and 6 as the overrides
give each its items, and ask the `dotnet.app.running` key the State item reads. `AspNetCoreTemplateTests` walk every path
through what `dotnet.app.get` answers for the test process while it serves HTTP through Kestrel and for an attached runtime's
events, mirror the discovery scripts' rows, and hold the shared `{$DOTNET.*}` macros to the .NET template's defaults.
`DotNetAttachTests` read an ASP.NET Core child the same way, its routes' counts, sums and percentiles through `dotnet.app.get`.
Only a server proves an import: `LiveDotNetTests`' one theory imports all four files on each lab version, compares them back
with `configuration.importcompare`, links both active templates to one host whose agent is the test process itself while the
process serves two routes, one with braces and one that fails, and waits for the discovered items, their values, and the
triggers' problems: thread-pool starvation, the failing route's 5xx share, and slow responses, the route with braces keeping its
own threshold by its macro's context. The theory runs in the live smoke and the nightly matrix.

## Help examples

The module examples register a temporary frontend module, change it and remove it. They exercise the API only.
The sweep checks both the generated identifier and its matching path before deleting a registration. The mobile
provider's Pester test covers the device lookup by name with an enrolled phone on 8.0.

The help scripts in `src/Zabbix.PowerShell*/Examples/*.ps1` (one per hand-written command, and one for each major
generated command) reach `Get-Help`; the generator writes every other generated command's examples. `HelpTests` check
that every example binds and leaves no mandatory parameter unbound, and `HelpQualityTests` that the text keeps the
cmdlet-help voice and no example carries a placeholder. `tools/Test-ZbxHelpExamples.ps1` runs every example against a
live server and deletes what each created: each help script whole, from the fixtures, and each generated example on
its own, from the fixtures and with the example that creates the object it works on as its setup (the module build
writes the generated examples to `src/Zabbix.PowerShell/obj/<configuration>/net10.0/examples/generated-examples.json`).
A generated example the server cannot run is marked in `schema/overlay.json` (`objects.<object>.help.notRun`, by the
example's title or its command's verb) with the reason, and reported as excluded, and what an object's examples need
of the lab beyond the objects they name is its `liveSetup` (a host dashboard needs its template linked to the host); a
command the server's version does not have is reported as such. `live.sh examples` runs it against every lab server, so CI's nightly and
on-demand `live` job runs it too; the push's live smoke doesn't.

The harness runs four examples at a time (`-ThrottleLimit`), each worker with fixtures of its own under a name prefix of
its own, and each example under a prefix of its own inside its worker's, so no example meets a name an earlier one used:
7.x keeps a deleted trigger's problems, under the trigger's name, until its housekeeper runs. An example whose effect
reaches past the objects it names runs alone, before the others: one that changes a
server-wide setting, creates a user directory or an MFA method (the first of each becomes the server's default), creates
a rule over every host's events, or calls `Invoke-ZbxApi` or `Import-ZbxConfiguration`. The examples that start a passive
agent or proxy listen on fixed ports, so they run one at a time. `-ThrottleLimit 1` runs every example one at a time.

## The documents' C# samples

`DocumentationTests` (`tests/Zabbix.Tests`) compiles every `csharp` block of the README, the guides, the reference, the wiki and
the packages' and samples' READMEs, by the convention [the .NET path](sdk/README.md#how-each-chapter-works) states to its reader
(`DocumentSamples.cs` holds the rules):

- A block that creates its own client, agent, proxy or host is a whole `Program.cs`. It compiles with the implicit usings of
  `dotnet new console` (`dotnet new web` when it builds a `WebApplication`) and no others, so a `using` line it leaves out fails.
- Every other block is a fragment that continues the page's first program: it compiles with `using Community.Zabbix;`, the
  `zabbix` client, and that program's `using` lines and top-level variables.
- Both may use a type that an earlier block of the page declares, and a camel-case name they don't declare, which stands for a
  value of the reader's own. Every other error fails the test, whatever it names: a type from a namespace with no `using` line, a
  member that isn't there, a wrong argument.
- An exercise's solution assumes nothing: its blocks compile by the same two rules, a fragment continues only the solution's own
  earlier blocks, and an undeclared name fails.

The test class also resolves every link and heading, and looks up each member a guide names with its type (`ZabbixValue.Clock`,
or the first cell of a row in a table headed Member or Option whose introduction names the type) on that type in the built
libraries (`DocumentMembers.cs`). A member a sentence names on its own, with no type beside it, can't be looked up and isn't.
The samples compile against what the test project references, and against the OpenTelemetry packages, which the project file
downloads for this alone (`DocumentSamplePackages`): a sample that names another package needs it added there. Run the class
alone with `dotnet test --project tests/Zabbix.Tests -p:ZabbixInnerLoop=true --filter-class '*DocumentationTests'`.

Nothing runs the .NET path's samples or solutions against a server: they compile, and the programs under
[samples/](../samples/README.md) are what the live suites run.

## The learning path

`tools/Test-ZbxLearningPath.ps1` runs [the PowerShell learning path](powershell/README.md) against a live server, in the path's
order and in one runspace, as a reader runs it in one shell: every solution of every exercise, and every sample of chapters 1 to
5, from each chapter's Start here to its Clean up. It connects as [Run a lab server](start/lab.md) says, with the server's token
as `$token`, and rewrites each step first: the pages' addresses become the server's, every name the path creates (`web-…`,
`lab-…`, their groups, the user, the maintenance, the template, and the proxy, host and group of exercise 7.1's sample) gets a
`zbx-it-learn-` prefix of the run's own, a prompt is answered (the token, or a password of the run's own), and `Show-ZbxPage`
gets `-PassThru`, so no browser opens. A step that can't run unattended is a Skipped row that says why: one that installs the
modules, asks for a credential or needs TLS set up on the server. The chapter 3 batch example reads two CSV files
from the run's temporary folder. The runner checks the exported change and deletes the extra host. A step passes when it
writes no error and, for an exercise, its check holds. The prefix would hide a page that creates, renames or removes a host
group every Zabbix server comes with, such as `Databases`, so the runner reads the chapters for one before anything runs and
fails on the line. Exercise 8.2's script runs in a `pwsh` of its own, where `Get-Secret` is a stand-in that returns the token,
and must exit 0, and 1 for a host group that doesn't exist. Exercise 7.1 runs the PowerShellProxy sample from the repository,
with an inventory of the run's own that names one site, the frontend of the server under test. The samples of chapters 6 to 8
don't run: they name a second server, a container network and files that only a reader's machine has. The run deletes what the
path created when it ends, and `live.sh`'s sweep fails on anything left under `zbx-it-`. If the run fails outside a step, a row
named `the run` says so, so the suite's summary shows it. `live.sh learn` runs it against every lab server, so CI's nightly and
on-demand `live` job runs it too; the push's live smoke doesn't. A run takes about six minutes, most of it the path's own waits
for a watch, an agent and a proxy.

```bash
pwsh -File tools/Test-ZbxLearningPath.ps1 -Uri http://localhost:18070/api_jsonrpc.php -TokenFile /tmp/zbxlab/token-18070 -Trapper 127.0.0.1:18051
```
