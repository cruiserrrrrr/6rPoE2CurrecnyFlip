#!/usr/bin/env python3
"""Render README badges from release ZIP download counts."""
import json
from pathlib import Path
import sys
from github_maintenance import download_counts, pages

repository, output = sys.argv[1:]
folder = Path(output)
folder.mkdir(parents=True, exist_ok=True)
ledger_path = folder / "download-counts.json"
ledger = json.loads(ledger_path.read_text()) if ledger_path.exists() else {"repository": repository, "assets": {}}
if ledger["repository"] != repository:
    raise ValueError("Download counts belong to another repository")
ledger["assets"] = download_counts(pages(repository, "releases?per_page=100"), ledger["assets"])
ledger_path.write_text(json.dumps(ledger, indent=2, sort_keys=True) + "\n")
total = sum(ledger["assets"].values())
for name, label, label_width in (("downloads.svg", "downloads", 76), ("downloads-ru.svg", "скачиваний", 85)):
    value = f"{total:,}".replace(",", " ")
    value_width = max(34, 16 + 7 * len(value))
    width = label_width + value_width
    svg = f'''<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="24" role="img" aria-label="{label}: {total}">
  <title>{label}: {total}</title>
  <clipPath id="round"><rect width="{width}" height="24" rx="5"/></clipPath>
  <g clip-path="url(#round)">
    <rect width="{width}" height="24" fill="#1e293b"/>
    <rect x="{label_width}" width="{value_width}" height="24" fill="#10b981"/>
  </g>
  <g font-family="Verdana,Arial,sans-serif" font-size="11" text-anchor="middle">
    <text x="{label_width / 2}" y="16" fill="#f1f5f9">{label}</text>
    <text x="{label_width + value_width / 2}" y="16" fill="#0a0e1a">{value}</text>
  </g>
</svg>
'''
    (folder / name).write_text(svg, encoding="utf-8")
print(json.dumps({"zipDownloads": total}))
