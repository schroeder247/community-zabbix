# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Run from the repository root. Uses the SDK, platform compiler and matching native runtime packs.
set -eu
case "${1:-named}" in
    named|anonymous) ;;
    *) echo "usage: bash tests/checks/run-query.sh [named|anonymous]" >&2; exit 2 ;;
esac
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
work="$(cd "$work" && pwd -P)"
export Repo
Repo="$(pwd -P)"
cp tests/checks/Query.cs "$work/Query.cs"
cat > "$work/Query.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
    <DefineConstants Condition="'$(Projection)' == 'anonymous'">$(DefineConstants);ANONYMOUS</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$(Repo)/src/Zabbix.Testing/Zabbix.Testing.csproj" />
  </ItemGroup>
</Project>
EOF
status=0
for framework in ${FRAMEWORKS:-net10.0 net11.0}; do
    echo "$framework ${1:-named}"
    if dotnet publish "$work/Query.csproj" -c Release -f "$framework" -o "$work/$framework" \
        -warnaserror -p:Projection="${1:-named}" -p:RestoreConfigFile="$Repo/nuget.config"; then
        "$work/$framework/Query" || status=1
    else
        status=1
    fi
done
exit "$status"
