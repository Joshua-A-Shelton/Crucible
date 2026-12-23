#!/usr/bin/env python3
"""Makes the forest benchmark's project (ADR 0183): its models, textures, and
scene, in samples/ForestBench/Project/Assets.

  Ground    a 200 m square of gentle hills, one mesh
  Oak       a trunk, boughs, and leaf cards (alpha-tested, double-sided)
  Maple     a trunk and a crown of lumpy blobs
  Pine      a trunk and stacked cones
  Bush, Rock  lumpy blobs
  Tufts     GrassShort, GrassTall, GrassDry: blades of real geometry; and
            Flower. The Foliage plugin plants them, or, to compare, the
            game code as entities (Project/Code).
  Wanderer  a figure that walks through them (Project/Code/Wanderers.cs)
  Meadow1 to 8  what the ground grows, at 1, 2, 4, and 8 tufts per m²
  Forest.crscene  sky, sun, camera, the ground, 800 trees, 300 rocks and
            bushes, and ForestModels naming the tufts and meadows.

The hills' height and the camera's path are also written in Project/Code
(Ground.cs, Flight.cs): the two must agree.

glTF's convention: right-handed, Y up, counter-clockwise front faces.
Crucible mirrors X on import, so the ground's heights are written mirrored.

Standard library only. Run it again after changing it, and commit the output.
"""

import json
import math
import pathlib
import random
import struct
import zlib

HERE = pathlib.Path(__file__).resolve().parent
ASSETS = HERE / "Project" / "Assets"
ID = "f04e5700-0183-4000-8000-0000000000"  # and two digits

SCENE = ID + "01"
NONE = "00000000-0000-0000-0000-000000000000"
MODELS = {name: ID + f"{i + 16:02x}" for i, name in enumerate(
    ["Ground", "Oak", "Maple", "Pine", "Bush", "Rock", "GrassShort", "GrassTall", "GrassDry", "Flower", "Wanderer"])}
BUFFERS = {name: ID + f"{i + 48:02x}" for i, name in enumerate(MODELS)}
TEXTURES = {"Leaves.png": ID + "50", "Blade.png": ID + "51"}
SWAY = ID + "60"  # Materials/Sway.slang, written by hand
# What sways in the wind (ADR 0183): its color, and how it's drawn.
SWAYING = {
    "Bark": {"color": [0.2, 0.13, 0.08, 1]},
    "OakLeaves": {"color": [1, 1, 1, 1], "texture": "Leaves.png", "flutter": 0.05},
    "MapleLeaves": {"color": [0.2, 0.36, 0.07, 1], "flutter": 0.03},
    "Needles": {"color": [0.06, 0.2, 0.1, 1], "flutter": 0.02},
    "BushLeaves": {"color": [0.13, 0.3, 0.08, 1], "bend": 0.02, "flutter": 0.02}}
# What the ground grows at each density, in tufts per square meter.
MEADOWS = {total: ID + f"{total + 112:02x}" for total in (1, 2, 4, 8)}
MATERIALS = {name: ID + f"{i + 97:02x}" for i, name in enumerate(SWAYING)}
SOIL = [0.16, 0.26, 0.07]
FOLIAGE = "f0119e00-0183-4000-8000-000000000001"  # the Foliage plugin's Foliage.slang
# The grass's, by it: each one's color. Far off they settle toward the soil's.
GRASS = {"ShortGrass": [0.3, 0.5, 0.13, 1], "TallGrass": [0.24, 0.44, 0.1, 1], "DryGrass": [0.55, 0.5, 0.2, 1],
         "Stem": [0.24, 0.44, 0.1, 1], "Petals": [0.85, 0.75, 0.95, 1]}
MATERIALS |= {name: ID + f"{i + 0x80:02x}" for i, name in enumerate(GRASS)}

HALF = 100.0  # the ground's half side, in meters
CELLS = 80    # and its squares along a side

TREES, ROCKS, BUSHES = 800, 120, 180


def height(x, z):
    """The hills, in Crucible's space (Ground.cs)."""
    return (2.2 * math.sin(x * 0.045) * math.cos(z * 0.038) + 1.1 * math.sin(x * 0.11 + 1.3) * math.sin(z * 0.09)
            + 0.8 * math.cos(z * 0.021 + 0.5))


def path(t):
    """Where the camera walks, t from 0 to 1 (Flight.cs)."""
    return -20 + 40 * t, 8 * math.sin(math.pi * 1.5 * t)


def facing(direction):
    """The rotation turning +Z, where a light shines, toward `direction`."""
    x, y, z = normalize(direction)
    return [c / math.sqrt(2 + 2 * z) for c in (-y, x, 0, 1 + z)]


def sub(a, b):
    return [a[i] - b[i] for i in range(3)]


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def dot(a, b):
    return sum(a[i] * b[i] for i in range(3))


def normalize(v):
    length = math.sqrt(dot(v, v)) or 1.0
    return [c / length for c in v]


class Mesh:
    """Positions, normals, UVs, and triangles wound to face outward."""

    def __init__(self):
        self.positions, self.normals, self.uvs, self.indices = [], [], [], []

    def vertex(self, p, n, uv=(0.5, 0.5)):
        self.positions.append(list(p))
        self.normals.append(list(n))
        self.uvs.append(list(uv))
        return len(self.positions) - 1

    def triangle(self, a, b, c, outward):
        pa, pb, pc = self.positions[a], self.positions[b], self.positions[c]
        if dot(cross(sub(pb, pa), sub(pc, pa)), outward) < 0:
            b, c = c, b
        self.indices += [a, b, c]

    def blob(self, center, radii, rng, lumps=0.12, rings=10, segments=16):
        """A lumpy ellipsoid with normals from its own surface."""
        waves = [(rng.uniform(2, 4), rng.uniform(2, 4), rng.uniform(0, 6.3)) for _ in range(3)]

        def at(theta, phi):
            d = [math.sin(theta) * math.cos(phi), math.cos(theta), math.sin(theta) * math.sin(phi)]
            r = 1 + lumps * sum(math.sin(a * d[0] * 2 + p) * math.cos(b * d[2] * 2 + d[1] * 2 + p)
                                for a, b, p in waves) / 2
            return [center[i] + d[i] * radii[i] * r for i in range(3)]

        base = len(self.positions)
        for r in range(rings + 1):
            theta = math.pi * r / rings
            for s in range(segments + 1):
                phi = 2 * math.pi * (s % segments) / segments
                inner = min(max(theta, 0.05), math.pi - 0.05)
                n = cross(sub(at(inner, phi + 0.02), at(inner, phi - 0.02)),
                          sub(at(inner + 0.02, phi), at(inner - 0.02, phi)))
                p = at(theta, phi)
                if dot(n, sub(p, center)) < 0:
                    n = [-c for c in n]
                self.vertex(p, normalize(n), [s / segments, r / rings])
        for r in range(rings):
            for s in range(segments):
                a = base + r * (segments + 1) + s
                b, c, d = a + segments + 1, a + segments + 2, a + 1
                for tri, skip in (((a, b, c), r == rings - 1), ((a, c, d), r == 0)):
                    if not skip:
                        middle = [sum(self.positions[i][k] for i in tri) / 3 for k in range(3)]
                        self.triangle(*tri, sub(middle, center))

    def limb(self, start, end, r0, r1, segments=8):
        """A tapering branch, open at both ends."""
        along = normalize(sub(end, start))
        side = normalize(cross(along, [0, 0, 1] if abs(along[2]) < 0.9 else [1, 0, 0]))
        other = cross(along, side)
        base = len(self.positions)
        for s in range(segments + 1):
            phi = 2 * math.pi * s / segments
            n = [side[i] * math.cos(phi) + other[i] * math.sin(phi) for i in range(3)]
            for p, r, v in ((start, r0, 1), (end, r1, 0)):
                self.vertex([p[i] + n[i] * r for i in range(3)], n, [s / segments, v])
        for s in range(segments):
            a, b, c, d = base + s * 2, base + s * 2 + 1, base + s * 2 + 3, base + s * 2 + 2
            out = [self.normals[a][i] + self.normals[c][i] for i in range(3)]
            self.triangle(a, b, c, out)
            self.triangle(a, c, d, out)

    def cone(self, y, radius, tall, segments=14):
        """An upright cone with a flat underside."""
        slope = normalize([tall, radius, 0])
        base = len(self.positions)
        for s in range(segments + 1):
            phi = 2 * math.pi * s / segments
            n = [math.cos(phi) * slope[0], slope[1], math.sin(phi) * slope[0]]
            self.vertex([math.cos(phi) * radius, y, math.sin(phi) * radius], n)
            self.vertex([0, y + tall, 0], n)
        for s in range(segments):
            phi = 2 * math.pi * (s + 0.5) / segments
            self.triangle(base + s * 2, base + s * 2 + 1, base + s * 2 + 2, [math.cos(phi), 0.3, math.sin(phi)])
        middle = self.vertex([0, y, 0], [0, -1, 0])
        ring = [self.vertex([math.cos(2 * math.pi * s / segments) * radius, y,
                             math.sin(2 * math.pi * s / segments) * radius], [0, -1, 0]) for s in range(segments)]
        for s in range(segments):
            self.triangle(middle, ring[s], ring[(s + 1) % segments], [0, -1, 0])

    def blade(self, root, yaw, tall, width, bend):
        """A blade of grass: three triangles, its material drawn from both sides. Its UVs run across it, and its normals point mostly up, as the Foliage plugin's materials want."""
        across = [math.cos(yaw), 0, math.sin(yaw)]
        lean = [-math.sin(yaw), 0, math.cos(yaw)]
        n = normalize([lean[0] * 0.35, 1, lean[2] * 0.35])
        ids = []
        for up, wide, out in ((0, 1, 0), (0.55, 0.75, 0.3)):
            for side in (-0.5, 0.5):
                ids.append(self.vertex([root[i] + across[i] * width * wide * side + lean[i] * bend * out
                                        + (tall * up if i == 1 else 0) for i in range(3)], n, [0.5 + side, 1 - up]))
        ids.append(self.vertex([root[0] + lean[0] * bend, root[1] + tall * 0.95, root[2] + lean[2] * bend], n,
                               [0.5, 0]))
        a, b, c, d, tip = ids
        for i, j, k in ((a, b, d), (a, d, c), (c, d, tip)):
            self.triangle(i, j, k, lean)


def png(width, tall, pixel, alpha=False):
    rows = b"".join(b"\x00" + b"".join(bytes(pixel(x, y)) for x in range(width)) for y in range(tall))

    def chunk(kind, data):
        return (struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF))

    header = struct.pack(">IIBBBBB", width, tall, 8, 6 if alpha else 2, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(rows, 9)) +
            chunk(b"IEND", b""))


def write(path_, data):
    path_.parent.mkdir(parents=True, exist_ok=True)
    path_.write_text(data if isinstance(data, str) else json.dumps(data, indent=2) + "\n", newline="\n")


def write_model(name, primitives, settings=None):
    """primitives: [(Mesh, material)], all one mesh, a submesh each."""
    buffer = bytearray()
    views, accessors, out, materials = [], [], [], []

    def add(data, count, kind, component, target, extra=None):
        while len(buffer) % 4:
            buffer.append(0)
        views.append({"buffer": 0, "byteOffset": len(buffer), "byteLength": len(data), "target": target})
        buffer.extend(data)
        accessors.append({"bufferView": len(views) - 1, "componentType": component, "count": count, "type": kind,
                          **(extra or {})})
        return len(accessors) - 1

    textures = []
    for mesh, material in primitives:
        count = len(mesh.positions)
        flat = lambda rows: [value for row in rows for value in row]
        lo = [min(p[c] for p in mesh.positions) for c in range(3)]
        hi = [max(p[c] for p in mesh.positions) for c in range(3)]
        # Bounds as the file's 32-bit floats hold them.
        lo, hi = (list(struct.unpack("<3f", struct.pack("<3f", *v))) for v in (lo, hi))
        attributes = {
            "POSITION": add(struct.pack(f"<{count * 3}f", *flat(mesh.positions)), count, "VEC3", 5126, 34962,
                            {"min": lo, "max": hi}),
            "NORMAL": add(struct.pack(f"<{count * 3}f", *flat(mesh.normals)), count, "VEC3", 5126, 34962),
            "TEXCOORD_0": add(struct.pack(f"<{count * 2}f", *flat(mesh.uvs)), count, "VEC2", 5126, 34962)}
        index = add(struct.pack(f"<{len(mesh.indices)}H", *mesh.indices), len(mesh.indices), "SCALAR", 5123, 34963)
        material = dict(material)
        texture = material.pop("texture", None)
        if texture:
            if texture not in textures:
                textures.append(texture)
            material["pbrMetallicRoughness"] = {**material["pbrMetallicRoughness"],
                                                "baseColorTexture": {"index": textures.index(texture)}}
        materials.append(material)
        out.append({"attributes": attributes, "indices": index, "material": len(materials) - 1})
    gltf = {"asset": {"version": "2.0", "generator": "Crucible make_forest.py (ADR 0183)"}, "scene": 0,
            "scenes": [{"nodes": [0]}], "nodes": [{"name": name, "mesh": 0}],
            "meshes": [{"name": name, "primitives": out}], "materials": materials,
            "buffers": [{"uri": f"{name}.bin", "byteLength": len(buffer)}], "bufferViews": views,
            "accessors": accessors}
    if textures:
        gltf["textures"] = [{"source": i} for i in range(len(textures))]
        gltf["images"] = [{"uri": f"../Textures/{texture}"} for texture in textures]
    models = ASSETS / "Models"
    write(models / f"{name}.gltf", gltf)
    (models / f"{name}.bin").write_bytes(bytes(buffer))
    # The ones that sway, in place of the glTF's own.
    remapped = [MATERIALS.get(m["name"], NONE) for m in materials]
    if any(id_ != NONE for id_ in remapped):
        settings = {**(settings or {}), "Materials": remapped}
    write(models / f"{name}.gltf.crmeta", {"Guid": MODELS[name], "Importer": "Mesh",
                                           **({"Settings": settings} if settings else {})})
    write(models / f"{name}.bin.crmeta", {"Guid": BUFFERS[name], "Importer": ""})
    print(f"{name}: {sum(len(m.indices) for m, _ in primitives) // 3} triangles")


def material(name, color, texture=None, masked=False):
    m = {"name": name, "pbrMetallicRoughness": {"baseColorFactor": [*color, 1], "metallicFactor": 0.0,
                                                 "roughnessFactor": 0.85}}
    if texture:
        m["texture"] = texture
    if masked:
        m.update(alphaMode="MASK", alphaCutoff=0.5, doubleSided=True)
    return m


def ground():
    mesh = Mesh()
    step = 2 * HALF / CELLS
    for j in range(CELLS + 1):
        for i in range(CELLS + 1):
            x, z = -HALF + i * step, -HALF + j * step
            e = 0.05
            # Mirrored: this vertex lands at -x in Crucible.
            slope = [-(height(-x - e, z) - height(-x + e, z)) / (2 * e), 1,
                     -(height(-x, z + e) - height(-x, z - e)) / (2 * e)]
            mesh.vertex([x, height(-x, z), z], normalize(slope), [i, j])
    for j in range(CELLS):
        for i in range(CELLS):
            a = j * (CELLS + 1) + i
            b, c, d = a + 1, a + CELLS + 2, a + CELLS + 1
            # The diagonal Ground.cs splits its squares along, mirrored.
            mesh.triangle(b, d, a, [0, 1, 0])
            mesh.triangle(b, d, c, [0, 1, 0])
    return mesh


def tuft(rng, blades, tall, width, spread):
    mesh = Mesh()
    for _ in range(blades):
        angle, far = rng.uniform(0, 2 * math.pi), spread * math.sqrt(rng.random())
        size = tall * rng.uniform(0.65, 1.0)
        mesh.blade([math.cos(angle) * far, 0, math.sin(angle) * far], rng.uniform(0, 2 * math.pi), size, width,
                   size * rng.uniform(0.2, 0.55))
    return mesh


def swaying_materials():
    folder = ASSETS / "Materials"
    write(folder / "Sway.slang.crmeta", {"Guid": SWAY, "Importer": "Shader"})
    for name, look in SWAYING.items():
        values = {key: look[key] for key in ("color", "bend", "flutter") if key in look}
        masked = {"AlphaMode": "Mask", "AlphaCutoff": 0.5, "DoubleSided": True,
                  "Textures": {"baseColor": TEXTURES[look["texture"]]}} if "texture" in look else {}
        write(folder / f"{name}.crmaterial", {"$guid": MATERIALS[name], "Shader": SWAY, "Type": "Sway",
                                              "MaxOffset": 1, **masked, "Values": values})


def grass_materials():
    for name, color in GRASS.items():
        petals = name == "Petals"
        write(ASSETS / "Materials" / f"{name}.crmaterial", {
            "$guid": MATERIALS[name], "Shader": FOLIAGE, "Type": "FoliageToon", "DoubleSided": True,
            **({} if petals else {"Textures": {"baseColor": TEXTURES["Blade.png"]}}),
            "Values": {"color": color, "farColor": [*SOIL, 0 if petals else 0.5], "farDistance": 60}})


def thin(*materials):
    """A tuft's import: distant ones have fewer, wider blades, and its slots are these of GRASS."""
    return {"LodMethod": "Thin", "Materials": [MATERIALS[name] for name in materials]}


def meadows():
    """What the ground grows, for each density the benchmark runs: the same mix the entities have."""
    for total, guid in MEADOWS.items():
        write(ASSETS / "Foliage" / f"Meadow{total}.crfoliage", {"$guid": guid, "Layers": [
            {"Name": name, "Model": MODELS[model], "Density": round(total * share, 4), "MinScale": 0.75,
             "MaxScale": 1.35}
            for name, model, share in (("Short grass", "GrassShort", 0.5), ("Tall grass", "GrassTall", 0.3),
                                       ("Dry grass", "GrassDry", 0.12), ("Flowers", "Flower", 0.08))]})


def models():
    rng = random.Random(183)
    bark = material("Bark", [0.2, 0.13, 0.08])
    write_model("Ground", [(ground(), material("Soil", SOIL))], {"GenerateLods": False})

    trunk, leaves = Mesh(), Mesh()
    trunk.limb([0, -0.3, 0], [0.1, 2.6, 0], 0.32, 0.2, 10)
    for k in range(6):
        a = 2 * math.pi * k / 6 + rng.uniform(-0.3, 0.3)
        end = [math.cos(a) * 1.7, rng.uniform(3.6, 4.8), math.sin(a) * 1.7]
        trunk.limb([0.1, 2.5, 0], end, 0.13, 0.04, 6)
        for _ in range(16):
            # Cards round each bough's end, shaded as a ball would be.
            c = [end[i] + rng.uniform(-1.1, 1.1) for i in range(3)]
            n = normalize(sub(c, [0, 3.4, 0]))
            yaw, tip, half = rng.uniform(0, 6.3), rng.uniform(-0.6, 0.6), rng.uniform(0.45, 0.7)
            u = [math.cos(yaw), 0, math.sin(yaw)]
            v = [-math.sin(yaw) * math.sin(tip), math.cos(tip), math.cos(yaw) * math.sin(tip)]
            ids = [leaves.vertex([c[i] + (u[i] * s + v[i] * t) * half for i in range(3)], n,
                                 [(s + 1) / 2, (1 - t) / 2]) for s, t in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
            leaves.triangle(ids[0], ids[1], ids[2], n)
            leaves.triangle(ids[0], ids[2], ids[3], n)
    write_model("Oak", [(trunk, bark), (leaves, material("OakLeaves", [1, 1, 1], "Leaves.png", masked=True))])

    trunk, crown = Mesh(), Mesh()
    trunk.limb([0, -0.3, 0], [0, 3.2, 0], 0.26, 0.16, 10)
    for c, r in (([0, 4.4, 0], 1.7), ([1.1, 3.7, 0.3], 1.1), ([-0.9, 3.8, 0.7], 1.2), ([0.1, 3.7, -1.1], 1.15)):
        crown.blob(c, [r, r * 0.9, r], rng, 0.15, 12, 20)
    write_model("Maple", [(trunk, bark), (crown, material("MapleLeaves", [0.2, 0.36, 0.07]))])

    trunk, crown = Mesh(), Mesh()
    trunk.limb([0, -0.3, 0], [0, 1.6, 0], 0.22, 0.18, 10)
    for k in range(6):
        crown.cone(1.1 + k * 0.95, 1.75 - k * 0.24, 1.9, 18)
    write_model("Pine", [(trunk, bark), (crown, material("Needles", [0.06, 0.2, 0.1]))])

    bush, rock = Mesh(), Mesh()
    for c, r in (([0, 0.35, 0], 0.6), ([0.5, 0.25, 0.1], 0.42), ([-0.35, 0.25, 0.35], 0.45)):
        bush.blob(c, [r, r * 0.85, r], rng, 0.2, 8, 12)
    rock.blob([0, 0.15, 0], [0.8, 0.5, 0.65], rng, 0.35, 8, 12)
    write_model("Bush", [(bush, material("BushLeaves", [0.13, 0.3, 0.08]))])
    write_model("Rock", [(rock, material("Stone", [0.32, 0.31, 0.29]))])

    # The texture darkens each blade toward its root.
    write_model("GrassShort", [(tuft(rng, 12, 0.26, 0.03, 0.22), material("ShortGrass", GRASS["ShortGrass"][:3], "Blade.png"))], thin("ShortGrass"))
    write_model("GrassTall", [(tuft(rng, 10, 0.5, 0.032, 0.2), material("TallGrass", GRASS["TallGrass"][:3], "Blade.png"))], thin("TallGrass"))
    write_model("GrassDry", [(tuft(rng, 10, 0.42, 0.026, 0.18), material("DryGrass", GRASS["DryGrass"][:3], "Blade.png"))], thin("DryGrass"))
    stem, petals = tuft(rng, 5, 0.3, 0.02, 0.06), Mesh()
    for k in range(6):
        a = 2 * math.pi * k / 6
        ids = [petals.vertex([math.cos(a + o) * r, 0.33 + y, math.sin(a + o) * r], [0, 1, 0])
               for o, r, y in ((0, 0, 0), (-0.4, 0.05, 0.02), (0, 0.075, 0.015), (0.4, 0.05, 0.02))]
        for i, j, k2 in ((0, 1, 2), (0, 2, 3)):
            petals.triangle(ids[i], ids[j], ids[k2], [0, 1, 0])
    write_model("Flower", [(stem, material("Stem", GRASS["Stem"][:3], "Blade.png")),
                           (petals, {**material("Petals", [0.85, 0.75, 0.95]), "doubleSided": True})], thin("Stem", "Petals"))

    # A figure 1.7 m tall, facing the way it walks. No random numbers from
    # `rng`: the leaves' come after.
    coat, skin = Mesh(), Mesh()
    for x in (-0.11, 0.11):
        coat.limb([x, 0, 0], [x, 0.85, 0], 0.07, 0.1, 10)
        coat.limb([x * 2.6, 0.78, 0.06], [x * 1.9, 1.36, 0], 0.045, 0.06, 8)
    coat.blob([0, 1.1, 0], [0.23, 0.38, 0.16], random.Random(1), 0, 10, 16)
    skin.blob([0, 1.57, 0], [0.12, 0.14, 0.13], random.Random(1), 0, 10, 14)
    skin.blob([0, 1.56, 0.13], [0.025, 0.03, 0.035], random.Random(1), 0, 6, 8)
    write_model("Wanderer", [(coat, material("Coat", [0.55, 0.12, 0.08])), (skin, material("Skin", [0.7, 0.45, 0.32]))])

    folder = ASSETS / "Textures"
    folder.mkdir(parents=True, exist_ok=True)
    discs = [(rng.uniform(10, 54), rng.uniform(10, 54), rng.uniform(5, 9)) for _ in range(20)]

    def leaf(x, y):
        for i, (cx, cy, r) in enumerate(discs):
            if (x - cx) ** 2 + (y - cy) ** 2 < r * r:
                shade = 0.75 + 0.25 * (i % 5) / 4
                return int(105 * shade), int(150 * shade), int(55 * shade), 255
        return 90, 130, 50, 0
    (folder / "Leaves.png").write_bytes(png(64, 64, leaf, alpha=True))
    (folder / "Blade.png").write_bytes(png(4, 32, lambda x, y: [int(255 - 150 * (y / 31) ** 1.5)] * 3))
    for texture, guid in TEXTURES.items():
        write(folder / f"{texture}.crmeta", {"Guid": guid, "Importer": "Texture"})


def scene():
    rng = random.Random(1830)
    entities = []

    def number(value):
        return round(value, 4) + 0.0

    def entity(name, components):
        entities.append({"Id": f"f0be{len(entities) + 1:012x}",
                         "Components": {"Crucible.Scenes.EntityName": {"Value": name}, **components}})

    def transform(position, rotation=(0, 0, 0, 1), scale=1.0):
        return {"Crucible.Scenes.LocalTransform": {"Position": [number(v) for v in position],
                                                   "Rotation": [round(v, 6) + 0.0 for v in rotation],
                                                   "Scale": [number(scale)] * 3}}

    def mesh(model):
        return {"Crucible.Scenes.MeshInstance": {"Model": MODELS[model], "Mesh": 0, "NoShadows": False}}

    entity("Sky", {"Crucible.Render.Sky": {"ZenithColor": [0.16, 0.34, 0.75], "HorizonColor": [0.7, 0.8, 0.9],
                                           "GroundColor": [0.25, 0.28, 0.2], "Intensity": 1, "SunSize": 0.04,
                                           "SunIntensity": 6},
                   "Crucible.Render.AmbientLight": {"SkyColor": [0.4, 0.48, 0.62], "GroundColor": [0.2, 0.22, 0.14],
                                                    "Intensity": 0.8}})
    entity("Sun", {"Crucible.Render.DirectionalLight": {"Color": [1, 0.93, 0.8], "Intensity": 1.1,
                                                        "CastsShadows": True, "ShadowDistance": 80},
                   **transform([0, 10, 0], facing([0.55, -0.7, 0.45]))})
    x, z = path(0)
    entity("Camera", {"Crucible.Render.Camera": {"Projection": "Perspective", "FieldOfViewY": 1.0,
                                                 "OrthographicHeight": 0, "NearPlane": 0.1, "FarPlane": 1000,
                                                 "Priority": 0},
                      "Crucible.Audio.AudioListener": {},
                      **transform([x, height(x, z) + 1.7, z], [0, math.sin(math.pi / 4), 0, math.cos(math.pi / 4)])})
    entity("Ground", {**mesh("Ground"), **transform([0, 0, 0]),
                      "Crucible.Foliage.GroundCover": {"Foliage": MEADOWS[2], "Density": NONE}})
    entity("Forest", {"ForestBench.ForestModels": {name: MODELS[name] for name in
                                                   ("GrassShort", "GrassTall", "GrassDry", "Flower", "Wanderer")} |
                      {f"Meadow{total}": guid for total, guid in MEADOWS.items()}})

    walk = [path(t / 100) for t in range(-10, 121)]
    placed = []

    def scatter(kinds, count, apart, clear, low, high, sink):
        done = 0
        while done < count:
            x, z = rng.uniform(-97, 97), rng.uniform(-97, 97)
            if min((x - a) ** 2 + (z - b) ** 2 for a, b in walk) < clear ** 2:
                continue
            if any((x - a) ** 2 + (z - b) ** 2 < (apart + other) ** 2 / 4 for a, b, other in placed):
                continue
            placed.append((x, z, apart))
            kind, yaw = rng.choice(kinds), rng.uniform(0, 2 * math.pi)
            entity(f"{kind} {done + 1}", {**mesh(kind),
                                          **transform([x, height(x, z) - sink, z],
                                                      [0, math.sin(yaw / 2), 0, math.cos(yaw / 2)],
                                                      rng.uniform(low, high))})
            done += 1

    scatter(["Oak", "Maple", "Pine"], TREES, 3.6, 3.0, 0.8, 1.35, 0.05)
    scatter(["Rock"], ROCKS, 1.5, 1.5, 0.5, 1.8, 0.05)
    scatter(["Bush"], BUSHES, 1.5, 1.5, 0.7, 1.5, 0.05)
    # Last, so the others keep their IDs.
    entity("Wind", {"Crucible.Render.Wind": {"Direction": [1, 0, 0.4], "Speed": 4, "Gusts": 0.6, "GustLength": 18}})
    # One entity a line: a thousand of them stay readable in a diff.
    body = ",\n    ".join(json.dumps(e) for e in entities)
    write(ASSETS / "Scenes" / "Forest.crscene",
          f'{{\n  "$guid": "{SCENE}",\n  "Entities": [\n    {body}\n  ]\n}}\n')
    write(HERE / "Project" / "ForestBench.crproject",
          {"Name": "ForestBench", "Official": ["Foliage"], "Plugins": 3, "Build": {"Scenes": [SCENE], "Include": []}})


if __name__ == "__main__":
    swaying_materials()
    grass_materials()
    models()
    meadows()
    scene()
