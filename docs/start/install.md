<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->
# Install

The libraries target .NET 10 and .NET 11 (`net10.0` and `net11.0`), the newest LTS and the newest STS release of .NET,
and each package carries both builds: an application on .NET 10 gets the `net10.0` one, an application on .NET 11 the
`net11.0` one. To build an application that uses them, you need the SDK of the .NET it targets. The modules need
PowerShell 7.6 or later on Windows, macOS, or Linux: they're built for .NET 10, which PowerShell 7.6 runs on, and the same
build loads in PowerShell 7.7, which runs on .NET 11. Windows PowerShell 5.1 isn't supported. One build of each module runs
on every operating system.

## Supported versions

| | Supported | What CI runs |
| --- | --- | --- |
| .NET 10 (LTS) | Yes: every package carries a `net10.0` build | Both test suites on `net10.0`, on Linux, Windows and macOS, and the Native AOT smoke |
| .NET 11 (STS) | Yes: every package carries a `net11.0` build | Both test suites on `net11.0`, on Linux, Windows and macOS, and the Native AOT smoke |
| PowerShell 7.6 (LTS) | Yes: the manifests' minimum | Every module test in process on PowerShell 7.6.8, the module suite's `net10.0` build, on Linux, Windows and macOS |
| PowerShell 7.7 | Yes | Every module test in process on PowerShell 7.7.0, the module suite's `net11.0` build, and the modules staged, imported and run in a fresh `pwsh` 7.7 |

The packages build for every .NET release Microsoft supports on the day a release of them ships
([ADR 0029](../adr/0029-target-frameworks.md)): today .NET 10, an LTS release, and .NET 11, an STS release, both supported
until November 14, 2028 ([.NET support policy](https://dotnet.microsoft.com/platform/support/policy/dotnet-core)). A new
.NET release adds its target in the next release of the packages: .NET 12 makes the build `net10.0`, `net11.0` and
`net12.0`. A target leaves in the first release after its .NET's end of support, never before, so an application on a
supported .NET always gets a build, and that release is a minor version. The modules build for the .NET the oldest
supported PowerShell runs on, PowerShell 7.6 on .NET 10, and move with it. The build moves to a newer SDK in one reviewed
change. [Features](../reference/features.md#what-the-net-11-build-adds) lists what the `net11.0` build does differently.

> [!IMPORTANT]
> No release has been published yet. Until 1.0.0-rc.1 is, use [your own build](#use-your-own-build) of the packages, or
> [build the modules from source](#from-source). The sections on feeds and releases below apply from that release on.

The first release will be 1.0.0-rc.1, the release candidate for 1.0.0. A prerelease installs only when you ask for one:
add `--prerelease` to `dotnet add package`, `-Prerelease` to `Install-PSResource`, or name the version
(`--version 1.0.0-rc.1`, `-Version 1.0.0-rc1`). Every section below carries the same files.

## The runtimes an application needs

An application runs on the runtime of the .NET it targets, and the SDK you build with brings only its own:

| What you run | What it needs installed |
| --- | --- |
| An application that targets `net11.0`, on a machine with the .NET 11 SDK | Nothing more. The SDK brings the .NET 11 runtime and the ASP.NET Core 11 runtime. |
| An application that targets `net10.0`, on a machine with only the .NET 11 SDK | The .NET 10 runtime, and the ASP.NET Core 10 runtime if it uses `Community.Zabbix.Proxy`. |
| An application that uses `Community.Zabbix.Proxy`, on a machine with no SDK | The ASP.NET Core runtime beside the .NET runtime, both of the version the application targets. |
| The same application in a container | An `aspnet` base image (`mcr.microsoft.com/dotnet/aspnet`), not `runtime`: on `runtime` it ends at once, asking for `Microsoft.AspNetCore.App`. |
| The [samples](../../samples/README.md), built from this repository with the .NET 11 SDK | Nothing more. Every sample targets `net10.0`, and `samples/Directory.Build.props` sets `RollForward` to `Major`, so a sample runs on the .NET 11 runtimes the SDK brings where .NET 10 isn't installed. |
| The PowerShell modules | PowerShell alone. The modules carry the parts of ASP.NET Core their listeners use. |

- `Community.Zabbix.Proxy` holds the listeners: the trapper, the passive agent, the proxies and the connector. They run on
  ASP.NET Core's server, so the package references the ASP.NET Core shared framework (`Microsoft.AspNetCore.App`), and so does
  every application that references the package. The other packages need the .NET runtime only.
- `dotnet --list-runtimes` shows what a machine has: a `Microsoft.NETCore.App` line and a `Microsoft.AspNetCore.App` line for
  each version. [Download .NET](https://dotnet.microsoft.com/download/dotnet) has both runtimes for every version, and they
  install beside the ones you have.
- An application whose runtime is missing stops at start with "You must install or update .NET to run this application", and
  names the framework and the version it looked for.
- The samples run on a newer runtime than the one they target, because their folder sets `RollForward` to `Major`
  ([Run a sample](../../samples/README.md#run-a-sample)). The setting is in no sample's project file, so an application you
  copy from a sample doesn't take it: install the runtime your application targets, or set `DOTNET_ROLL_FORWARD=Major` to try
  it once on the newer runtime you have.
- A project of your own from `dotnet new console` targets the .NET of your SDK, so it needs nothing more on the machine that
  builds it.

## From nuget.org and the PowerShell Gallery

These nine packages are the usual starting points. The build also produces `Community.Zabbix.Api`
and `Community.Zabbix.Abstractions`, which the SDK brings in automatically. The OTLP exporter is a module
implementation detail. See [Analyzer diagnostics](../analyzer-diagnostics.md) to set the `<ZabbixServerVersion>` project property.

```bash
dotnet add package Community.Zabbix.Sdk --prerelease                                # the API client and the tree
dotnet add package Community.Zabbix.Wire --prerelease                               # ZabbixWireClient
dotnet add package Community.Zabbix.Agent --prerelease                              # agents, the send loop and the stores
dotnet add package Community.Zabbix.Proxy --prerelease                              # trapper, passive agent, proxies, connector
dotnet add package Community.Zabbix.Agent.Storage.EntityFrameworkCore --prerelease  # a durable store on EF Core
dotnet add package Community.Zabbix.Agent.Plugins --prerelease                      # item providers loaded from a folder
dotnet add package Community.Zabbix.Agent.DotNet --prerelease                       # the host's .NET applications as an agent's keys
dotnet add package Community.Zabbix.Testing --prerelease                            # a fake API, for your tests
dotnet add package Community.Zabbix.Testing.Server --prerelease                     # a fake server, for your agents' tests
```

Install the modules for the current user:

```powershell
Install-PSResource Community.Zabbix -Prerelease
Install-PSResource Community.Zabbix.Agent -Prerelease   # agent sessions; installs Community.Zabbix
Install-PSResource Community.Zabbix.Proxy -Prerelease   # proxy sessions and the connector stream; installs Community.Zabbix
```

`Update-PSResource Community.Zabbix* -Prerelease` updates all three. Until 1.0.0 is out, `--prerelease` and `-Prerelease` pick
it; from 1.0.0 on, leave them out. `Install-Module` (PowerShellGet 2) works too.

## From a GitHub release

Every release on the [Releases page](https://github.com/schroeder247/community-zabbix/releases) carries the same files
the feeds receive:

| File | What it is |
| --- | --- |
| `Community.Zabbix-<version>.zip`, `Community.Zabbix.Agent-<version>.zip`, `Community.Zabbix.Proxy-<version>.zip` | The three modules, each as its module folder |
| `Community.Zabbix.<package>.<version>.nupkg` | The eleven NuGet packages |
| `Community.Zabbix.<package>.<version>.snupkg` | Their symbol packages, for debugging into the SDK |
| `Community.Zabbix.<package>.<version>.spdx.json` | Each package's software bill of materials (SPDX 2.2) |
| `template_*.yaml` | The Zabbix templates whose keys the SDK's agents answer, to import into the server ([ASP.NET Core](https://github.com/schroeder247/community-zabbix/tree/main/templates/aspnetcore), [.NET applications](https://github.com/schroeder247/community-zabbix/tree/main/templates/dotnet-applications)) |

**The modules.** Download the zips and extract them into your user modules folder, the first folder on
`$env:PSModulePath`. On Windows, unblock each zip first: Windows marks a downloaded file as coming from the internet,
and PowerShell's execution policy can then refuse to load the module.

```powershell
$version = '1.0.0-rc.1'
$modules = ($env:PSModulePath -split [IO.Path]::PathSeparator)[0]   # Documents\PowerShell\Modules on Windows,
                                                                     # ~/.local/share/powershell/Modules elsewhere
foreach ($module in 'Community.Zabbix', 'Community.Zabbix.Agent', 'Community.Zabbix.Proxy') {
    $zip = "$module-$version.zip"
    Invoke-WebRequest "https://github.com/schroeder247/community-zabbix/releases/download/v$version/$zip" -OutFile $zip
    if ($IsWindows) { Unblock-File $zip }
    Expand-Archive $zip -DestinationPath $modules -Force
}
Import-Module Community.Zabbix.Agent    # imports Community.Zabbix first
```

Take only the zips you need, but always `Community.Zabbix`: the agent and proxy modules hold only what it does not,
and each requires the `Community.Zabbix` of its own version. To update, delete the three module folders first, then
extract the new release: extracting over an older one can leave its files behind.

**The packages.** Download the `.nupkg` files into a folder and add it as a package source. Download all eleven: a
package depends on its siblings at exactly its own version. Its other dependencies still come from nuget.org.

```bash
gh release download v1.0.0-rc.1 --repo schroeder247/community-zabbix --pattern '*.nupkg' --dir ./zabbix-packages
dotnet nuget add source "$PWD/zabbix-packages" --name zabbix-release
dotnet add package Community.Zabbix.Sdk --version 1.0.0-rc.1
```

## From GitHub Packages

Every release is also pushed to the NuGet feed of this repository's owner on GitHub Packages. GitHub Packages asks for a token
even for public packages: create a personal access token (classic) with the `read:packages` scope, then add the feed once:

```bash
dotnet nuget add source https://nuget.pkg.github.com/schroeder247/index.json --name github-schroeder247 \
    --username <your GitHub user> --password <the token> --store-password-in-clear-text
dotnet add package Community.Zabbix.Sdk
```

On Windows the password is stored encrypted and `--store-password-in-clear-text` can be left out. Never commit the
`nuget.config` that holds the token.

## Check what you downloaded

Every file on a release has a build-provenance attestation: a signed statement of the workflow run, commit and tag
that produced it. The GitHub CLI (signed in) checks one:

```bash
gh attestation verify Community.Zabbix-1.0.0-rc.1.zip --repo schroeder247/community-zabbix
```

A file that was altered, or built anywhere but this repository's release workflow, fails the check. The `.spdx.json`
beside each package lists every file and dependency the package holds.

The `Community.Zabbix` id prefix isn't reserved on nuget.org, so check the owner nuget.org shows, not the id alone. The packages
carry no author signature: nuget.org adds its repository signature, and the attestation above says what built the file.
[Who published a package](../../SECURITY.md#who-published-a-package) has the details.

## From source

Use **.NET SDK 11.0.101**. The repository's `global.json` disables roll-forward. Restore needs nuget.org
or a populated package cache. Install the .NET 10 and ASP.NET Core 10 runtimes alongside .NET 11 to run both
test targets. See [CONTRIBUTING.md](../../CONTRIBUTING.md) for the .NET 8 attach tests and other prerequisites.

```bash
git clone https://github.com/schroeder247/community-zabbix.git && cd community-zabbix
dotnet restore Zabbix.slnx --locked-mode
dotnet build Zabbix.slnx -c Release --no-restore
dotnet pack Zabbix.slnx -c Release -o ~/zabbix-packages                                  # the NuGet packages
pwsh -File tools/Stage-ZbxModules.ps1 -Configuration Release -Destination ~/zabbix-modules # the modules as installed folders
```

Each library builds into `src/<project>/bin/Release/net10.0/` and `src/<project>/bin/Release/net11.0/`. The three module
projects build for `net10.0` only, and their folder is the module itself, so
`Import-Module src/Zabbix.PowerShell/bin/Release/net10.0/Community.Zabbix.psd1` loads it in place (import it before the agent or
proxy module when you load those by path). Point `$env:PSModulePath` at the staged folder, or copy its three folders into your
modules folder, to use them by name. [CONTRIBUTING.md](../../CONTRIBUTING.md) covers the tests and the other checks.

## Host the module in a C# application

A standalone PowerShell user only needs the staged modules. For an application that uses the .NET SDK directly
and also opens a runspace, align shared dependencies before starting the process. For example, a previously
loaded `Microsoft.Extensions.Compliance.Abstractions` 10.0.0.0 cannot satisfy this module's 11.1.0.0 reference.
Importing the module again in another runspace cannot replace that assembly. Restart with matching versions.

For a new host beside this checkout, put the following in the host's `Directory.Packages.props`.
The repository file `tools/Zabbix.PowerShell.Host.props` imports the matching module versions and selects
PowerShell SDK 7.6.8 for .NET 10 or 7.7.0 for .NET 11. If the application already has central version management,
merge these pins with its own and check the restored dependency graph.

```xml
<Project>
  <Import Project="../community-zabbix/tools/Zabbix.PowerShell.Host.props" />
</Project>
```

Add `<PackageReference Include="Microsoft.PowerShell.SDK" />` to an item group in the host project.
The binary module itself compiles against `System.Management.Automation`. Import its manifest into the runspace
before opening it, keep typed output, inspect the error stream and dispose each invocation.
Run `bash tests/checks/run-probe.sh` in a Release checkout to build the host in `tests/checks/Probe.cs` and exercise both runtimes.

## Use your own build

To use packages you built yourself in a project, add the folder as a package source. Use the [source prerequisites](#from-source)
even when your own project targets .NET 10. Skip the clone if the checkout already exists beside `Hello`. Run these from the parent folder of your project's folder, `Hello` (in
[1. Your first program](../sdk/01-quickstart.md#create-the-project), the folder you ran `dotnet new console` in), not from
`Hello` itself: if your terminal is in `Hello`, run `cd ..` first.

```bash
git clone https://github.com/schroeder247/community-zabbix
(cd community-zabbix && dotnet restore Zabbix.slnx --locked-mode && dotnet pack Zabbix.slnx -c Release --no-restore -o ../zabbix-packages)
dotnet new nugetconfig -o Hello                         # nuget.org, for the packages' dependencies
dotnet nuget add source "$PWD/zabbix-packages" --name zabbix-local --configfile Hello/nuget.config
export NUGET_PACKAGES="$PWD/zabbix-packages-cache"      # a private package cache; keep it set for later builds
dotnet add Hello package Community.Zabbix.Sdk --version 1.0.0-rc.1      # the version the pack wrote: Directory.Build.props
dotnet add Hello package Community.Zabbix.Wire --version 1.0.0-rc.1
```

Then go into the project's folder, `cd Hello`, and build or run it as usual. A later `dotnet add package` there takes the same
`--version 1.0.0-rc.1`, in place of `--prerelease`.

NuGet caches a package by its id and version in `~/.nuget/packages`, and never reads that version from a source again. So without the
private cache, a version restored earlier wins over the build you just packed. To empty the shared cache instead, run
`dotnet nuget locals global-packages --clear`.
