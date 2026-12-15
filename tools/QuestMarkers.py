"""Refresh the quest overlay from a local Windows client. Only scene coordinates are saved.

uv run --with UnityPy==1.25.4 python tools/QuestMarkers.py "Fourfold Online.zip"
"""
import json
import math
import re
import struct
import sys
from collections import defaultdict
from functools import lru_cache
from pathlib import Path
from zipfile import ZipFile

import UnityPy


def point(x, y):
    # Map cameras are centered at the origin with a 7.2 half-height and a 16:9 viewport.
    return dict(X=round(.5 + x / 25.6, 6), Y=round(.5 - y / 14.4, 6))


def area(path):
    return abs(sum(a.x * b.y - a.y * b.x for a, b in zip(path, path[1:] + path[:1])))


def read_scene(level, sprites, contacts):
    objects = UnityPy.load(level).objects
    names, transforms, renderers, destinations = {}, {}, {}, {}
    for obj in objects:
        kind = obj.type.name
        if kind == "GameObject":
            names[obj.path_id] = obj.read().m_Name
        elif kind == "Transform":
            transforms[obj.path_id] = obj.read()
        elif kind == "Camera" and not math.isclose(obj.read().orthographic_size, 7.2, abs_tol=.001):
            raise ValueError("Unexpected map camera")
        elif kind == "SpriteRenderer":
            renderer = obj.read()
            renderers[renderer.m_GameObject.path_id] = renderer
        elif kind == "MonoBehaviour":
            # Unity 6000.3 serialized portal destination. Object names can disagree with the exit.
            data = obj.get_raw_data()
            if len(data) < 40:
                continue
            size = struct.unpack_from("<I", data, 36)[0]
            target = data[40:40 + size]
            if 0 < size < 80 and len(target) == size and re.fullmatch(b"[a-z0-9_]+", target):
                destinations[struct.unpack_from("<q", data, 4)[0]] = target.decode()

    def world(node, x=0, y=0):
        while node:
            if abs(node.m_LocalRotation.w) < .99999:
                raise ValueError("Rotated map object")
            x = node.m_LocalPosition.x + x * node.m_LocalScale.x
            y = node.m_LocalPosition.y + y * node.m_LocalScale.y
            node = transforms.get(node.m_Father.path_id)
        return point(x, y)

    exits, npcs = defaultdict(list), {}
    for node in transforms.values():
        parent = transforms.get(node.m_Father.path_id)
        if not parent:
            continue
        name = names[node.m_GameObject.path_id]
        owner = names[parent.m_GameObject.path_id]
        if name == "visual_01":
            gate = transforms[parent.m_Father.path_id]
            if target := destinations.get(gate.m_GameObject.path_id):
                exits[target].append(world(node))
        elif name == "visual" and owner in contacts:
            renderer = renderers[node.m_GameObject.path_id]
            ref = renderer.m_Sprite
            asset = ref.assetsfile.externals[ref.file_id - 1].path
            sprite = sprites(asset)[ref.path_id]
            # Use the exterior polygon. Smaller paths are usually holes or detached details.
            outline = [world(node, -v.x if renderer.m_FlipX else v.x, -v.y if renderer.m_FlipY else v.y)
                       for v in max(sprite.m_PhysicsShape, key=area)]
            npcs[owner] = dict(Position=world(node), Outline=outline)
    return exits, npcs


def client_rules(client, base, catalog, levels):
    assets = UnityPy.load(client.read(base + "resources.assets"))
    source = next(o.read() for o in assets.objects if o.type.name == "TextAsset" and o.read().m_Name == "FourfoldQuests")
    data = json.loads(source.m_Script)
    known = {q["Id"] for q in catalog["Quests"]}
    extra = []
    for q in data["quests"]:
        if q["id"] in known:
            continue
        npc = q["npc"]
        scene = q.get("npcScene") or {"Charon": "bleakwoods_i1"}[npc]
        contact = dict(Scene=scene, NpcName=npc)
        steps = [dict(Label="Talk to " + npc, **contact)]
        for objective in q["objectives"]:
            target = objective["target"]
            if objective["kind"] == 1:
                steps.append(dict(Label=objective["label"], Areas=[target.removesuffix("_dungeon")], Clear=True))
            elif objective["kind"] == 3:
                steps.append(dict(Label=objective["label"], Scene=objective["scene"], NpcName=target))
            else:
                raise ValueError(f"Unmapped objective in {q['id']}")
        steps.append(dict(Label="Return to " + npc, **contact))
        extra.append(dict(Id=q["id"], Name=q["title"], Requires=q.get("requires", []), Steps=steps,
                          Gold=q.get("gold", 0), Silver=q.get("silver", 0), Xp=q.get("exp", 0)))
    catalog["Quests"].extend(extra)
    rules = []
    for gate in data["gates"]:
        choices = [gate["quest"]] if "quest" in gate else gate["anyQuest"]
        rule = dict(Target=gate["destination"], AnyOf=choices)
        if "source" in gate:
            rule["Source"] = gate["source"]
        if gate.get("requireScene") and gate["destination"] not in levels:
            rule["MissingScene"] = True
        rules.append(rule)
    return dict(Quests=extra, Gates=rules)


def calibrate(client, catalog):
    base = next(n[:-len("globalgamemanagers")] for n in client.namelist() if n.endswith("_Data/globalgamemanagers"))
    settings = UnityPy.load(client.read(base + "globalgamemanagers"))
    scenes = next(o.read().scenes for o in settings.objects if o.type.name == "BuildSettings")
    levels = {Path(path).stem.lower(): i for i, path in enumerate(scenes)}
    rules = client_rules(client, base, catalog, levels)

    @lru_cache(6)
    def sprites(asset):
        return {o.path_id: o.read() for o in UnityPy.load(client.read(base + asset)).objects
                if o.type.name == "Sprite"}

    contacts = defaultdict(set)
    for quest in catalog["Quests"]:
        for step in quest["Steps"]:
            if step.get("NpcName"):
                contacts[step["Scene"]].add(step["NpcName"])

    maps = catalog["Maps"]
    outdoor = set(maps) | {s for s in levels if re.fullmatch("bleakwoods_([a-i][1-4]|arena)", s)}
    markers = {}
    for scene in sorted(outdoor):
        exits, npcs = read_scene(client.read(base + "level" + str(levels[scene])), sprites, contacts[scene])
        if contacts[scene] != set(npcs):
            raise ValueError(f"Missing contacts in {scene}: {contacts[scene] - set(npcs)}")
        known = {gate["Target"]: gate["Position"] for gate in maps.get(scene, {}).get("Portals", [])}
        portals = []
        for target, tiles in sorted(exits.items()):
            dungeon = scene.startswith("bleakwoods_") and (target == scene or "_dungeon_" in target)
            if not dungeon and (target not in outdoor or (target not in known and "bleakwoods_" not in (scene + target))):
                continue
            tiles.sort(key=lambda tile: tile["Y"])
            center = tiles[len(tiles) // 2]
            if len(tiles) == 1 and known.get(target) == center:
                continue
            portals.append(dict(Target=target, Dungeon=dungeon, Position=center, Tiles=tiles))
        if npcs or portals:
            markers[scene] = dict(Npcs=npcs, Portals=portals)
    return markers, rules


if __name__ == "__main__":
    folder = Path(__file__).resolve().parents[1] / "src/FourFoldAccountManager.Core/Quests"
    with ZipFile(sys.argv[1]) as archive:
        data, rules = calibrate(archive, json.loads((folder / "QuestCatalog.json").read_text(encoding="utf8")))
    (folder / "QuestUnlocks.json").write_text(json.dumps(rules, indent=2, ensure_ascii=False) + "\n",
                                             encoding="utf8", newline="\n")
    rows = [json.dumps(k) + ":" + json.dumps(v, ensure_ascii=False, separators=(",", ":")) for k, v in data.items()]
    (folder / "QuestMarkers.json").write_text("{\n" + ",\n".join(rows) + "\n}\n", encoding="utf8", newline="\n")
    print(sum(len(row["Npcs"]) for row in data.values()), "NPC outlines across", len(data), "calibrated maps")
