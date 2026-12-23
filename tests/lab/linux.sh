#!/usr/bin/env bash
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# CI's Linux leg on a machine that isn't Linux: the build job's ubuntu-latest steps, in their order
# (.github/workflows/ci.yml), in the .NET SDK's container image of the version global.json pins. It is how the paths only
# Linux reaches run before a push: the bundled items' Linux files and calls, a socket peer's credentials, PID
# namespaces, a case-sensitive file system.
#
#   linux.sh                          the whole leg: shellcheck (on this machine), the .NET 10 runtimes the net10.0
#                                     builds run on, the .NET 8 runtime for the attach test, restore, the Release build
#                                     under -warnaserror, the whitespace check, the clean-tree gate, every test project
#                                     on net10.0 and net11.0 with the repository's tests, the pack with SBOMs, the
#                                     versions, the modules' install and Gallery checks, the package smoke
#   linux.sh -- <test arguments>      restore, build and the test projects only, the arguments passed to each, e.g.
#                                     linux.sh -- --filter-class '*.PlatformItemsTests' (no floors: a filtered run is
#                                     below them by design; a project the filter leaves empty doesn't fail)
#
# The working tree is copied into the container without its bin and obj folders, so the host's build output and the
# container's never meet, and nothing is written back. The clean-tree gate compares the copy's git status after the
# build with its status before, so local edits not yet committed don't fail it. NuGet's packages stay in the named
# volume zbx-linux-nuget-docs between runs, with their XML documentation: the SDK image skips it (NUGET_XMLDOC_MODE=skip),
# and each package's configuration schema takes its options' descriptions from it, Polly's included, so the container
# extracts it as a CI runner does. A cache filled while it was skipped holds none, hence a volume of its own. With the lab's PostgreSQL up (lab.sh start pg) the EF store's tests run against
# it, as they do against CI's service container; without it they skip. The SDK image carries the runtimes of its own
# major (.NET 11); the .NET 10 runtimes the test projects' net10.0 builds run on (docs/adr/0029-target-frameworks.md),
# the .NET 8 runtime, PSScriptAnalyzer and the package smoke's restore come from the network, as on CI.
#
# The container's memory is capped (LINUX_MEMORY, 3g), swap included: a test process that runs away is killed inside
# this container, never beside the other containers an engine's VM runs. The test projects run one at a time for the
# same reason. The runtime's own defaults hold in the container: a process sees the cap as its machine's memory, and
# the collector's heap limit is 75% of it (Learn, "Runtime configuration options for garbage collection", heap hard
# limit percent), so no collector setting is passed.
#
#   CONTAINER_ENGINE   the engine: podman, else docker
#   LINUX_MEMORY       the container's memory cap (3g), in the engine's --memory form
#   LINUX_BUILD_NODES  MSBuild's node count in the container (3)
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$here/../.." && pwd)"
engine="${CONTAINER_ENGINE:-$(command -v podman || command -v docker || true)}"
[[ -n "$engine" ]] || { echo "linux.sh: no container engine found; install podman or docker" >&2; exit 2; }
version="$(sed -n 's/.*"version": *"\([0-9.]*\)".*/\1/p' "$root/global.json" | head -1)"
[[ -n "$version" ]] || { echo "linux.sh: global.json names no SDK version" >&2; exit 2; }
image="mcr.microsoft.com/dotnet/sdk:$version"
memory="${LINUX_MEMORY:-3g}"
nodes="${LINUX_BUILD_NODES:-3}"
name="zbx-linux-leg"

tests=() filtered=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --) shift; tests=("$@"); filtered=1; break ;;
    *) echo "linux.sh: unknown argument $1 (usage: linux.sh [-- <test arguments>])" >&2; exit 2 ;;
  esac
done

# CI's first gate runs on this machine: the image has no shellcheck, and the scripts are the same files.
if [[ "$filtered" == 0 ]]; then
  if command -v shellcheck > /dev/null; then
    (cd "$root" && shellcheck tools/*.sh tests/lab/*.sh .devcontainer/*.sh)
  else
    echo "linux.sh: shellcheck is not installed here; CI's shellcheck step is left out" >&2
  fi
fi

# The lab's PostgreSQL as a container reaches the host; without it the EF store's tests skip.
postgres=""
if (exec 3<>"/dev/tcp/127.0.0.1/55432") 2>/dev/null; then
  postgres="Host=host.containers.internal;Port=55432;Database=zbxtest;Username=zbxtest;Password=zbxtest;Timeout=5"
fi

# What runs in the container: the build job's steps, in ci.yml's order.
# shellcheck disable=SC2016 # the container's shell expands these, not this one
script='
set -euo pipefail
nodes="$1" filtered="$2"
shift 2
mkdir -p /work
tar -C /src --exclude=bin --exclude=obj --exclude=_site --exclude=TestResults --exclude=trx --exclude=packages -cf - . | tar -C /work -xf -
cd /work
git config --global --add safe.directory /work
step() { printf "\n== %s\n" "$1" >&2; }
dotnet_root="$(dirname "$(readlink -f "$(command -v dotnet)")")"
curl --fail --silent --show-error --location --retry 3 --output /tmp/dotnet-install.sh https://dot.net/v1/dotnet-install.sh
step "The .NET 10 runtimes the net10.0 builds run on"
bash /tmp/dotnet-install.sh --runtime dotnet --channel 10.0 --install-dir "$dotnet_root" --no-path > /dev/null
bash /tmp/dotnet-install.sh --runtime aspnetcore --channel 10.0 --install-dir "$dotnet_root" --no-path > /dev/null
if [[ "$filtered" == 0 ]]; then
  step "The .NET 8 runtime for the attach test"
  bash /tmp/dotnet-install.sh --runtime dotnet --channel 8.0 --install-dir "$dotnet_root" --no-path > /dev/null
fi
ls "$dotnet_root/shared/Microsoft.NETCore.App" "$dotnet_root/shared/Microsoft.AspNetCore.App"
before="$(git status --porcelain; git diff | sha256sum)"
step "restore"
dotnet restore Zabbix.slnx
step "build (Release, -warnaserror)"
# The API client is the largest compile by far, and its two target frameworks would compile at once: together they pass
# the memory cap (csc killed, exit code 137). It is built first, one target at a time; the build of the solution then finds
# it up to date.
dotnet build src/Zabbix.Sdk/Zabbix.Sdk.csproj --configuration Release --no-restore -warnaserror -m:1
dotnet build Zabbix.slnx --configuration Release --no-restore -warnaserror "-m:$nodes"
step "The single-file samples build"
for program in samples/SingleFile/*.cs; do dotnet build "$program" --configuration Release; done
# The compiler server and the build nodes would otherwise sit beside the tests, holding the memory they need.
dotnet build-server shutdown > /dev/null
if [[ "$filtered" == 0 ]]; then
  step "format (whitespace)"
  dotnet format whitespace Zabbix.slnx --verify-no-changes --no-restore
  step "The build left the tree clean"
  after="$(git status --porcelain; git diff | sha256sum)"
  if [[ "$after" != "$before" ]]; then
    git status --porcelain
    echo "linux.sh: the build or dotnet format changed the tree (listed above); generated output belongs under obj/ or bin/" >&2
    exit 1
  fi
fi
step "test"
if [[ "$filtered" == 1 ]]; then
  # A filter leaves the other projects with no tests, which exits 8 (zero tests ran); that one exit code is ignored.
  dotnet test --solution Zabbix.slnx --configuration Release --no-build --max-parallel-test-modules 1 -p:ZabbixRepositoryTests=true -p:ZabbixInnerLoop=true -- "$@" --ignore-exit-code 8
  exit 0
fi
dotnet test --solution Zabbix.slnx --configuration Release --no-build --max-parallel-test-modules 1 -p:ZabbixRepositoryTests=true --results-directory /tmp/trx -- --report-trx
# The counts of each project, which the combined summary above adds up.
for trx in /tmp/trx/*.trx; do
  printf "%s: %s\n" "$(grep -o "storage=\"[^\"]*\"" "$trx" | head -1 | sed "s|.*/||; s|\"||")" "$(grep -o "<Counters [^>]*" "$trx" | head -1 | sed "s/<Counters //; s| */$||")" >&2
done
step "pack (SBOMs)"
dotnet pack Zabbix.slnx --configuration Release --no-build -warnaserror -m:1 -p:ZabbixSbom=true --output packages
# The pwsh steps as CI runs them (shell: pwsh), which stops at the first error.
pwsh_step() { step "$1"; { echo "\$ErrorActionPreference = \"Stop\""; cat; } > /tmp/step.ps1; pwsh -NoProfile -File /tmp/step.ps1; }
pwsh_step "The versions agree" <<"PS"
./tools/Test-ZbxReleaseVersion.ps1
PS
pwsh_step "The modules install from a feed" <<"PS"
./tools/Stage-ZbxModules.ps1 -Configuration Release -Destination /tmp/stage
./tools/Test-ZbxModuleInstall.ps1 -Stage /tmp/stage
PS
pwsh_step "The modules pass the Gallery checks" <<"PS"
foreach ($attempt in 1..3) {
  try { Install-Module PSScriptAnalyzer -RequiredVersion 1.25.0 -Force -Scope CurrentUser -ErrorAction Stop; break }
  catch { if ($attempt -eq 3) { throw }; Write-Warning "Installing PSScriptAnalyzer failed ($attempt of 3): $_"; Start-Sleep -Seconds 60 }
}
./tools/Test-ZbxScriptAnalysis.ps1 -Stage /tmp/stage
PS
pwsh_step "The packages restore and build as packages" <<"PS"
./tools/Test-ZbxPackages.ps1 -Packages packages
PS
'

host=()
[[ "$(basename "$engine")" == docker ]] && host=(--add-host "host.containers.internal:host-gateway")

database="without PostgreSQL (the EF store's tests skip)"
[[ -n "$postgres" ]] && database="with the lab's PostgreSQL"
echo "linux.sh: $image on $(basename "$engine") as $name, memory capped at $memory, $database" >&2
# An empty array is unbound to bash 3.2 (macOS's) under set -u, hence the ${name[@]+…} form.
exec "$engine" run --rm --name "$name" --memory "$memory" --memory-swap "$memory" --security-opt label=disable ${host[@]+"${host[@]}"} \
  --volume "$root:/src:ro" --volume zbx-linux-nuget-docs:/root/.nuget/packages \
  --env "ZABBIX_TEST_POSTGRES=$postgres" --env DOTNET_CLI_TELEMETRY_OPTOUT=1 --env DOTNET_NOLOGO=1 --env NUGET_XMLDOC_MODE=none \
  "$image" bash -c "$script" linux "$nodes" "$filtered" ${tests[@]+"${tests[@]}"}
