#!/usr/bin/env python3
"""Makes the physics benchmark's project (ADR 0155): its two models, its
prefabs, and its one scene, in samples/PhysicsBench/Project/Assets.

  Arena     a static mesh (Arena.gltf, cooked as Mesh): a 40 m floor inside
            walls 2 m high, two ramps, and four blocks to pile against.
  Rock      a lumpy convex model (Rock.gltf, cooked as Convex).
  Prefabs   Box, Ball, Pill (a capsule), Rock (a convex hull), Chain (ten
            capsules hung from one point, each jointed to the one above),
            Runner (a character controller). Physics only: nothing drawn.
  Arena.crscene  sky, sun, camera, the arena, a static rock (so the hull
            loads with the scene), and BenchPrefabs naming the prefabs; the
            game code spawns them (Project/Code).

glTF's convention: right-handed, Y up, counter-clockwise front faces.
Crucible mirrors X on import, which the arena's symmetry doesn't notice.

Standard library only. Run it again after changing it, and commit the output.
"""

import json
import math
import pathlib
import struct

HERE = pathlib.Path(__file__).resolve().parent
ASSETS = HERE / "Project" / "Assets"

# Fixed IDs, so the scene and the code's tests can name them.
ARENA_MODEL = "b3e4c000-0155-4000-8000-000000000001"
ARENA_BUFFER = "b3e4c000-0155-4000-8000-000000000002"
ROCK_MODEL = "b3e4c000-0155-4000-8000-000000000003"
ROCK_BUFFER = "b3e4c000-0155-4000-8000-000000000004"
SCENE = "b3e4c000-0155-4000-8000-000000000010"
PREFABS = {
    "Box": "b3e4c000-0155-4000-8000-000000000021",
    "Ball": "b3e4c000-0155-4000-8000-000000000022",
    "Pill": "b3e4c000-0155-4000-8000-000000000023",
    "Rock": "b3e4c000-0155-4000-8000-000000000024",
    "Chain": "b3e4c000-0155-4000-8000-000000000025",
    "Runner": "b3e4c000-0155-4000-8000-000000000026",
}

FLOOR = (0.42, 0.45, 0.5)
STONE = (0.62, 0.6, 0.56)
RAMP = (0.7, 0.55, 0.35)
ROCK = (0.5, 0.47, 0.44)

IDENTITY = [0, 0, 0, 1]


def box(low, high, color):
    """Six faces of an axis-aligned box: (normal, four corners, color)."""
    (x0, y0, z0), (x1, y1, z1) = low, high
    return [
        ((1, 0, 0), [(x1, y0, z1), (x1, y0, z0), (x1, y1, z0), (x1, y1, z1)], color),
        ((-1, 0, 0), [(x0, y0, z0), (x0, y0, z1), (x0, y1, z1), (x0, y1, z0)], color),
        ((0, 1, 0), [(x0, y1, z1), (x1, y1, z1), (x1, y1, z0), (x0, y1, z0)], color),
        ((0, -1, 0), [(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], color),
        ((0, 0, 1), [(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], color),
        ((0, 0, -1), [(x1, y0, z0), (x0, y0, z0), (x0, y1, z0), (x1, y1, z0)], color),
    ]


def ramp(x0, x1, z0, z1, height, color):
    """A ramp rising from 0 at z0 to `height` at z1, between x0 and x1, closed behind and at its sides."""
    length = ((z1 - z0) ** 2 + height ** 2) ** 0.5
    up = (0, (z1 - z0) / length, -height / length)
    return [
        (up, [(x1, 0, z0), (x0, 0, z0), (x0, height, z1), (x1, height, z1)], color),
        ((0, 0, 1), [(x0, 0, z1), (x1, 0, z1), (x1, height, z1), (x0, height, z1)], color),
        ((1, 0, 0), [(x1, 0, z1), (x1, 0, z0), (x1, height, z1), (x1, height, z1)], color),
        ((-1, 0, 0), [(x0, 0, z0), (x0, 0, z1), (x0, height, z1), (x0, height, z1)], color),
    ]


def arena():
    faces = []
    faces += box((-20, -0.5, -20), (20, 0, 20), FLOOR)
    faces += box((-20, 0, -20), (20, 2, -19.5), STONE)
    faces += box((-20, 0, 19.5), (20, 2, 20), STONE)
    faces += box((-20, 0, -19.5), (-19.5, 2, 19.5), STONE)
    faces += box((19.5, 0, -19.5), (20, 2, 19.5), STONE)
    faces += ramp(-16, -10, -6, 6, 2, RAMP)
    faces += ramp(10, 16, -6, 6, 2, RAMP)
    for x, z in ((-6, -6), (6, -6), (-6, 6), (6, 6)):
        faces += box((x - 1, 0, z - 1), (x + 1, 1.5, z + 1), STONE)
    return faces


def rock():
    """A lumpy icosahedron, about 0.7 m across: its hull's faces."""
    t = (1 + 5 ** 0.5) / 2
    points = [(-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0), (0, -1, t), (0, 1, t), (0, -1, -t), (0, 1, -t),
              (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1)]
    lumps = (1.0, 0.85, 0.95, 1.1, 0.9, 1.05, 0.8, 1.0, 0.92, 1.08, 0.88, 0.97)
    scale = 0.35 / (1 + t * t) ** 0.5
    points = [tuple(c * scale * lump for c in p) for p, lump in zip(points, lumps)]
    triangles = [(0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2),
                 (10, 7, 6), (7, 1, 8), (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5),
                 (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1)]
    faces = []
    for a, b, c in triangles:
        pa, pb, pc = points[a], points[b], points[c]
        u = [pb[i] - pa[i] for i in range(3)]
        v = [pc[i] - pa[i] for i in range(3)]
        n = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
        length = sum(x * x for x in n) ** 0.5
        faces.append((tuple(x / length for x in n), [pa, pb, pc, pc], ROCK))
    return faces


class Buffer:
    def __init__(self):
        self.data = bytearray()
        self.views = []
        self.accessors = []

    def add(self, values, component, kind, fmt, count, target, bounds=False):
        while len(self.data) % 4:
            self.data.append(0)
        offset = len(self.data)
        flat = [v for value in values for v in (value if isinstance(value, list) else [value])]
        self.data += struct.pack("<" + fmt * len(flat), *flat)
        self.views.append({"buffer": 0, "byteOffset": offset, "byteLength": len(self.data) - offset,
                           "target": target})
        accessor = {"bufferView": len(self.views) - 1, "componentType": component, "count": count, "type": kind}
        if bounds:
            width = len(values[0])
            accessor["min"] = [min(v[i] for v in values) for i in range(width)]
            accessor["max"] = [max(v[i] for v in values) for i in range(width)]
        self.accessors.append(accessor)
        return len(self.accessors) - 1


def write_model(name, faces, model_id, buffer_id, collision):
    positions, normals, colors, indices = [], [], [], []
    for normal, corners, color in faces:
        first = len(positions)
        for corner in corners:
            positions.append([float(c) for c in corner])
            normals.append([float(n) for n in normal])
            colors.append(list(color) + [1.0])
        # A triangle's last two corners are one.
        if corners[2] == corners[3]:
            indices += [first, first + 1, first + 2]
        else:
            indices += [first, first + 1, first + 2, first, first + 2, first + 3]

    buffer = Buffer()
    count = len(positions)
    attributes = {
        "POSITION": buffer.add(positions, 5126, "VEC3", "f", count, 34962, bounds=True),
        "NORMAL": buffer.add(normals, 5126, "VEC3", "f", count, 34962),
        "COLOR_0": buffer.add(colors, 5126, "VEC4", "f", count, 34962),
    }
    index_accessor = buffer.add(indices, 5123, "SCALAR", "H", len(indices), 34963)
    gltf = {
        "asset": {"version": "2.0", "generator": "Crucible samples/PhysicsBench/make_bench.py"},
        "scene": 0,
        "scenes": [{"nodes": [0]}],
        "nodes": [{"name": name, "mesh": 0}],
        "meshes": [{"name": name, "primitives": [{"attributes": attributes, "indices": index_accessor,
                                                  "material": 0}]}],
        "materials": [{"name": name, "pbrMetallicRoughness": {"baseColorFactor": [1, 1, 1, 1],
                                                              "roughnessFactor": 0.9}}],
        "accessors": buffer.accessors,
        "bufferViews": buffer.views,
        "buffers": [{"uri": f"{name}.bin", "byteLength": len(buffer.data)}],
    }
    models = ASSETS / "Models"
    models.mkdir(parents=True, exist_ok=True)
    (models / f"{name}.bin").write_bytes(bytes(buffer.data))
    (models / f"{name}.gltf").write_text(json.dumps(gltf, indent=2) + "\n")
    write_json(models / f"{name}.gltf.crmeta", {"Guid": model_id, "Importer": "Mesh",
                                               "Settings": {"Collision": collision}})
    write_json(models / f"{name}.bin.crmeta", {"Guid": buffer_id, "Importer": ""})
    print(f"{name}: {count} vertices, {len(indices) // 3} triangles")


def write_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2) + "\n")


def transform(position, rotation=IDENTITY):
    return {"Position": list(position), "Rotation": list(rotation), "Scale": [1, 1, 1]}


def collider(shape, size, mesh=None, friction=0.5):
    """The collider of the shape (ADR 0157), as {name: value}: a capsule's size
    is its radius and its height between its caps' centers, saved from end to end."""
    if shape == "Sphere":
        value = {"Radius": size[0]}
    elif shape == "Capsule":
        value = {"Radius": size[0], "Height": round(size[1] + 2 * size[0], 6)}
    elif shape in ("Mesh", "Convex"):
        value = {"Mesh": mesh, "MeshIndex": 0, "GenerateIfMissing": False}
    else:
        value = {"Size": list(size)}
    if shape != "Mesh":
        value["Offset"] = [0, 0, 0]
    value.update({"Friction": friction, "Restitution": 0, "IsTrigger": False})
    return {f"Crucible.Physics.{shape}Collider": value}


def body(mass=1):
    return {"Kind": "Dynamic", "Mass": mass, "LinearVelocity": [0, 0, 0], "AngularVelocity": [0, 0, 0],
            "GravityScale": 1, "Layers": 1, "Mask": 4294967295}


def entity(id_, name, components, children=None):
    value = {"Id": id_, "Components": {"Crucible.Scenes.EntityName": {"Value": name}, **components}}
    if children:
        value["Children"] = children
    return value


def prefab(name, root):
    write_json(ASSETS / "Prefabs" / f"{name}.crprefab", {"$guid": PREFABS[name], "Entities": [root]})


def prefabs():
    def loose(name, shape, size, mass=1, mesh=None):
        prefab(name, entity("0000000000000001", name, {
            "Crucible.Scenes.LocalTransform": transform((0, 0, 0)),
            **collider(shape, size, mesh),
            "Crucible.Physics.RigidBody": body(mass),
        }))

    loose("Box", "Box", (0.5, 0.5, 0.5))
    loose("Ball", "Sphere", (0.25, 0, 0))
    loose("Pill", "Capsule", (0.2, 0.4, 0))
    loose("Rock", "Convex", (1, 1, 1), mass=2, mesh=ROCK_MODEL)

    # Ten links hanging from the root's point: the first jointed to the
    # world above it, each other to the one above.
    links = []
    for i in range(10):
        id_ = f"{i + 2:016x}"
        joint = {"Kind": "BallSocket", "Other": None if i == 0 else f"{i + 1:016x}", "Anchor": [0, 0.25, 0],
                 "OtherAnchor": [0, -0.25, 0] if i else [0, 0, 0], "Axis": [0, 0, 1], "LowerLimit": 0,
                 "UpperLimit": 0, "SwingLimit": 0, "TwistLimit": 0}
        links.append(entity(id_, f"Link {i + 1}", {
            "Crucible.Scenes.LocalTransform": transform((0, -0.25 - 0.5 * i, 0)),
            **collider("Capsule", (0.08, 0.34, 0)),
            "Crucible.Physics.RigidBody": body(0.5),
            "Crucible.Physics.Joint": joint,
        }))
    prefab("Chain", entity("0000000000000001", "Chain", {"Crucible.Scenes.LocalTransform": transform((0, 0, 0))},
                           links))

    prefab("Runner", entity("0000000000000001", "Runner", {
        "Crucible.Scenes.LocalTransform": transform((0, 0, 0)),
        # The CharacterController plugin's (ADR 0156): its body is a Kinematic
        # RigidBody and a CapsuleCollider down to its feet (ADR 0157).
        "Crucible.Physics.CharacterController": {"StepHeight": 0.3, "SlopeLimit": 0.785, "GravityScale": 1,
                                                 "StepSmoothing": 0.1},
        "Crucible.Physics.RigidBody": {"Kind": "Kinematic", "Layers": 1, "Mask": 4294967295},
        "Crucible.Physics.CapsuleCollider": {"Radius": 0.35, "Height": 2.0, "Offset": [0, 1.0, 0]},
    }))


def scene():
    def turned(x_angle):
        return [math.sin(x_angle / 2), 0, 0, math.cos(x_angle / 2)]

    entities = [
        entity("be0c000000000001", "Sky", {
            "Crucible.Render.Sky": {"ZenithColor": [0.18, 0.32, 0.7], "HorizonColor": [0.95, 0.75, 0.55],
                                    "GroundColor": [0.3, 0.26, 0.22], "Intensity": 1, "SunSize": 0.04,
                                    "SunIntensity": 6},
            "Crucible.Render.AmbientLight": {"SkyColor": [0.35, 0.4, 0.55], "GroundColor": [0.22, 0.2, 0.16],
                                             "Intensity": 0.75},
        }),
        entity("be0c000000000002", "Sun", {
            "Crucible.Render.DirectionalLight": {"Color": [1, 0.9, 0.8], "Intensity": 1, "CastsShadows": True,
                                                 "ShadowDistance": 80},
            "Crucible.Scenes.LocalTransform": transform((0, 10, 0), [-0.415538, 0.2661, 0.128541, 0.86023]),
        }),
        entity("be0c000000000003", "Camera", {
            "Crucible.Render.Camera": {"Projection": "Perspective", "FieldOfViewY": 0.8, "OrthographicHeight": 0,
                                       "NearPlane": 0.1, "FarPlane": 1000, "Priority": 0},
            "Crucible.Audio.AudioListener": {},
            "Crucible.Scenes.LocalTransform": transform((0, 32, -38), turned(math.radians(40))),
        }),
        {"Id": "be0c000000000004", "Prefab": ARENA_MODEL, "Overrides": {"be0c000000000004": {"Components": {
            "Crucible.Scenes.EntityName": {"Value": "Arena"},
            "Crucible.Scenes.LocalTransform": {"Position": [0, 0, 0]},
            **collider("Mesh", (1, 1, 1), ARENA_MODEL, friction=0.6),
        }}}},
        # A static rock in a corner, so the rocks' hull loads with the scene,
        # not when the first is spawned (a frame later on one run than another).
        entity("be0c000000000006", "Boulder", {
            "Crucible.Scenes.LocalTransform": transform((17, 0.3, 17)),
            **collider("Convex", (1, 1, 1), ROCK_MODEL),
        }),
        entity("be0c000000000005", "Bench", {
            "PhysicsBench.BenchPrefabs": {name: PREFABS[name] for name in PREFABS},
        }),
    ]
    write_json(ASSETS / "Scenes" / "Arena.crscene", {"$guid": SCENE, "Entities": entities})


def main():
    write_model("Arena", arena(), ARENA_MODEL, ARENA_BUFFER, "Mesh")
    write_model("Rock", rock(), ROCK_MODEL, ROCK_BUFFER, "Convex")
    prefabs()
    scene()
    print(f"{len(PREFABS)} prefabs, Arena.crscene")


if __name__ == "__main__":
    main()
