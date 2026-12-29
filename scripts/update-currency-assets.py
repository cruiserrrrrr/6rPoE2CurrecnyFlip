#!/usr/bin/env python3
"""Refresh the offline exchange identity/icon catalog from public item data."""
import concurrent.futures
import hashlib
import io
from PIL import Image
import json
from pathlib import Path
import time
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
BASES = 'https://repoe-fork.github.io/poe2/base_items.json'
STATIC = 'https://www.pathofexile.com/api/trade2/data/static'
UA = '6rFlip/0.1.15 (https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip)'

def fetch(url):
    with urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': UA}), timeout=60) as response:
        return response.read()

def main():
    bases = json.loads(fetch(BASES))
    groups = json.loads(fetch(STATIC))['result']
    entries = [e for g in groups for e in g['entries'] if e.get('text') and e.get('image')]
    extra_sources = []
    known_names = {e['text'] for e in entries}
    for category in ('LineageSupportGems', 'SoulCores'):
        url = 'https://poe.ninja/poe2/api/economy/exchange/current/overview?league=Conquerors%20of%20Wraeclast&type=' + category
        extra_sources.append(url)
        for item in json.loads(fetch(url)).get('items', []):
            if item.get('image') and item['name'] not in known_names:
                entries.append({'text':item['name'], 'id':item['id'], 'image':item['image']})
                known_names.add(item['name'])
        time.sleep(2)
    names = {e['text'] for e in entries}
    metadata = {}
    for key, value in bases.items():
        if value.get('name') in names:
            metadata.setdefault(value['name'], []).append(key)
    folder = ROOT / 'src/Exchange.Desktop/Assets/Currency'
    folder.mkdir(parents=True, exist_ok=True)
    urls = {}
    items = []
    for entry in entries:
        url = entry['image']
        if url.startswith('/'): url = 'https://www.pathofexile.com' + url
        if not url.startswith(('https://www.pathofexile.com/', 'https://web.poecdn.com/', 'https://assets.poe.ninja/')): continue
        filename = hashlib.sha256(url.encode()).hexdigest()[:20] + '.png'
        urls[filename] = url
        items.append({'name':entry['text'], 'tradeId':entry['id'], 'metadata':sorted(metadata.get(entry['text'], [])), 'icon':filename})
    def download(item):
        filename,url = item
        target = folder / filename
        if not target.exists():
            data = fetch(url)
            if url.startswith('https://assets.poe.ninja/'):
                with Image.open(io.BytesIO(data)) as image:
                    image.convert('RGBA').save(target, 'PNG')
            else:
                if not data.startswith(b'\x89PNG\r\n\x1a\n'): raise ValueError('Not PNG: ' + url)
                target.write_bytes(data)
            time.sleep(.15)
    with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:
        list(pool.map(download, urls.items()))
    output = {'sources':[BASES, STATIC, *extra_sources], 'items':sorted(items,key=lambda i:(i['name'],i['tradeId']))}
    (ROOT / 'src/Exchange.Infrastructure/Data/currency-assets.json').write_text(json.dumps(output,ensure_ascii=False,indent=2)+'\n')
    print(f'{len(items)} currencies, {len(urls)} icons, {sum(bool(i["metadata"]) for i in items)} metadata mappings')

if __name__ == '__main__': main()
