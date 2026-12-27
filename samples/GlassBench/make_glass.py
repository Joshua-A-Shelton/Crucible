#!/usr/bin/env python3
"""Makes the glass benchmark's models, scene, and project: a greenhouse with
no glass in it, and one pane, which the game (Project/Code/Panes.cs) puts in
as many times as asked for.

Standard library only. Run it again after changing it, and commit the output.
"""

import json
import math
import pathlib
import struct

HERE = pathlib.Path(__file__).resolve().parent
ASSETS = HERE / "Project" / "Assets"
ID = "61a55000-0195-4000-8000-0000000000"  # and two hex digits; Panes.cs's too
SCENE, HOUSE, HOUSE_BUFFER, PANE, PANE_BUFFER = (ID + n for n in ("01", "10", "11", "20", "21"))

# In meters, as Panes.cs has them: half the length and width, the walls' and
# the ridge's heights, and the panes along and up each part in the run of 250.
X, Z, WALL, RIDGE = 6, 3, 2.5, 4
SIDE, END, ROOF = (15, 3), (8, 3), (14, 4)
BAR = 0.04
GROUND = 20


class Mesh:
    def __init__(self):
        self.positions, self.normals, self.uvs, self.indices = [], [], [], []

    def face(self, corners, normal):
        """A flat polygon, seen from where its normal points."""
        a, b, c = corners[:3]
        u, v = [b[i] - a[i] for i in range(3)], [c[i] - a[i] for i in range(3)]
        if sum(p * q for p, q in zip(cross(u, v), normal)) < 0:
            corners = corners[::-1]
        first = len(self.positions)
        self.positions += [list(corner) for corner in corners]
        self.normals += [list(normal)] * len(corners)
        self.uvs += [[0.5, 0.5]] * len(corners)
        for i in range(1, len(corners) - 1):
            self.indices += [first, first + i, first + i + 1]

    def bar(self, a, b, across, wide, deep):
        """A box from a to b: `wide` along `across`, `deep` along the third way."""
        along = unit([b[i] - a[i] for i in range(3)])
        third = unit(cross(along, across))

        def corner(end, s, t):
            return [end[i] + across[i] * s * wide / 2 + third[i] * t * deep / 2 for i in range(3)]
        for axis, turned in ((across, False), (third, True)):
            for sign in (-1, 1):
                pairs = [(sign, -1), (sign, 1)] if not turned else [(-1, sign), (1, sign)]
                self.face([corner(a, *pairs[0]), corner(b, *pairs[0]), corner(b, *pairs[1]), corner(a, *pairs[1])],
                          [axis[i] * sign for i in range(3)])
        for end, sign in ((a, -1), (b, 1)):
            self.face([corner(end, s, t) for s, t in ((-1, -1), (1, -1), (1, 1), (-1, 1))], [c * sign for c in along])


def cross(a, b):
    return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]


def unit(v):
    length = math.sqrt(sum(c * c for c in v))
    return [c / length for c in v]


def primitive(buffer, mesh, material):
    def add(rows, kind, component, target, bounds=False):
        while len(buffer["data"]) % 4:
            buffer["data"].append(0)
        flat = [value for row in rows for value in (row if isinstance(row, list) else [row])]
        data = struct.pack(f"<{len(flat)}{'f' if component == 5126 else 'H'}", *flat)
        buffer["views"].append({"buffer": 0, "byteOffset": len(buffer["data"]), "byteLength": len(data), "target": target})
        buffer["data"] += data
        accessor = {"bufferView": len(buffer["views"]) - 1, "componentType": component, "count": len(rows), "type": kind}
        if bounds:  # as the file's 32-bit floats hold them
            accessor["min"], accessor["max"] = ([struct.unpack("<f", struct.pack("<f", pick(c)))[0] for c in zip(*rows)]
                                                for pick in (min, max))
        buffer["accessors"].append(accessor)
        return len(buffer["accessors"]) - 1
    return {"attributes": {"POSITION": add(mesh.positions, "VEC3", 5126, 34962, True),
                           "NORMAL": add(mesh.normals, "VEC3", 5126, 34962),
                           "TEXCOORD_0": add(mesh.uvs, "VEC2", 5126, 34962)},
            "indices": add(mesh.indices, "SCALAR", 5123, 34963), "material": material}


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2) + "\n", newline="\n")


def model(name, parts, model_id, buffer_id):
    """parts: each a mesh, and its material's name, color with alpha, and roughness."""
    buffer = {"data": bytearray(), "views": [], "accessors": []}
    primitives = [primitive(buffer, mesh, i) for i, (mesh, *_) in enumerate(parts)]
    materials = [{"name": called, "pbrMetallicRoughness": {"baseColorFactor": color, "metallicFactor": 0,
                                                            "roughnessFactor": roughness},
                  **({"alphaMode": "BLEND", "doubleSided": True} if color[3] < 1 else {})}
                 for _, called, color, roughness in parts]
    folder = ASSETS / "Models"
    write(folder / f"{name}.gltf", {
        "asset": {"version": "2.0", "generator": "Crucible samples/GlassBench/make_glass.py"}, "scene": 0,
        "scenes": [{"nodes": [0]}], "nodes": [{"name": name, "mesh": 0}],
        "meshes": [{"name": name, "primitives": primitives}], "materials": materials,
        "accessors": buffer["accessors"], "bufferViews": buffer["views"],
        "buffers": [{"uri": f"{name}.bin", "byteLength": len(buffer["data"])}]})
    (folder / f"{name}.bin").write_bytes(bytes(buffer["data"]))
    write(folder / f"{name}.gltf.crmeta", {"Guid": model_id, "Importer": "Mesh",
                                           "Settings": {"Shading": "Pbr", "GenerateLods": False}})
    write(folder / f"{name}.bin.crmeta", {"Guid": buffer_id, "Importer": ""})


def lattice(mesh, corner, along, up, counts):
    """Bars between the panes of one flat part, and round them."""
    normal = unit(cross(along, up))

    def at(s, t):
        return [corner[i] + along[i] * s + up[i] * t for i in range(3)]
    for i in range(counts[0] + 1):
        mesh.bar(at(i / counts[0], 0), at(i / counts[0], 1), normal, BAR, BAR)
    for i in range(counts[1] + 1):
        mesh.bar(at(0, i / counts[1]), at(1, i / counts[1]), normal, BAR, BAR)


def house():
    paint, wood, clay, stone, grass = (Mesh() for _ in range(5))
    for s in (-1, 1):
        lattice(paint, [-X, 0, s * Z], [2 * X, 0, 0], [0, WALL, 0], SIDE)
        lattice(paint, [s * X, 0, -Z], [0, 0, 2 * Z], [0, WALL, 0], END)
        lattice(paint, [-X, WALL, s * Z], [2 * X, 0, 0], [0, RIDGE - WALL, -s * Z], ROOF)
        for facing in (-1, 1):  # the boards under the roof's ends, seen from both sides
            paint.face([[s * X, WALL, -Z], [s * X, WALL, Z], [s * X, RIDGE, 0]], [facing, 0, 0])
        # A bench along each long wall, clear of the frame, with a dozen pots.
        z = s * (Z - BAR / 2 - 0.5)
        wood.bar([-5, 0.4, z], [5, 0.4, z], [0, 1, 0], 0.8, 1)
        for i in range(12):
            pot(clay, -5 + (i + 0.5) * 10 / 12, 0.8, z)
    stone.face([[-X, 0, -Z], [X, 0, -Z], [X, 0, Z], [-X, 0, Z]], [0, 1, 0])
    for x0, x1, z0, z1 in ((-GROUND, GROUND, Z, GROUND), (-GROUND, GROUND, -GROUND, -Z), (-GROUND, -X, -Z, Z), (X, GROUND, -Z, Z)):
        grass.face([[x0, 0, z0], [x1, 0, z0], [x1, 0, z1], [x0, 0, z1]], [0, 1, 0])
    model("Greenhouse", [(paint, "Paint", [0.85, 0.85, 0.82, 1], 0.5), (wood, "Wood", [0.35, 0.21, 0.11, 1], 0.8),
                         (clay, "Terracotta", [0.6, 0.26, 0.14, 1], 0.85), (stone, "Stone", [0.16, 0.16, 0.16, 1], 0.9),
                         (grass, "Grass", [0.16, 0.29, 0.09, 1], 1)], HOUSE, HOUSE_BUFFER)


def pot(mesh, x, y, z, radius=0.15, height=0.3, wall=0.02, sides=16):
    def ring(r, h, i):
        turn = math.tau * i / sides
        return [x + r * math.cos(turn), y + h, z + r * math.sin(turn)]
    inside = radius - wall
    for i in range(sides):
        turn = math.tau * (i + 0.5) / sides
        out = [math.cos(turn), 0, math.sin(turn)]
        mesh.face([ring(radius, 0, i), ring(radius, 0, i + 1), ring(radius, height, i + 1), ring(radius, height, i)], out)
        mesh.face([ring(inside, wall, i), ring(inside, wall, i + 1), ring(inside, height, i + 1), ring(inside, height, i)],
                  [-c for c in out])
        mesh.face([ring(inside, height, i), ring(inside, height, i + 1), ring(radius, height, i + 1), ring(radius, height, i)], [0, 1, 0])
    mesh.face([ring(inside, wall, i) for i in range(sides)], [0, 1, 0])


def pane():
    glass = Mesh()  # a meter square, which Panes.cs scales
    glass.face([[-0.5, -0.5, 0], [0.5, -0.5, 0], [0.5, 0.5, 0], [-0.5, 0.5, 0]], [0, 0, 1])
    model("Pane", [(glass, "Glass", [0.72, 0.9, 0.78, 0.25], 0.05)], PANE, PANE_BUFFER)


def scene():
    entities = []

    def entity(name, components):
        entities.append({"Id": f"61a5{len(entities) + 1:012x}",
                         "Components": {"Crucible.Scenes.EntityName": {"Value": name}, **components}})

    def place(position, rotation=(0, 0, 0, 1)):
        return {"Crucible.Scenes.LocalTransform": {"Position": list(position), "Rotation": [round(v, 6) for v in rotation],
                                                   "Scale": [1, 1, 1]}}
    # The sky and the sun are SponzaBench's.
    entity("Sky", {"Crucible.Render.Sky": {"ZenithColor": [0.16, 0.34, 0.75], "HorizonColor": [0.7, 0.8, 0.9],
                                           "GroundColor": [0.3, 0.28, 0.25], "Intensity": 1, "SunSize": 0.04,
                                           "SunIntensity": 6},
                   "Crucible.Render.AmbientLight": {"SkyColor": [0.42, 0.5, 0.62], "GroundColor": [0.24, 0.22, 0.19],
                                                    "Intensity": 0.5}})
    x, y, z = unit([0.25, -0.93, 0.27])  # where +Z, which a light shines along, turns to
    entity("Sun", {"Crucible.Render.DirectionalLight": {"Color": [1, 0.93, 0.8], "Intensity": 3, "CastsShadows": True,
                                                        "ShadowDistance": 40},
                   **place([0, 20, 0], [c / math.sqrt(2 + 2 * z) for c in (-y, x, 0, 1 + z)])})
    entity("Camera", {"Crucible.Render.Camera": {"Projection": "Perspective", "FieldOfViewY": 1.0, "OrthographicHeight": 0,
                                                 "NearPlane": 0.1, "FarPlane": 200, "Priority": 0},
                      "Crucible.Audio.AudioListener": {},
                      **place([11, 1.7, 0], [0, -math.sin(math.pi / 4), 0, math.cos(math.pi / 4)])})
    entity("Greenhouse", {"Crucible.Scenes.MeshInstance": {"Model": HOUSE, "Mesh": 0, "NoShadows": False}, **place([0, 0, 0])})
    write(ASSETS / "Scenes" / "Greenhouse.crscene", {"$guid": SCENE, "Entities": entities})
    write(HERE / "Project" / "GlassBench.crproject",
          {"Name": "GlassBench", "Official": [], "Plugins": 3, "Build": {"Scenes": [SCENE], "Include": ["Models/Pane.gltf"]}})


if __name__ == "__main__":
    house()
    pane()
    scene()
