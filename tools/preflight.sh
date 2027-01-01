#!/bin/bash
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
#
# The gates of CI's Linux build that fail most often, run before a push: restore in locked mode, the whole solution
# under -warnaserror (every analyzer and style rule), the whitespace check, the clean-tree gate, and shellcheck when it
# is installed, then the Scope=Repository tests, which read the tree (comment rules, docs samples and links). Each of
# these, missed locally, is found by CI twenty minutes after the push.
# With a test filter, also runs those tests (an MTP filter, for example --filter-class '*CancellationTests').
#   tools/preflight.sh
#   tools/preflight.sh --filter-class '*ZabbixClientTests'
set -euo pipefail
cd "$(dirname "$0")/.."

step() { printf '\n== %s\n' "$*"; }

before="$(git status --porcelain)"
step restore
dotnet restore Zabbix.slnx --locked-mode
step "build (Release, -warnaserror)"
dotnet build Zabbix.slnx --configuration Release --no-restore -warnaserror
step "format whitespace"
dotnet format whitespace Zabbix.slnx --verify-no-changes --no-restore
# CI's clean-tree gate: the build writes nothing into the source tree. Compared with the status before the build, so
# your own uncommitted edits do not count.
step "clean tree"
after="$(git status --porcelain)"
if [ "$before" != "$after" ]; then
  diff <(echo "$before") <(echo "$after") || true
  echo "the build changed or added files in the source tree (above); generated output belongs under obj/ or bin/"
  exit 1
fi
if command -v shellcheck >/dev/null; then
  step shellcheck
  shellcheck tools/*.sh tests/lab/*.sh .devcontainer/*.sh .claude/hooks/*.sh
fi
step "repository tests (Scope=Repository)"
dotnet test --solution Zabbix.slnx --configuration Release --no-build -- --ignore-exit-code "8;9" --filter-trait "Scope=Repository"
if [ "$#" -gt 0 ]; then
  step "tests $*"
  # A filtered run sits under each project's test floor (exit 9) and some projects match nothing (exit 8); a failed test
  # still exits 2.
  dotnet test --solution Zabbix.slnx --configuration Release --no-build -- --ignore-exit-code "8;9" "$@"
fi
step "preflight passed"
