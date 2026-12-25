"""Verify the documented payload and measurements against the built CLI."""
import json
from pathlib import Path
import re
import subprocess

root = Path(__file__).resolve().parents[2]
cli = root / "src/Memory.Cli/bin/Release/net11.0/memory.dll"
guide = (root / "docs/EVIDENCE.md").read_text(encoding="utf-8")
blocks = [json.loads(body) for body in re.findall(r"```json\n(.*?)\n```", guide, re.S)]
example, = [item for item in blocks if "items" in item]
args = ["dotnet", str(cli), "demo"]
wire = subprocess.check_output([*args, "--json"], cwd=root)
if json.loads(wire) != example or len(wire) > 320:
    raise SystemExit("The documented JSON or byte budget differs from the CLI demo.")

rows = subprocess.check_output([*args, "--compare"], cwd=root, text=True).splitlines()[2:]
if len(rows) != 3:
    raise SystemExit("Expected three comparison budgets.")
for row in rows:
    budget, prefix, focused, gains, losses, missed = row.split()
    if f"| {budget} B | {prefix} | {focused} | {gains} | {losses} | {missed} |" not in guide:
        raise SystemExit(f"Comparison at {budget} bytes is out of date.")

links = 0
for path in [*root.glob("*.md"), *(root / "docs").glob("*.md")]:
    text = path.read_text(encoding="utf-8")
    for body in re.findall(r"```json\n(.*?)\n```", text, re.S):
        json.loads(body)
    for target in re.findall(r"\]\(([^)]+)\)", text):
        if target.startswith(("https://", "http://", "mailto:")):
            continue
        name, _, fragment = target.partition("#")
        linked = (path.parent / name).resolve() if name else path
        if not linked.is_relative_to(root) or not linked.exists():
            raise SystemExit(f"Missing link in {path.name}: {target}")
        if fragment and linked.suffix == ".md":
            headings = re.findall(r"^#+ (.+)$", linked.read_text(encoding="utf-8"), re.M)
            ids = [re.sub(r"[^\w -]", "", h.lower()).replace(" ", "-") for h in headings]
            if fragment not in ids:
                raise SystemExit(f"Missing heading in {path.name}: {target}")
        links += 1
print(f"Verified the {len(wire)}-byte demo, three comparisons, JSON examples and {links} local links.")
