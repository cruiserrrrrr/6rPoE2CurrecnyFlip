"""Refresh offline OCR spelling vocabulary; never import prices or gold tariffs."""
import argparse
import json
import time
import urllib.parse
import urllib.request
from datetime import datetime, timezone
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("--league", required=True)
args = parser.parse_args()
categories = ["Currency", "Fragments", "Essences", "Runes", "SoulCores", "Idols",
              "Ritual", "Abyss", "Expedition", "Delirium", "Breach", "Verisium"]
names, sources = set(), []
for category in categories:
    url = "https://poe.ninja/poe2/api/economy/exchange/current/overview?" + urllib.parse.urlencode(
        {"league": args.league, "type": category})
    request = urllib.request.Request(url, headers={"User-Agent": "6rFlip currency-name catalog"})
    with urllib.request.urlopen(request, timeout=30) as response:
        payload = json.load(response)
    entries = payload.get("items", [])
    if not entries:
        raise RuntimeError("Empty currency category: " + category)
    names.update(item["name"] for item in entries)
    sources.append(url)
    print(category, len(entries), flush=True)
    time.sleep(5)

target = Path(__file__).resolve().parents[1] / "src/Exchange.Infrastructure/Data/currency-names.json"
target.parent.mkdir(parents=True, exist_ok=True)
target.write_text(json.dumps({"retrievedAt": datetime.now(timezone.utc).isoformat(),
    "sources": sources, "names": sorted(names)}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print("Saved", len(names), "names")
