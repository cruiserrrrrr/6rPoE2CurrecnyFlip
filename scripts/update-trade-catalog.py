"""Refresh the English catalog used by the item checker (no account/session data)."""
import gzip
import json
import urllib.request
from pathlib import Path

catalog = {}
for name in ("stats", "items", "filters", "leagues"):
    request = urllib.request.Request(
        "https://www.pathofexile.com/api/trade2/data/" + name,
        headers={"User-Agent": "6rFlip (https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip)", "Accept": "application/json"},
    )
    with urllib.request.urlopen(request, timeout=30) as response:
        content = response.read(12_000_001)
    if len(content) > 12_000_000:
        raise ValueError("Catalog response too large")
    data = json.loads(content)
    if not isinstance(data.get("result"), list) or not data["result"]:
        raise ValueError("Invalid catalog: " + name)
    catalog[name] = data["result"]
target = Path(__file__).resolve().parents[1] / "src/Exchange.Infrastructure/Data/trade-catalog.json.gz"
target.write_bytes(gzip.compress(json.dumps(catalog, ensure_ascii=False, separators=(",", ":")).encode(), mtime=0))
print(f"Saved {target.name}: {target.stat().st_size} bytes")
