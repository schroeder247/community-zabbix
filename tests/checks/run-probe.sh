# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
# Invoke from the repository root after building the Release solution.
# Optionally pass a disposable lab state directory to exercise live reads.
set -eu
if (( $# > 1 )); then echo "usage: bash tests/checks/run-probe.sh [--floors | lab-state-directory]" >&2; exit 2; fi
root="$(pwd -P)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
# MSBuild computes relative project references. Use the physical path on macOS (/var -> /private/var).
work="$(cd "$work" && pwd -P)"
cp tests/checks/Probe.cs tests/checks/BclCases.cs tests/checks/Model.cs "$work/"
cat > "$work/Directory.Packages.props" <<'EOF'
<Project>
  <Import Project="$(Repo)/tools/Zabbix.PowerShell.Host.props" />
</Project>
EOF
if [[ ${1:-} == --floors ]]; then
    shift
    # Same engine references, with no host-level transitive dependency alignment.
    cat > "$work/Directory.Packages.props" <<'EOF'
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="Microsoft.PowerShell.SDK" Version="7.6.8" Condition="'$(TargetFramework)' == 'net10.0'" />
    <PackageVersion Include="Microsoft.PowerShell.SDK" Version="7.7.0" Condition="'$(TargetFramework)' == 'net11.0'" />
  </ItemGroup>
</Project>
EOF
fi
cat > "$work/Probe.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$(Repo)/src/Zabbix.Testing/Zabbix.Testing.csproj" />
    <ProjectReference Include="$(Repo)/src/Zabbix.Wire/Zabbix.Wire.csproj" />
    <PackageReference Include="Microsoft.PowerShell.SDK" />
  </ItemGroup>
</Project>
EOF
export Repo="$root"
dotnet build "$work/Probe.csproj" -c Release --configfile "$root/nuget.config"
status=0
for framework in net10.0 net11.0; do
    dotnet "$work/bin/Release/$framework/Probe.dll" \
        "$root/src/Zabbix.PowerShell/bin/Release/net10.0/Community.Zabbix.psd1" "$root/schema/zabbix-api.json" "$@" || status=1
done
exit "$status"
