#!/bin/bash
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# Claude Code cloud sessions start without .NET, so every compile error, analyzer rule, format slip and clean-tree
# failure was found by CI, twenty minutes a round. This installs the SDK global.json pins and the .NET 10 runtime the
# net10.0 tests run on, so a session can run tools/preflight.sh before it pushes. About ten seconds when it installs;
# nothing when the install is current.
set -euo pipefail

if [ "${CLAUDE_CODE_REMOTE:-}" != "true" ]; then
  exit 0
fi

cd "${CLAUDE_PROJECT_DIR:-.}"
root="$HOME/.dotnet"
hashes="$root/.session-start.sha256"
if ! sha256sum --check --status "$hashes" 2>/dev/null; then
  rm -f "$hashes"
  mkdir -p "$root"
  script="$(mktemp)"
  # builds.dotnet.microsoft.com serves the install script and the archives; dot.net only redirects there.
  curl --fail --silent --show-error --location --retry 3 --output "$script" \
    https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh
  sdk="$(python3 -I -c 'import json,re,sys; t=open("global.json").read(); t=re.sub(r"^\s*//.*$","",t,flags=re.M); print(json.loads(t)["sdk"]["version"])')"
  bash "$script" --version "$sdk" --install-dir "$root" --no-path >&2
  # The newest .NET 10 patch, read here: the script's own channel lookup goes through aka.ms, which the cloud network
  # refuses, and falls back only after a minute of retries.
  runtime="$(curl --fail --silent --show-error --location --retry 3 https://builds.dotnet.microsoft.com/dotnet/Runtime/10.0/latest.version | tr -d '\r' | tail -1)"
  bash "$script" --runtime dotnet --version "$runtime" --install-dir "$root" --no-path >&2
  bash "$script" --runtime aspnetcore --version "$runtime" --install-dir "$root" --no-path >&2
  rm -f "$script"
  # PowerShell 7.7 (the modules' tests and the tools' scripts start pwsh), from the release CI's powershell-7-7 job also
  # takes; the dotnet global tool aborts on Linux at start.
  pwsh_root="$root/powershell"
  rm -rf "$pwsh_root"
  mkdir -p "$pwsh_root"
  curl --fail --silent --show-error --location --retry 3 \
    https://github.com/PowerShell/PowerShell/releases/download/v7.7.0/powershell-7.7.0-linux-x64.tar.gz | tar -xz -C "$pwsh_root"
  chmod +x "$pwsh_root/pwsh"
  sha256sum .claude/hooks/session-start.sh global.json > "$hashes" || rm -f "$hashes"
fi

if [ -n "${CLAUDE_ENV_FILE:-}" ]; then
  {
    echo "export DOTNET_ROOT=\"$root\""
    echo "export PATH=\"$root:$root/powershell:\$HOME/.dotnet/tools:\$PATH\""
    echo "export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1"
  } >> "$CLAUDE_ENV_FILE"
fi

# The push check that keeps personal identities out of the public history (AGENTS.md).
git config core.hooksPath .githooks

# A SessionStart hook's output reaches the session as context.
cat <<'NOTE'
community-zabbix: .NET is installed. Before every push run tools/preflight.sh (locked restore, -warnaserror build,
whitespace, clean tree; about five minutes), with a test filter for the tests you touched, for example
tools/preflight.sh --filter-class '*CancellationTests'. Pull requests run Linux and Windows only. main requires the
"Security regressions" check on an up-to-date branch: merge main into the branch first when main moved, then merge once the
PR's CI and Docs runs are green.
NOTE
