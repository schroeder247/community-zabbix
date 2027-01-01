# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
"""Hold the ground rules in AGENTS.md that a program can check. Run from the root.

    check_repository.py                 the tracked files: the layout, no working notes, no personal paths
    check_repository.py --commits ARGS  the commits `git log ARGS` lists: noreply identities, no private links
"""
import re
import subprocess
import sys

TOP = set("""
.claude .config .devcontainer .editorconfig .gitattributes .githooks .github .gitignore AGENTS.md ApiCompatExcludedAttributes.txt
BannedSymbols.txt CHANGELOG.md CLAUDE.md CODE_OF_CONDUCT.md CONTRIBUTING.md CodeMetricsConfig.txt Directory.Build.props
Directory.Build.targets Directory.Packages.props GEMINI.md LICENSE LICENSES README.md REUSE.toml SECURITY.md
THIRD-PARTY-NOTICES.md Zabbix.slnx api assets docfx.json docs global.json index.md nuget.config samples schema src templates
tests toc.yml tools
""".split())
DOCS = set("""
LEGAL.md README.md TESTING.md _template adr analyzer-diagnostics.md design generator-diagnostics.md guides powershell reference
sdk specs start toc.yml wiki
""".split())
NOTE = re.compile(r"(^|/)(HANDOFF|PLAN|STATUS|FINDINGS|RESEARCH|AUDIT|PROMPT)([-_.][^/]*)?\.(md|txt)$", re.I)
# A home folder names its owner. The names here are the samples' and the containers' own.
HOME = re.compile(r"(?:/(?:Users|home)/|[A-Z]:\\Users\\)(?!(?:app|me|runner|someone|user|vscode|zabbix|you)\b)[A-Za-z][\w.-]*")
NOREPLY = re.compile(r"^(?:[^@\s]+@users\.noreply\.github\.com|noreply@github\.com)$", re.I)
PRIVATE = re.compile(r"claude\.ai/(?:code|chat|project)|chatgpt\.com/|Claude-Session:|Requested by", re.I)


def git(*args):
    return subprocess.run(["git", *args], check=True, capture_output=True).stdout.decode("utf-8", "replace")


def tree():
    files = [f for f in git("ls-files", "-z").split("\0") if f]
    problems = [f"{t}: not a known top-level file or folder (AGENTS.md, Where things go)" for t in
                sorted({f.split("/")[0] for f in files} - TOP)]
    problems += [f"docs/{t}: not a known folder or page of the docs" for t in
                 sorted({f.split("/")[1] for f in files if f.startswith("docs/")} - DOCS)]
    problems += [f"{f}: working notes stay outside the repository" for f in files if NOTE.search(f)]
    for f in files:
        try:
            text = open(f, encoding="utf-8").read()
        except (UnicodeDecodeError, FileNotFoundError, IsADirectoryError):
            continue
        problems += [f"{f}:{text.count(chr(10), 0, m.start()) + 1}: a personal folder, {m.group()}" for m in HOME.finditer(text)]
    return f"{len(files)} tracked files", problems


def commits(selection):
    log = git("log", "--format=%H%x1f%ae%x1f%ce%x1f%B%x1e", *selection)
    records = [r.strip("\n").split("\x1f") for r in log.split("\x1e") if r.strip()]
    problems = []
    for sha, author, committer, message in records:
        # The address isn't printed: a CI log is public too.
        problems += [f"{sha[:10]}: the {role}'s email isn't a GitHub noreply address" for role, email in
                     (("author", author), ("committer", committer)) if not NOREPLY.match(email)]
        if PRIVATE.search(message):
            problems.append(f"{sha[:10]}: the message links a private session or names who asked")
    return f"{len(records)} commits", problems


if len(sys.argv) > 1 and sys.argv[1] != "--commits":
    raise SystemExit(__doc__)
checked, found = commits(sys.argv[2:]) if len(sys.argv) > 1 else tree()
print(f"{checked}, {len(found)} problems")
if found:
    raise SystemExit("\n".join(found))
