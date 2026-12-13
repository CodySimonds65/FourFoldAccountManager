"""Audit FFDB's snapshot against a supplied Fourfold Windows build and add Bleakwoods.
Run after import-fights.py with UnityPy installed. Only encounter facts are retained.
"""
import json
import re
import struct
import sys
from pathlib import Path
from zipfile import ZipFile

import UnityPy


def integer(raw, offset):
    return struct.unpack_from('<i', raw, offset)[0]


def single(value):
    return struct.unpack('<f', struct.pack('<f', value))[0]


def read_rewards(path):
    with ZipFile(path) as client:
        asset = next(name for name in client.namelist() if name.endswith('_Data/sharedassets1.assets'))
        objects = UnityPy.load(client.read(asset)).objects
    records = {o.path_id: o.get_raw_data() for o in objects if o.type.name == 'MonoBehaviour'}
    # Script references in this build. Fail closed if a new build changes the layout.
    xp = {i: integer(raw, -8) for i, raw in records.items() if integer(raw, 20) == 2594}
    rewards = {}
    for raw in records.values():
        if integer(raw, 20) not in (856, 1354):
            continue
        ids = re.findall(rb'[a-z0-9_]+_battle_\d+', raw)
        if not ids or len(set(ids)) != 1:
            raise ValueError('Unexpected battle portal')
        key = ids[0].decode()
        refs = [offset for offset in range(96, len(raw) - 3, 4) if integer(raw, offset) in xp]
        if (key in rewards or not 1 <= len(refs) <= 6 or integer(raw, refs[0] - 8) != len(refs)
                or refs != list(range(refs[0], refs[0] + 12 * len(refs), 12))):
            raise ValueError('Unexpected enemy list for ' + key)
        total = sum(xp[integer(raw, offset)] for offset in refs)
        if total <= 0:
            raise ValueError('Missing reward for ' + key)
        # Match the game's float multiplication followed by FloorToInt.
        rewards[key] = [max(1, int(single(total * single(p / 100)))) for p in (100, 80, 70, 63, 59)]
    return rewards


def main():
    target = Path(__file__).resolve().parents[1] / 'src/FourFoldAccountManager.Core/Calculation/Fights.json'
    areas = json.loads(target.read_text(encoding='utf8'))
    rewards = read_rewards(sys.argv[1])
    for area in areas:
        for row in area['Encounters']:
            if rewards.pop(row['Id'], None) != row['XpByPartySize']:
                raise ValueError('Check changed fight ' + row['Id'])
    new = {}
    for key, values in sorted(rewards.items()):
        match = re.fullmatch(r'bleakwoods_(?:arena_p(\d+)|([a-i]\d))_battle_\d+', key)
        if not match:
            raise ValueError('Check new area for ' + key)
        room, tile = match.groups()
        arena = room is not None
        area_id = 'bleakwoods_arena' if arena else f'bleakwoods_{tile}_dungeon_01'
        name = 'Bleakwoods Arena' if arena else f'Bleakwoods {tile.upper()} Dungeon'
        area = new.setdefault(area_id, dict(Id=area_id, Name=name, IsArena=arena, Encounters=[]))
        # Seven rooms per floor, in numeric order.
        floor = (int(room) - 1) // 7 + 1 if arena else 1
        area['Encounters'].append(dict(Id=key, Floor=floor, XpByPartySize=values))
    for area in new.values():
        area['Encounters'].sort(key=lambda row: tuple(map(int, re.findall(r'\d+', row['Id']))))
    areas.extend(new.values())
    areas.sort(key=lambda area: (not area['IsArena'], area['Name']))
    if len({a['Id'] for a in areas}) != len(areas):
        raise ValueError('Partial area update')
    print(len(areas), 'areas,', sum(len(a['Encounters']) for a in areas), 'playable encounters')
    target.write_text('[\n' + ',\n'.join(json.dumps(a, separators=(',', ':')) for a in areas) + '\n]\n',
                      encoding='utf-8', newline='\n')


if __name__ == '__main__':
    main()
