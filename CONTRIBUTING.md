<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Contributing to Community Zabbix

Community Zabbix is maintained by one person in their spare time. Bug reports, questions and small fixes are welcome.
For anything bigger than a small fix, open an issue first, so the approach is agreed before you spend time on it.
Issues and pull requests are answered on a best-effort basis; there is no response-time commitment.

## Reporting bugs, requesting features, asking questions

Use the issue forms on GitHub. A useful bug report gives the Zabbix server version, the .NET (`dotnet --version`) or
PowerShell (`$PSVersionTable.PSVersion`) version, a minimal reproduction and the relevant log output, with tokens,
passwords and pre-shared keys redacted. A question is a blank issue. A security problem goes through
[SECURITY.md](SECURITY.md), never a public issue.

## License of contributions

This project is licensed under the [Mozilla Public License Version 2.0 (MPL-2.0)](LICENSE). By submitting a
contribution (code, documentation, tests, examples) you agree that it is licensed under MPL-2.0. You keep the copyright
on it. No sign-off line is required on commits.

## Build, test and the gates

The .NET 11 SDK is pinned by `global.json`. The packages and both test suites build for `net10.0` and `net11.0`
([ADR 0029](docs/adr/0029-target-frameworks.md)), and `dotnet test` runs each suite on both, so the tests also need the
.NET 10 runtime and the ASP.NET Core 10 runtime in the SDK's folder (the .NET 10 SDK installed beside it brings both).
Before you open a pull request, run what CI runs:

```bash
dotnet build Zabbix.slnx -warnaserror                  # 0 warnings: every analyzer rule is an error
dotnet format whitespace Zabbix.slnx --verify-no-changes  # formatting; the build enforces style and analyzers
dotnet test --solution Zabbix.slnx                     # the test suites
dotnet pack Zabbix.slnx -c Release -warnaserror        # package validation
python3 -I tools/update-notices.py --check             # the notices match what the module folders carry
pipx run --spec reuse==6.3.0 reuse lint                # every file states its licence and copyright (REUSE 3.3)
```

The [security regression gate](docs/TESTING.md#security-regression-gate) runs before packaging in Linux CI
and release builds. Run the documented Release commands to check both frameworks. If you rename a required
test, update its identifier in `tests/checks/check_controls.py` in the same change.

While you work, `dotnet test --solution Zabbix.slnx -p:ZabbixInnerLoop=true` runs both suites without the slow tests and
those that start a process ([docs/TESTING.md](docs/TESTING.md#traits)).

- **A behaviour change comes with a test.** Each test project pins the exact number of tests it executes
  (`ZabbixTestFloor` in its `.csproj`, passed as `--minimum-expected-tests`); raise it when you add tests, and its
  `ZabbixRepositoryTestCount` when they read only the repository (`Scope=Repository`).
- **On Linux, the `Zabbix.Tests` count includes 14 PostgreSQL tests.** Set `ZABBIX_TEST_POSTGRES` to the lab's PostgreSQL
  (`tests/lab/lab.sh start pg`), or the run skips them and fails its count. Tests against real Zabbix servers are
  opt-in; [docs/TESTING.md](docs/TESTING.md) explains the lab.
- **The public API is tracked.** A public member added or changed fails the build until `tools/refresh-public-api.sh`
  records it in the library's `PublicAPI.Unshipped.txt`; review that diff.
- **Dependencies are locked.** A package added, removed or bumped regenerates the lock files in the same commit:
  `dotnet restore Zabbix.slnx --force-evaluate`, each locked probe by path (`tests/probes/Zabbix.AotSmoke`,
  `tests/probes/Zabbix.Analyzers.Probe`), and each single-file sample by path (`dotnet restore samples/SingleFile/ListHosts.cs
  --force-evaluate`, which rewrites `ListHosts.lock.json`).
- **Two version files.** The root `Directory.Packages.props` holds the libraries' floors, the lowest release that works,
  which move only for an advisory or an API the code starts to use; `src/Zabbix.PowerShell/Directory.Packages.props`
  holds the current release of what the modules carry, and the sibling modules and the module suite import it
  ([decisions](docs/design/decisions.md#dependency-floors-move-for-a-reason)). Dependabot's NuGet updater changes a
  version where a project's imports declare it, so its weekly pull requests propose the newest release for both files:
  take a proposal for the modules' file through the gates; leave a floor unless the proposal fixes an advisory, and move
  the modules' version with a floor that passes it (the restore fails, NU1109, while a module's version is below a
  floor). The PowerShell references, `System.Management.Automation`, `Microsoft.PowerShell.Commands.Utility` and the
  SDK the module suite hosts, are the oldest PowerShell the modules compile against and move together.
- **The API model is extracted, not written.** `schema/zabbix-api.json` comes from the Zabbix sources that
  `tools/zabbix-sources.lock` pins; regenerate it with `tools/regenerate-schema.sh` and never edit it by hand
  ([tools/ZabbixApiExtract/README.md](tools/ZabbixApiExtract/README.md)).

## Design standard

The build enforces most conventions: analyzers and `.editorconfig` style as errors, namespaces that follow folders, one
public type per file, central package versions and the banned-API list (inject `TimeProvider`; tests use
`FakeTimeProvider`). Nothing a build writes is committed except the cmdlet reference in `docs/reference/`. [ADR 0004](docs/adr/0004-conventions.md) lists the
conventions, and [docs/design/decisions.md](docs/design/decisions.md) and
[docs/design/architecture.md](docs/design/architecture.md) explain the design; a change that departs from them says
which section it changes and why.

Comments explain why the code is as it is, and a public `<summary>` is written in Microsoft's reference voice
("Gets …", "Represents …"). `DesignConformanceTests.Comments` fails a comment that cites an issue tracker id, a branch
or a date instead of the reason.

The Zabbix sources are AGPL-3.0 and Zabbix's documentation is proprietary. Cite a Zabbix file and line and say what the
code does in your own words; never paste Zabbix's code, comments, messages or documentation text. Names, numbers and
wire formats are facts and are quoted as they are. The `summary` sentences in `schema/overlay.json` are the project's
own words, and `tools/check-doc-wording.py` checks them against the API reference.

PowerShell help is generated: the build writes the MAML help and the reference pages from each cmdlet's doc comments
and its example script in `src/Zabbix.PowerShell*/Examples/`. Edit those, never the generated files, and commit the
reference pages the build rewrites under `docs/reference/`. The `about_`
topics in each module's `en-US/` folder are hand-written.

## Writing the documentation

The documentation is one site with two learning paths, [.NET](docs/sdk/README.md) and [PowerShell](docs/powershell/README.md),
of numbered chapters ([ADR 0035](docs/adr/0035-documentation-structure.md)). The chapters and the README follow the [Microsoft Writing Style Guide](https://learn.microsoft.com/style-guide/top-10-tips-style-voice)
and the [Azure SDK README template](https://github.com/Azure/azure-sdk/blob/main/docs/policies/README-TEMPLATE.md):
[ADR 0011](docs/adr/0011-documentation-structure.md) has the reasons.

- **Keep the chapter shape.** A chapter opens with its path header, then *Why it's included* and *What it can do*, then
  *Start here*, the content, *Try it*, *Check yourself* and *Next*. Copy the shape from a chapter beside it. Add a new
  chapter to the `toc.yml` beside it and to its path's `README.md`.
- **Put each page where its reader looks** ([ADR 0036](docs/adr/0036-readme-wiki-site.md)). The README says what the project
  is and how to start. A short answer, a recipe, or a comparison is a wiki page in `docs/wiki/`, which a push to main
  publishes. Teaching and reference belong to the site.
- **Put each topic in one place.** Teach it in the chapter for the part it belongs to, in that path's language only. Put
  lookup material (errors, limits, terms) under `docs/reference/` and link to it.
- **Lead with what the reader can do.** A section opens with what the piece is for, in a sentence or two, and the smallest
  sample that works.
- **Compare side by side.** Where a reader knows another way to do the task, such as a Python script or a raw request, put both in a
  `<div class="czb-compare">`: what they know first, each part under a bold name on a line of its own. The site shows them in
  columns, and GitHub shows them in order. `tests/checks/check_docs.py` checks the shape, and `DocumentedRequestsTests` checks
  the requests in the LINQ chapter.
- **Name each section for a task.** Write "Send a value", not "Sending" or "The sender". Use sentence case and no end punctuation.
- **Show, then explain.** Put the sample first, then only what the reader needs to use it. Prefer short sentences, lists, and tables.
- **Talk to the reader.** Write "you", start instructions with a verb, and use contractions. Write "you must" when the reader must
  do something. Cut "you can" and "there is" when the sentence works without them.
- **Keep the design out.** Zabbix's source files, how a class works inside, and why it was built that way belong in
  [docs/design/](docs/design/decisions.md). A chapter says what happens, what to do, and what can go wrong.
- **Describe the product as it is.** No "now", "new", "previously", or process ids.
- **One task per sample, compiled as a reader compiles it.** `DocumentationTests` builds every C# sample by the rules
  [How each chapter works](docs/sdk/README.md#how-each-chapter-works) gives the reader, and checks every link and heading. A
  sample that creates its own client, agent, proxy or host is a whole `Program.cs` with every `using` line it needs. Any other
  sample is a fragment that continues the chapter's first program and shows only the `using` lines it adds. A solution assumes
  nothing of the reader's own. A name in camel case that a sample doesn't declare stands for a value of the reader's.
- **Lay a C# sample out as C# is written.** Samples follow
  [Microsoft's C# conventions](https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions#layout-conventions):
  one statement to a line, each brace on its own line, and at most 100 characters to a line. A chain of calls, a list of
  arguments or an initializer that doesn't fit has one item to a line. In a comparison, a pane is half a page: about 68 characters. A comment goes above the code it's about when it doesn't
  fit beside it. `DocumentationTests` checks the pages, the examples in the API's documentation comments and the programs in
  `samples/`.
- **Use real parameters.** `DocumentedParametersTests` reads every PowerShell block in the documentation and fails when a
  command has no such parameter or an enum argument is not a member.
- **Run what the PowerShell path teaches.** Every solution in [the PowerShell path](docs/powershell/README.md), and every sample
  of its chapters 1 to 5, runs against the lab, in the path's order: `tools/Test-ZbxLearningPath.ps1`, `live.sh`'s `learn`
  suite. Name what a chapter creates `lab-…`, `Lab…` or `web-…`, which the runner prefixes, and give the runner a check for an
  exercise that adds one.
- **Give a new command a group and examples that run.** A command's noun goes into its module's `CommandGroups.json`, so the
  reference index lists it under a task, and its help script, `Examples/<Verb-Noun>.ps1`, holds its examples as `#region`
  blocks. Write what an example needs as statements ahead of its region and what it leaves behind after the last one: the help
  prints them as "Before you run the examples" and "Clean up", and `tools/Test-ZbxHelpExamples.ps1` runs the file whole. The
  build fails on a command with no group or no example
  ([the module's design](docs/design/powershell-module.md) has the details).
- **A whole program goes in [samples/](samples/README.md)**, which the solution builds. A sample never changes an object the
  server comes with, and says what it did. One that reports to a host or a proxy uses the objects the
  [LabSetup](https://github.com/schroeder247/community-zabbix/tree/main/samples/LabSetup) sample creates, all named
  `sample-…`, and one that creates objects of its own deletes
  them when it ends or has a `--cleanup` argument. Its README has the sections every sample's has: prerequisites, run it,
  expected output, on the server, clean up, read next.

## Source file headers

Every source file (`.cs`, `.ps1`, `.psm1`, `.psd1`, `.sh`, `.py`, `.yml`, the MSBuild files and every hand-written
`.md`) starts with the MPL-2.0 header in the file's own comment syntax: the license's Exhibit A notice word for word,
then the [REUSE](https://reuse.software/spec-3.3/) tags that `reuse lint` reads. `DesignConformanceTests.Headers` fails a
file without it. A package's `README.md` (its nuget.org page) and the code of conduct carry none, and generated files
carry a "do not edit" line instead; those, and every file that takes no comment (JSON, lock files, the API lists), are
covered by [REUSE.toml](REUSE.toml), with the Zabbix logo and the code of conduct under their own terms. A package
the module folders carry, added or bumped, needs its notices rendered: build, then `python3 -I tools/update-notices.py`.

<!-- REUSE-IgnoreStart -->
```csharp
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
```
<!-- REUSE-IgnoreEnd -->

Code copied from a third-party MPL-2.0-compatible source keeps its original notice, with your attribution beside it.

## The Zabbix name

Provided "as is", without warranty of any kind: use at your own risk.

This project is not affiliated with, endorsed by or sponsored by Zabbix LLC. Zabbix is a registered trademark of Zabbix LLC.

Every artefact that ships or is shown to users carries those two sentences word for word, and
`DesignConformanceTrademarkTests` fails one that lacks them or words them differently. A contribution never adds the
Zabbix logo, or wording that suggests an official link ("official", "certified", "approved",
"endorsed").

## Pull requests

- An AI agent follows [AGENTS.md](https://github.com/schroeder247/community-zabbix/blob/main/AGENTS.md), and you answer for what yours sends.
- Keep a pull request to one change, and don't reformat code it doesn't touch.
- Add a line under `## [Unreleased]` in [CHANGELOG.md](CHANGELOG.md) for a user-visible change, and mark a breaking
  change as one.
- A Zabbix API quirk you find goes in a comment with the Zabbix source line that shows it.

## Releasing

Maintainer notes. A release is a `v<version>` tag of a commit on `main`; `.github/workflows/release.yml` builds, tests,
packs and publishes it, and refuses a tag whose commit `main` does not hold. The version is set in one place,
`VersionPrefix` and `VersionSuffix` in `Directory.Build.props`. `tools/Test-ZbxReleaseVersion.ps1`, run by CI and by
the release, checks that everything written by hand agrees with it:

- The packages' version is `VersionPrefix`, plus `-VersionSuffix` for a prerelease (`1.1.0-beta.1`). The build writes
  it into each module's manifest: `ModuleVersion` is `VersionPrefix`, and a prerelease's manifest adds
  `PSData.Prerelease`, the suffix without its dots (`beta1`). The manifest templates under `src/` carry the placeholder
  `ModuleVersion = '0.0.0'` and no `Prerelease`; a version written there is refused.
- The tag is `v` and that version. A release tag is refused while a `VersionSuffix` is set.
- `CHANGELOG.md` has the version's heading dated (`## [1.1.0] - YYYY-MM-DD`); a tag without one is refused. A dated
  heading says the version is released, so `[Unreleased]` is empty while the version's heading is dated: an entry there
  is refused until the version is raised.
- A `VersionSuffix` is `alpha.N`, `beta.N` or `rc.N`, N from 0 to 9, and `FileVersion`'s fourth part follows it: N,
  1000+N, 2000+N, and 9999 for a release. N is one digit because the PowerShell Gallery orders prerelease labels as
  strings: `rc10` would sort below `rc2` there, while nuget.org puts `rc.10` above `rc.2`.
- The Zabbix templates in `templates/` name the version as their vendor's; `tools/regenerate-templates.sh` writes it.
- `PublicAPI.Shipped.txt` is empty only in a prerelease before the first stable release (while
  `ZabbixPackageValidationBaseline` is empty). The release commit, and every version after a release, a `1.1.0-beta.1`
  included, keep what shipped there.
- The packages build for every .NET release in support on the release's day, and the modules for the runtime of the
  oldest PowerShell in support ([ADR 0029](docs/adr/0029-target-frameworks.md)). The script's support table holds each
  target's end of support and the PowerShell built on it; when a .NET release ships, add its row and its target
  (`ZabbixTargetFrameworks` in `Directory.Build.props`) in one change. A tag is refused for a release that misses a target
  in support, keeps one past its end of support, or builds the modules for another runtime.

Before anything is published, `tools/Test-ZbxPackages.ps1` restores and builds `tests/probes/Zabbix.PackageSmoke`
against the packed `.nupkg` files from a local feed, and checks each holds its readme, icon, notices and SBOM, has its
`.snupkg` beside it, states its licence, repository, commit and release notes, and asks for every other package of the
family at exactly its own version. The probe's `Analyzer` project references `Community.Zabbix.Sdk` alone and must be
warned by the version analyzer `Community.Zabbix.Api` carries (ZBX2001). The probe's
console application (the API client and its fake) and worker service (a push agent in the generic host) then run on each
target framework as a consumer's would: on .NET's shared framework alone, with every package another package asks for at
the version it asks for, the floor. CI and the release run it after the pack. To run it locally:

```bash
dotnet pack Zabbix.slnx --configuration Release -m:1 -p:ZabbixSbom=true --output packages
pwsh -NoProfile -File tools/Test-ZbxPackages.ps1 -Packages packages
```

CI and the release also publish the staged modules to a local repository and install them from it
(`tools/Test-ZbxModuleInstall.ps1`), and run the PowerShell Gallery's checks on them, the help scripts, the sample and
the tools (`tools/Test-ZbxScriptAnalysis.ps1`, which needs PSScriptAnalyzer and lists its suppressions with their
reasons). A release's manifests pin a sibling module to `Community.Zabbix` by GUID and exact version, which a
prerelease's can't; CI builds that form in a copy of the tree and installs it too (`tools/Test-ZbxReleaseModules.ps1`).

The release commit moves the entries of `[Unreleased]` under the version's heading, dates it, and runs
`tools/promote-public-api.sh`, which moves every library's `PublicAPI.Unshipped.txt` into `PublicAPI.Shipped.txt`. Tag
that commit once it is on `main`.

The packages go to GitHub Packages, and to nuget.org by
[Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) when the repository variable
`NUGET_USER` is set. The modules go to the PowerShell Gallery when the secret `PSGALLERY_API_KEY` is set,
`Community.Zabbix` first. A feed that is not configured is skipped without failing the run, so check the log.

The GitHub release is a draft until every configured feed holds the version. If a run fails part of the way (the Gallery
has short outages), use "Re-run failed jobs": the publish job takes the packages the first run built, every feed leaves
out what it already holds (`--skip-duplicate`, `tools/Publish-ZbxModules.ps1`), and the draft becomes the release at the
end. Don't re-run the whole workflow: it would build the packages again, and the feeds keep the first build's.

The publish job runs in the environment `release`. GitHub creates an environment a workflow names without any
protection, so configure it before the first release (Settings, Environments, `release`): add required reviewers, so
a person approves each publish; limit its deployment branches and tags to the tags `v*`; and store `PSGALLERY_API_KEY`
as the environment's secret, not the repository's, so no other workflow can read it. Name the environment in the
nuget.org trusted-publishing policy too.

Once, before the first release: make the repository public; turn on private vulnerability reporting; enable GitHub
Pages with GitHub Actions as its source, set the variable `DEPLOY_PAGES` to `true` and run `docs.yml`; add a nuget.org
trusted-publishing policy for `schroeder247/community-zabbix`, `release.yml` and the environment `release`; create
that environment with its reviewers (above); and create a Gallery key scoped to `Community.Zabbix*` with an expiry,
stored as the environment's secret.

Also once, before the first stable release, in the code (each is a change of its own, with its CHANGELOG entry):

- The test floors (`ZabbixTestFloor` in each test project) recomputed from the counts of a green run of each CI leg.
- Ask nuget.org to reserve the `Community.Zabbix` id prefix, and update "Package identity" in `docs/design/decisions.md`
  with its answer.

After each release: raise the version in `Directory.Build.props` (the next `VersionSuffix`, or the next
`VersionPrefix`) and run `tools/regenerate-templates.sh`, so no later build carries the released version; set
`ZabbixPackageValidationBaseline` to the version just published when it is a stable one; add a new `## [Unreleased]`
heading; and move the `--version` pins in `docs/start/install.md`.

## Code of conduct

Be respectful. The full text, and how to report a problem, is [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
