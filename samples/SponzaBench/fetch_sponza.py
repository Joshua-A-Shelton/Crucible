#!/usr/bin/env python3
"""Fetches Sponza for the benchmark: Khronos's glTF of Crytek's building,
71 files and 53 MB, into Project/Assets/Sponza, which git ignores. Its
licence (Crytek's, see README.md) is why it isn't in the repository.

Each file is checked against a list of what it should be, and one that's
already here and right isn't fetched again. Beside each goes its .crmeta,
the same on every machine, so the scene finds the model.

Standard library only. Needs the internet, the first time.
"""

import concurrent.futures
import hashlib
import json
import pathlib
import sys
import urllib.request

HERE = pathlib.Path(__file__).resolve().parent
INTO = HERE / "Project" / "Assets" / "Sponza"
COMMIT = "5bad5aaa0bbb5d0f9cdc934e626f27d0df1e79b8"
FROM = f"https://raw.githubusercontent.com/KhronosGroup/glTF-Sample-Assets/{COMMIT}/Models/Sponza/glTF/"
SUMS = HERE / "sponza.sha256"
ID = "5b0a2a00-0193-4000-8000-0000000000"  # and two hex digits; make_sponza.py's too


def fetch(name, wanted):
    path = INTO / name
    if path.exists() and (wanted is None or hashlib.sha256(path.read_bytes()).hexdigest() == wanted):
        return hashlib.sha256(path.read_bytes()).hexdigest()
    with urllib.request.urlopen(FROM + name, timeout=60) as reply:
        data = reply.read()
    found = hashlib.sha256(data).hexdigest()
    if wanted is not None and found != wanted:
        raise SystemExit(f"fetch_sponza: {name} isn't the file expected ({found})")
    path.write_bytes(data)
    return found


def usages(gltf):
    """What each image is for, by the materials using it."""
    found = {}
    for material in gltf["materials"]:
        pbr = material.get("pbrMetallicRoughness", {})
        for slot, usage in ((pbr.get("baseColorTexture"), "Color"), (pbr.get("metallicRoughnessTexture"), "Data"),
                            (material.get("normalTexture"), "NormalMap"), (material.get("occlusionTexture"), "Data"),
                            (material.get("emissiveTexture"), "Color")):
            if slot:
                image = gltf["images"][gltf["textures"][slot["index"]]["source"]]["uri"]
                cutoff = material.get("alphaCutoff", 0.5) if usage == "Color" and material.get("alphaMode") == "MASK" else None
                found[image] = (usage, cutoff)
    return found


def main():
    sums = {}
    if SUMS.exists():
        sums = dict(reversed(line.split("  ", 1)) for line in SUMS.read_text().splitlines())
    INTO.mkdir(parents=True, exist_ok=True)
    found = {"Sponza.gltf": fetch("Sponza.gltf", sums.get("Sponza.gltf"))}
    gltf = json.loads((INTO / "Sponza.gltf").read_text())
    names = sorted(entry["uri"] for entry in gltf["buffers"] + gltf["images"])
    if any("/" in name or "\\" in name or ".." in name for name in names):
        raise SystemExit("fetch_sponza: the glTF names files outside its folder")
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        found.update(zip(names, pool.map(lambda name: fetch(name, sums.get(name)), names)))
    if "write-sums" in sys.argv[1:]:
        SUMS.write_text("".join(f"{value}  {name}\n" for name, value in sorted(found.items())), newline="\n")

    def meta(name, number, importer, settings=None):
        (INTO / f"{name}.crmeta").write_text(json.dumps(
            {"Guid": f"{ID}{number:02x}", "Importer": importer, **({"Settings": settings} if settings else {})},
            indent=2) + "\n", newline="\n")
    meta("Sponza.gltf", 0x10, "Mesh", {"Shading": "Pbr"})
    uses = usages(gltf)
    for i, name in enumerate(names):
        if name.endswith(".bin"):
            meta(name, 0x11 + i, "")
            continue
        usage, cutoff = uses.get(name, ("Color", None))
        settings = {} if usage == "Color" else {"Usage": usage}
        if cutoff is not None:
            settings = {"PreserveAlphaCoverage": True, "AlphaCutoff": cutoff}
        meta(name, 0x11 + i, "Texture", settings)
    print(f"fetch_sponza: {len(found)} files, {sum((INTO / name).stat().st_size for name in found) / 1e6:.0f} MB, "
          f"in {INTO.relative_to(HERE)}")


if __name__ == "__main__":
    main()
