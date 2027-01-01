#!/usr/bin/env bash
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# The codespace's tools, once, when it's created (devcontainer.json, postCreateCommand): the .NET SDK global.json pins
# and the .NET 10 runtimes the modules and samples run on, in ~/.dotnet; PowerShell 7.6 as a .NET tool; and the three
# modules built and staged into PowerShell's own modules folder, so Import-Module finds them by name, as docs/start/install.md
# ("From source") describes.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet_root="$HOME/.dotnet"
export DOTNET_ROOT="$dotnet_root" PATH="$dotnet_root:$dotnet_root/tools:$PATH" DOTNET_NOLOGO=1

install="$(mktemp)"
curl --fail --silent --show-error --location --retry 3 --output "$install" https://dot.net/v1/dotnet-install.sh
bash "$install" --jsonfile "$root/global.json" --install-dir "$dotnet_root" --no-path
bash "$install" --channel 10.0 --runtime dotnet --install-dir "$dotnet_root" --no-path
bash "$install" --channel 10.0 --runtime aspnetcore --install-dir "$dotnet_root" --no-path
rm -f "$install"

dotnet tool update --global PowerShell --version '7.6.*'

dotnet build "$root/src/Zabbix.PowerShell.Agent" --configuration Release
dotnet build "$root/src/Zabbix.PowerShell.Proxy" --configuration Release
pwsh -NoProfile -File "$root/tools/Stage-ZbxModules.ps1" -Configuration Release -Destination "$HOME/.local/share/powershell/Modules"
echo "post-create: the SDK, PowerShell $(pwsh -NoProfile -Command "\$PSVersionTable.PSVersion.ToString()") and the modules are ready"
