# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.
# SPDX-FileCopyrightText: 2026 Community Zabbix contributors
# SPDX-License-Identifier: MPL-2.0
"""Check the documents for what no compiler sees: links to files (a page on the site links only to what's on the site), the README's host selection, the error ids the help topic
names, the selection parameter in the help scripts, and the generator kinds the ZBX0002 reference lists, the read calls the SDK no longer has, the reads that aren't LINQ, and the shape of a side-by-side comparison. Run from the root."""
import json
import os
from pathlib import Path
import re
import subprocess
from urllib.parse import unquote, urlsplit


def section(text, title):
    return text.partition("\n## " + title + "\n")[2].partition("\n## ")[0].strip()


def on_site(path):
    """Whether docfx.json puts the file on the site, as a page or as a resource."""
    def matches(globs, name):
        return any(re.fullmatch(re.escape(g).replace(r"\*\*/", "(?:.*/)?").replace(r"\*\*", ".*").replace(r"\*", "[^/]*"), name) for g in globs)

    for group in site["content"] + site["resource"]:
        root = group.get("src", ".")
        if Path(path).is_relative_to(root):
            name = Path(path).relative_to(root).as_posix()
            if matches(group["files"], name) and not matches(group.get("exclude", []), name):
                return True
    return False


repository = "https://github.com/schroeder247/community-zabbix"
site = json.loads(Path("docfx.json").read_text(encoding="utf-8"))["build"]
paths = [Path(p) for p in subprocess.check_output(["git", "ls-files", "-z"], text=True).split("\0") if p]
pages = {p: p.read_text(encoding="utf-8") for p in paths if p.suffix == ".md"}
failures = []

links = 0
for page, text in pages.items():
    prose = re.sub(r"^```.*?^```", "", text, flags=re.M | re.S)
    for link in re.findall(r"\]\(([^)\s]+)\)", prose):
        url = urlsplit(link)
        if link.startswith(repository + "/"):
            kind, _, target = unquote(url.path).split("/community-zabbix/", 1)[1].partition("/")
            file = f"docs/wiki/{target}.md" if kind == "wiki" and target else target.removeprefix("main/") if kind in ("blob", "tree") else "."
            links += 1
            if not Path(file).exists():
                failures.append(f"{page}: no file {file} for {link}")
        if url.scheme or not url.path or link.startswith("/"):
            continue
        links += 1
        if not (page.parent / unquote(url.path)).exists():
            failures.append(f"{page}: no file {url.path}")
        elif on_site(page) and not on_site(os.path.normpath(page.parent / unquote(url.path))):
            failures.append(f"{page}: {url.path} isn't on the site; link to it under {repository}")

# A sample in a page is compiled; a call named in a sentence isn't. The changelog names the old calls where they were replaced, and alpha.1's notes stay as written.
old_call = re.compile(r"\bzabbix\.[A-Z]\w+\[|\.(?!Settings)[A-Z]\w+s\.GetAsync\((?:q =>|…|\.\.\.|\))")
old_stream = re.compile(r"\bGet(?:History|Trends|Latest|Items)Async\b")
for page, text in pages.items():
    if page == Path("CHANGELOG.md"):
        text = text.partition("\n## [1.0.0-alpha.1]")[0]
    for number, line in enumerate(text.splitlines(), 1):
        if "Replace" not in line and (call := old_call.search(line)):
            failures.append(f"{page}:{number}: {call[0]} is the old call; write ListAsync, ById, ByName or ByKey")
        if (stream := old_stream.search(line)) and page.name != "CHANGELOG.md":
            failures.append(f"{page}:{number}: {stream[0]} is the old name; a stream is EnumerateHistoryAsync, EnumerateTrendsAsync, EnumerateItemsAsync or EnumerateLastValuesAsync")

# A page or a sample reads with LINQ. Setting the get's own parameters is a side note, which chapter 2 has and chapter 3 points to.
parameters_lambda = re.compile(r"\.(?:List|Count|LongCount|Enumerate)Async\(\s*\(?\w+\)?\s*=>")
side_notes = {Path("docs/sdk/02-api-client.md"), Path("docs/sdk/03-linq-queries.md"), Path("CHANGELOG.md")}
samples = {p: p.read_text(encoding="utf-8") for p in paths if p.suffix == ".cs" and p.is_relative_to("samples")}
for page, text in (pages | samples).items():
    if page in side_notes or page.is_relative_to("docs/adr") or page.is_relative_to("docs/design"):
        continue
    for call in parameters_lambda.finditer(text):
        failures.append(f"{page}:{text.count(chr(10), 0, call.start()) + 1}: read with LINQ, as in Where(...).ToListAsync(); a lambda over the get's parameters is a side note of chapter 2")

# The site lays a comparison out in two columns by its panes: each starts with a bold name alone, and holds a sample.
comparisons = 0
for page, text in pages.items():
    opened = len(re.findall(r'^<div class="czb-compare">', text, flags=re.M))
    boxes = re.findall(r'^<div class="czb-compare">\n\n(.*?)\n\n</div>$', text, flags=re.M | re.S)
    comparisons += len(boxes)
    if len(boxes) != opened:
        failures.append(f"{page}: a czb-compare div needs a blank line after it opens and before it closes")
    for box in boxes:
        panes = re.split(r"^\*\*[^*\n]+\*\*$", box, flags=re.M)
        if panes[0].strip() or len(panes) < 3 or any("```" not in pane for pane in panes[1:]):
            failures.append(f"{page}: a comparison is two or more panes, each a bold name on a line of its own and then a sample")
if comparisons < 15:
    failures.append(f"Found only {comparisons} comparisons: the pattern no longer matches the pages")

commands = {p.stem for p in pages if p.match("docs/reference/Community.Zabbix*/*-Zbx*.md")}
scripts = [p for p in paths if p.match("src/Zabbix.PowerShell*/Examples/*.ps1") and p.stem in commands]
if not scripts:
    failures.append("No help script was found for a documented command")
failures += [f"{p}: use the command's real selection parameter, not -Select" for p in scripts
             if re.search(r"(?<!\w)-Select\b", p.read_text(encoding="utf-8"))]

topic = Path("src/Zabbix.PowerShell/en-US/about_Community.Zabbix_ErrorHandling.help.txt").read_text(encoding="utf-8")
failures += [f"about_Community.Zabbix_ErrorHandling omits {e}" for e in ("ZabbixBatchNotSent", "InputObjectNotBound") if e not in topic]

# Verify-Lab.ps1 runs these two selections against a server; the README has to keep showing what it runs.
quickstart = section(pages[Path("README.md")], "Quickstart")
failures += [f"README.md, Quickstart: expected {e}" for e in
             ("Get-ZbxHost -Name 'web-*'", '.Where(h => h.HostName.Like("web-*"))') if e not in quickstart]

# The install page packs src/Packages.slnf: every project under src/ but the modules', as Zabbix.slnx lists them.
listed = [p for p in re.findall(r'Path="(src/[^"]+)"', Path("Zabbix.slnx").read_text(encoding="utf-8")) if "PowerShell" not in p]
if not listed or json.loads(Path("src/Packages.slnf").read_text(encoding="utf-8"))["solution"]["projects"] != listed:
    failures.append("src/Packages.slnf: list the projects under src/ that Zabbix.slnx lists, in its order, without the modules")

schema = json.loads(Path("schema/zabbix-api.json").read_text(encoding="utf-8"))
typed = Path("src/Zabbix.Generator/ZabbixTypedFields.cs").read_text(encoding="utf-8")
constants = dict(re.findall(r'public const string (\w+) = "([^"]+)";', typed))
emitter = Path("src/Zabbix.Generator/ZabbixApiEmitter.cs").read_text(encoding="utf-8")
cases = emitter.split("private string? ClrType(", 1)[1].split("default:", 1)[0]
kinds = set(re.findall(r'(?:case|or) "(\w+)"', cases))
kinds.update(constants[name] for name in re.findall(r"case ZabbixTypedFields\.(\w+):", cases))
kinds.update(f["kind"] for t in schema["types"] for f in t["fields"] if ":" not in f["kind"])
missing = kinds - set(re.findall(r"`(\w+)`", section(pages[Path("docs/generator-diagnostics.md")], "ZBX0002")))
if len(kinds) < 20 or missing:
    failures.append(f"docs/generator-diagnostics.md, ZBX0002: compare with the generator's kinds {sorted(missing)}")

print(f"{len(pages)} pages, {links} links to files, {comparisons} comparisons, {len(scripts)} help scripts, {len(kinds)} kinds")
if failures:
    raise SystemExit("\n".join(failures))
