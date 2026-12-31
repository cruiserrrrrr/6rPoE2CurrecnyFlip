#!/usr/bin/env python3
"""Remove superseded build artifacts or releases; dry-run unless --apply is set."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import time


def api(repository, endpoint, method="GET", paginate=False):
    command = [os.environ.get("SIXRFLIP_GH", "gh"), "api", f"repos/{repository}/{endpoint}"]
    if paginate:
        command += ["--paginate", "--slurp"]
    if method != "GET":
        command += ["--method", method]
    result = subprocess.check_output(command, text=True)
    return json.loads(result) if result.strip() else None


def pages(repository, endpoint, key=None):
    return [item for page in api(repository, endpoint, paginate=True)
            for item in (page[key] if key else page)]


def artifact_plan(artifacts, runs):
    known = {run["id"]: run for run in runs}
    workflows = {}
    for run in runs:
        path = run.get("path", "").split("@")[0]
        if path not in (".github/workflows/build.yml", ".github/workflows/pages.yml"):
            continue
        workflows.setdefault(run["workflow_id"], []).append(run)
    keep = set()
    eligible = set()
    for group in workflows.values():
        eligible.update(run["id"] for run in group)
        completed = [run for run in group if run["status"] == "completed"]
        successful = [run for run in completed if run["conclusion"] == "success"
                      and (run["head_branch"] == "main" or run["head_branch"].startswith("v"))]
        # Keep the latest diagnostics even when a new build fails, plus the last good build.
        for candidates in (completed, successful):
            if candidates:
                keep.add(max(candidates, key=lambda run: (run["created_at"], run["id"]))["id"])
    return [artifact for artifact in artifacts if not artifact["expired"]
            and artifact.get("workflow_run", {}).get("id") in eligible - keep
            and known[artifact["workflow_run"]["id"]]["status"] == "completed"]


def release_plan(releases):
    versions = []
    for release in releases:
        match = re.fullmatch(r"v(\d+)\.(\d+)\.(\d+)", release["tag_name"])
        if match and not release["draft"]:
            versions.append((tuple(map(int, match.groups())), release))
    if not versions:
        return []
    version, latest = max(versions, key=lambda entry: entry[0])
    assets = {asset["name"] for asset in latest["assets"]
              if asset.get("state") == "uploaded" and asset["size"] > 0}
    required = {f"6rFlip-{latest['tag_name'][1:]}-win-x64.zip", "SHA256SUMS.txt"}
    if not required <= assets:
        raise ValueError("Latest release is incomplete; older releases will be preserved")
    return [release for previous, release in versions if previous < version]


def download_counts(releases, previous=None):
    counts = dict(previous or {})
    for release in releases:
        if not release["draft"]:
            for asset in release["assets"]:
                if asset["name"].endswith(".zip"):
                    key = str(asset["id"])
                    counts[key] = max(counts.get(key, 0), asset["download_count"])
    return counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("repository")
    parser.add_argument("kind", choices=("artifacts", "releases"))
    parser.add_argument("--apply", action="store_true")
    parser.add_argument("--download-counts", type=Path)
    args = parser.parse_args()
    if args.kind == "artifacts":
        candidates = artifact_plan(
            pages(args.repository, "actions/artifacts?per_page=100", "artifacts"),
            pages(args.repository, "actions/runs?per_page=100", "workflow_runs"))
        endpoint = "actions/artifacts"
    else:
        candidates = release_plan(pages(args.repository, "releases?per_page=100"))
        if candidates:
            if not args.download_counts:
                parser.error("Save download counts before removing releases")
            ledger = json.loads(args.download_counts.read_text())
            if ledger["repository"] != args.repository:
                parser.error("Download counts belong to another repository")
            for release in candidates:
                for asset in release["assets"]:
                    if asset["name"].endswith(".zip") and ledger["assets"].get(str(asset["id"]), -1) < asset["download_count"]:
                        parser.error("Download counts changed; refresh the ledger before cleanup")
        endpoint = "releases"
    print(json.dumps({"kind": args.kind, "delete": len(candidates), "apply": args.apply,
                      "bytes": sum(item.get("size_in_bytes", 0) for item in candidates)}), flush=True)
    for index, item in enumerate(candidates, 1):
        if args.apply:
            api(args.repository, f"{endpoint}/{item['id']}", method="DELETE")
            time.sleep(1)
        if index % 50 == 0 or index == len(candidates):
            print(f"{index}/{len(candidates)}", flush=True)


if __name__ == "__main__":
    main()
