"""Refresh FFDB encounter data. Follow with verify-fights.py to include client-only areas."""
import json
from pathlib import Path
from urllib.request import Request, urlopen


def read(path):
    request = Request('https://ffdb.info/' + path, headers={'User-Agent': 'FourFoldAccountManager/1.1'})
    with urlopen(request, timeout=30) as response:
        return response.read().decode('utf-8-sig')


def encounters(area):
    rows = area['encounters']
    if area['id'] in ('bellroot_arena', 'fatal_fortress'):
        # The arena detail pages override the catalog's floor grouping and order.
        source = read(area['id'].replace('_', '-') + '-reference.mjs')
        reference = [json.loads(line.strip().rstrip(',')) for line in source.splitlines()
                     if line.strip().startswith('["')]
        by_id = {row['id']: row for row in rows}
        if len(reference) != len(rows) or set(by_id) != {row[0] for row in reference}:
            raise ValueError('Unexpected arena reference for ' + area['id'])
        rows = [dict(by_id[key], floor=floor) for key, floor, *_ in reference]
    for row in rows:
        projections = {(p['players'], p['multiplier']): p['xp'] for p in row['projections']}
        xp = [projections[i, 1] for i in range(1, 6)]
        if not all(value > 0 and projections[i, 2] == 2 * value for i, value in enumerate(xp, 1)):
            raise ValueError('Unexpected event bonus for ' + row['id'])
        yield dict(Id=row['id'], Floor=row['floor'] or 1, XpByPartySize=xp)


def main():
    areas = []
    for area in json.loads(read('data/catalog.json'))['dungeons']:
        fights = list(encounters(area))
        if not fights or len(fights) != area['battles'] or sum(f['XpByPartySize'][0] for f in fights) != area['xp']:
            raise ValueError('Unexpected encounter totals for ' + area['id'])
        areas.append(dict(Id=area['id'], Name=area['name'], IsArena=area['kind'] == 'arena', Encounters=fights))
    areas.sort(key=lambda area: (not area['IsArena'], area['Name']))
    target = Path(__file__).resolve().parents[1] / 'src/FourFoldAccountManager.Core/Calculation/Fights.json'
    target.write_text('[\n' + ',\n'.join(json.dumps(a, separators=(',', ':')) for a in areas) + '\n]\n',
                      encoding='utf-8', newline='\n')


if __name__ == '__main__':
    main()
