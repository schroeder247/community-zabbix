# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# The durable store works on a framework-dependent app, and an app that is trimmed or compiled ahead of time is warned at the
# constructor, since Entity Framework needs reflection. Run from the repository root.
set -euo pipefail
if (( $# > 0 )); then echo "usage: bash tests/checks/run-store.sh" >&2; exit 2; fi
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
# Analyzer overrides can regenerate tracked locks. Confine both builds to a fresh archive.
work="$(cd "$work" && pwd -P)"
mkdir "$work/snapshot" "$work/app"
git archive HEAD | tar -xf - -C "$work/snapshot"
export Repo="$work/snapshot"
cp tests/checks/Store.cs "$work/app/"
cd "$work/app"
cat > Store.csproj <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <TrimmerSingleWarn>false</TrimmerSingleWarn>
    <EnableTrimAnalyzer Condition="'$(VerifyConsumer)' == 'true'">true</EnableTrimAnalyzer>
    <EnableAotAnalyzer Condition="'$(VerifyConsumer)' == 'true'">true</EnableAotAnalyzer>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$(Repo)/src/Zabbix.Agent.Storage.EntityFrameworkCore/Zabbix.Agent.Storage.EntityFrameworkCore.csproj" />
  </ItemGroup>
  <ItemGroup Condition="'$(TargetFramework)' == 'net10.0'">
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="10.0.0" />
    <PackageReference Include="SQLitePCLRaw.bundle_e_sqlite3" Version="2.1.12" />
  </ItemGroup>
  <ItemGroup Condition="'$(TargetFramework)' == 'net11.0'">
    <PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" Version="11.0.1" />
    <PackageReference Include="SQLitePCLRaw.bundle_e_sqlite3" Version="3.0.5" />
  </ItemGroup>
</Project>
EOF
status=0
for f in net10.0 net11.0; do
    echo "$f ordinary"
    dotnet build Store.csproj -c Release -f "$f" --configfile "$Repo/nuget.config"
    dotnet "bin/Release/$f/Store.dll"
    # Analyze the application only. A warning inside EF would come too late for the caller.
    dotnet build Store.csproj -c Release -f "$f" --configfile "$Repo/nuget.config" \
        -p:VerifyConsumer=true -p:BuildProjectReferences=false --no-incremental > "$work/$f.log" 2>&1 || {
        tail -20 "$work/$f.log"; exit 1;
    }
    for code in IL2026 IL3050; do
        if ! grep -E "Store\\.cs\\(.*warning $code: .*ZabbixEntityFrameworkStore" "$work/$f.log" | head -1; then
            echo "Expected $code at the consumer's call to the store constructor on $f" >&2
            status=1
        fi
    done
done
exit "$status"
