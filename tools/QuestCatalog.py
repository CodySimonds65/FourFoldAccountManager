"""Run python tools/QuestCatalog.py to refresh the offline guide from https://ffdb.info/.
The published .mjs data files contain JSON literals. Never execute remote code.
"""
import json
from pathlib import Path
from urllib.request import Request, urlopen


def load(path):
    request = Request("https://ffdb.info/" + path, headers={"User-Agent": "FourFoldAccountManager/1.1 QuestCatalog"})
    with urlopen(request, timeout=30) as response:
        text = response.read().decode("utf-8")
    if path.endswith(".mjs"):
        text = text.split(" = ", 1)[1].strip().removesuffix(";")
    return json.loads(text)


def point(tile, x, y):
    x, y = x / tile["width"], y / tile["height"]
    if not (0 <= x <= 1 and 0 <= y <= 1):
        raise ValueError("Point outside map")
    return dict(X=round(x, 6), Y=round(y, 6))


def portals(tile, sprite):
    # FFDB renders the portal sprites with an SVG matrix. Take the transformed
    # center of a real tile, including when a gate spans several tiles.
    groups = {}
    for p in tile["portals"]:
        a, b, c, d, tx, ty = p["transform"]
        x = tx + (a * sprite["width"] + c * sprite["height"]) / 2
        y = ty + (b * sprite["width"] + d * sprite["height"]) / 2
        key = p["kind"], p["targetId"]
        groups.setdefault(key, []).append(point(tile, x, y))
    for (kind, target), positions in groups.items():
        yield dict(Target=target, Dungeon=kind == "dungeon", Position=positions[len(positions) // 2])


def contact(quest, objective=None):
    name = objective["target"] if objective else quest["npc"]
    for scene, tile in npc_maps.items():
        for npc in tile["npcs"]:
            key = "contactQuestIds" if objective else "giverQuestIds"
            if npc["name"] == name and quest["id"] in npc[key]:
                if "dungeonId" in npc:
                    # These are entrance annotations, not the NPC's position inside.
                    return dict(Areas=[npc["dungeonId"]])
                return dict(Scene=scene, Npc=point(tile, npc["x"], npc["y"]), NpcName=name)
    if objective:
        return dict(Scene=objective["scene"], NpcName=name)
    raise ValueError(f"Unknown giver {name}")


def step(q, o):
    kind, target, count = o["kind"], o["target"], o["count"]
    if kind == 3:
        return dict(Label=o["label"], **contact(q, o))
    if kind == 1:
        area = target if target in areas else target.removesuffix("_dungeon")
        name = areas[area]["name"]
        if area.endswith("_dungeon_01") and area[:-2] + "02" not in areas:
            name = name.removesuffix(" 01")
        return dict(Label="Clear " + name, Areas=[area], Clear=True)
    if kind not in (0, 2):
        raise ValueError(f"Unsupported objective {kind}")
    battles, destinations = {}, []
    for area, record in areas.items():
        if o.get("scene") and o["scene"] != area:
            continue
        for encounter in record["encounters"]:
            n = int(target == encounter["id"]) if kind == 2 else sum(
                enemies.get(enemy) == target for enemy in encounter["enemyIds"])
            if n:
                battles[encounter["id"]] = n
                if area not in destinations:
                    destinations.append(area)
    if not battles:
        raise ValueError(f"Unknown battle or enemy {target}")
    return dict(Label=o["label"], Areas=destinations, Battles=battles, Count=count)


def guide(q):
    giver = contact(q)
    return dict(Id=q["id"], Name=q["name"], Requires=q["requires"],
                Xp=q["exp"], Silver=q["silver"], Gold=q["gold"], Unlock=q.get("unlock") or None,
                Steps=[dict(Label="Talk to " + q["npc"], **giver),
                       *(step(q, o) for o in q["objectives"]),
                       dict(Label="Return to " + q["npc"], **giver)])


catalog = load("data/catalog.json")
portal_data = load("map-portals-data.mjs")
npc_maps = load("map-quest-npcs-data.mjs")["maps"]
for scene, tile in load("map-dungeon-quest-npcs-data.mjs")["maps"].items():
    npc_maps.setdefault(scene, {"npcs": []})["npcs"].extend(tile["npcs"])
areas = {d["id"]: d for d in catalog["dungeons"]}
enemies = {e["id"]: e["name"] for e in catalog["enemies"]}
maps = {m["id"]: dict(Name=m["name"], Portals=list(portals(
    portal_data["maps"][m["id"]], portal_data["sprite"]))) for m in catalog["maps"]}
guides = [guide(q) for q in catalog["quests"]]
output = Path(__file__).resolve().parents[1] / "src/FourFoldAccountManager.Core/Quests/QuestCatalog.json"
output.parent.mkdir(parents=True, exist_ok=True)


# One map or quest per line to keep future updates easy to review.
def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"))


output.write_text('{"Maps":{\n' + ",\n".join(compact(k) + ":" + compact(v) for k, v in maps.items())
                  + '\n},"Quests":[\n' + ",\n".join(map(compact, guides)) + "\n]}\n", encoding="utf-8", newline="\n")
print(f"{len(guides)} quests, {len(maps)} maps")
