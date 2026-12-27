#!/usr/bin/env python3
"""Makes the crowd benchmark's project: its models, state machine, prefabs,
and scene, in samples/CrowdBench/Project/Assets.

  Figure    1.75 m tall, on a skeleton of 52 joints, three to a finger, with
            about 6,000 vertices: the weight of a game's character. Written
            twice, FigureToon with an outline and FigureRealistic shaded
            physically, in other clothes.
  Walk      a one-second loop on the spot, for 1.4 m/s
  Idle      a four-second loop, breathing and shifting
  Figure.cranimstates  Idle and Walk, by Speed
  Square    paving 80 m across, and a waist-high wall round it
  Crowd.crscene  sky, sun, camera, the square, and CrowdPrefabs

The square's size and the walking speed are also written in Project/Code
(Crowd.cs): the two must agree.

glTF's convention: right-handed, Y up, counter-clockwise front faces.
Crucible mirrors X on import.

Standard library only. Run it again after changing it, and commit the output.
"""

import json
import math
import pathlib
import struct
import zlib

HERE = pathlib.Path(__file__).resolve().parent
ASSETS = HERE / "Project" / "Assets"
ID = "c20dbe00-0191-4000-8000-0000000000"  # and two digits

SCENE, STATES, PAVING = ID + "01", ID + "02", ID + "03"
LOOKS = {"Toon": {"tunic": [0.62, 0.12, 0.1], "model": ID + "10", "buffer": ID + "11", "prefab": ID + "12",
                  "Walk": ID + "13", "Idle": ID + "14"},
         "Realistic": {"tunic": [0.1, 0.2, 0.55], "model": ID + "20", "buffer": ID + "21", "prefab": ID + "22",
                       "Walk": ID + "23", "Idle": ID + "24"}}
SQUARE, SQUARE_BUFFER = ID + "30", ID + "31"
HALF = 40.0  # the square's half side, in meters


def joints():
    """(name, parent, position), the figure standing with its arms down, facing +Z."""
    found = [("Hips", None, (0, 0.95, 0)), ("Spine", "Hips", (0, 1.06, 0)), ("Spine2", "Spine", (0, 1.19, 0)),
             ("Chest", "Spine2", (0, 1.31, 0)), ("Neck", "Chest", (0, 1.47, 0)), ("Head", "Neck", (0, 1.55, 0.01))]
    for side, x in (("Left", 1), ("Right", -1)):
        found += [(side + "Shoulder", "Chest", (0.07 * x, 1.42, 0)),
                  (side + "UpperArm", side + "Shoulder", (0.215 * x, 1.41, 0)),
                  (side + "LowerArm", side + "UpperArm", (0.245 * x, 1.13, 0)),
                  (side + "Hand", side + "LowerArm", (0.265 * x, 0.87, 0.01)),
                  (side + "UpperLeg", "Hips", (0.1 * x, 0.9, 0)),
                  (side + "LowerLeg", side + "UpperLeg", (0.1 * x, 0.5, 0)),
                  (side + "Foot", side + "LowerLeg", (0.1 * x, 0.09, -0.01)),
                  (side + "Toes", side + "Foot", (0.1 * x, 0.04, 0.12))]
        for finger, z, y, length in FINGERS:
            for k in range(3):
                parent = side + "Hand" if k == 0 else f"{side}{finger}{k}"
                found.append((f"{side}{finger}{k + 1}", parent, (0.265 * x, y - length * k / 3, z)))
    return found


# Down from the hand, the thumb foremost: (name, forward, height, length).
FINGERS = [("Thumb", 0.05, 0.83, 0.065), ("Index", 0.035, 0.775, 0.08), ("Middle", 0.014, 0.77, 0.088),
           ("Ring", -0.007, 0.775, 0.08), ("Little", -0.027, 0.785, 0.063)]
JOINTS = joints()
INDEX = {name: i for i, (name, _, _) in enumerate(JOINTS)}
PARENT = {name: parent for name, parent, _ in JOINTS}
AT = {name: at for name, _, at in JOINTS}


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
    """Positions, normals, UVs, what each vertex follows, and triangles wound to face outward."""

    def __init__(self):
        self.positions, self.normals, self.uvs, self.indices = [], [], [], []
        self.joints, self.weights = [], []

    def vertex(self, p, n, uv=(0.5, 0.5), follows=()):
        self.positions.append(list(p))
        self.normals.append(normalize(n))
        self.uvs.append(list(uv))
        follows = [(INDEX[name], weight) for name, weight in follows if weight > 0]
        follows += [(0, 0.0)] * (4 - len(follows))
        self.joints.append([joint for joint, _ in follows])
        self.weights.append([weight for _, weight in follows])
        return len(self.positions) - 1

    def triangle(self, a, b, c, outward):
        pa, pb, pc = self.positions[a], self.positions[b], self.positions[c]
        if dot(cross(sub(pb, pa), sub(pc, pa)), outward) < 0:
            b, c = c, b
        self.indices += [a, b, c]

    def rings(self, rows):
        """A closed surface through rings of vertices."""
        for upper, lower in zip(rows, rows[1:]):
            for s in range(len(upper) - 1):
                corners = upper[s], upper[s + 1], lower[s + 1], lower[s]
                outward = [sum(self.normals[i][c] for i in corners) for c in range(3)]
                self.triangle(corners[0], corners[1], corners[2], outward)
                self.triangle(corners[0], corners[2], corners[3], outward)

    def tube(self, chain, end, sizes, rings, segments, band=0.05):
        """Along joints to `end`. sizes: (along 0 to 1, half width, half depth); each ring
        follows its joint, blending with the one before within `band` of where they meet."""
        points = [AT[name] for name in chain] + [end]
        lengths = [math.dist(a, b) for a, b in zip(points, points[1:])]
        total, starts = sum(lengths), [sum(lengths[:k]) for k in range(len(chain))]
        rows = []
        for r in range(rings + 1):
            t = r / rings
            along = t * total
            k = max(i for i in range(len(chain)) if starts[i] <= along + 1e-9)
            u = (along - starts[k]) / (lengths[k] or 1)
            center = [points[k][i] + (points[k + 1][i] - points[k][i]) * u for i in range(3)]
            axis = normalize(sub(points[k + 1], points[k]))
            side = normalize(cross([0, 0, 1] if abs(axis[1]) > 0.7 else [0, 1, 0], axis))
            front = normalize(cross(axis, side))
            follows = {chain[k]: 1.0}
            if k > 0 and along - starts[k] < band:
                share = 0.5 + 0.5 * (along - starts[k]) / band
                follows = {chain[k]: share, chain[k - 1]: 1 - share}
            elif k + 1 < len(chain) and starts[k + 1] - along < band:
                share = 0.5 + 0.5 * (starts[k + 1] - along) / band
                follows = {chain[k]: share, chain[k + 1]: 1 - share}
            wide, deep = between(sizes, t)
            before, after = between(sizes, max(0, t - 0.02)), between(sizes, min(1, t + 0.02))
            lean = (before[0] + before[1] - after[0] - after[1]) / 2 / (0.04 * total)
            row = []
            for s in range(segments + 1):
                a = 2 * math.pi * (s % segments) / segments
                x, z = math.cos(a), math.sin(a)
                p = [center[i] + side[i] * x * wide + front[i] * z * deep for i in range(3)]
                n = [side[i] * x / max(wide, 1e-3) * deep + front[i] * z for i in range(3)]
                n = [n[i] + axis[i] * max(-3, min(3, lean)) for i in range(3)]
                row.append(self.vertex(p, n, (s / segments, t), follows.items()))
            rows.append(row)
        self.rings(rows)

    def blob(self, joint, center, radii, rings, segments, top=0.0, bottom=1.0):
        """An ellipsoid, or the part of one from `top` to `bottom`, following a joint."""
        rows = []
        for r in range(rings + 1):
            theta = math.pi * (top + (bottom - top) * r / rings)
            row = []
            for s in range(segments + 1):
                phi = 2 * math.pi * (s % segments) / segments
                d = [math.sin(theta) * math.cos(phi), math.cos(theta), math.sin(theta) * math.sin(phi)]
                row.append(self.vertex([center[i] + d[i] * radii[i] for i in range(3)],
                                       [d[i] / radii[i] for i in range(3)], (s / segments, r / rings), [(joint, 1)]))
            rows.append(row)
        self.rings(rows)

    def box(self, low, high):
        for axis in range(3):
            for sign in (0, 1):
                n = [0, 0, 0]
                n[axis] = 1 if sign else -1
                b, c = (axis + 1) % 3, (axis + 2) % 3
                ids = []
                for i, j in ((0, 0), (1, 0), (1, 1), (0, 1)):
                    p = [0, 0, 0]
                    p[axis], p[b], p[c] = (low, high)[sign][axis], (low, high)[i][b], (low, high)[j][c]
                    ids.append(self.vertex(p, n))
                self.triangle(ids[0], ids[1], ids[2], n)
                self.triangle(ids[0], ids[2], ids[3], n)


def between(sizes, t):
    for (t0, *a), (t1, *b) in zip(sizes, sizes[1:]):
        if t <= t1:
            u = (t - t0) / (t1 - t0)
            u = u * u * (3 - 2 * u)
            return [a[i] + (b[i] - a[i]) * u for i in range(2)]
    return list(sizes[-1][1:])


def figure():
    """The figure's parts by material, in order."""
    skin, hair, tunic, trousers, boots = (Mesh() for _ in range(5))
    skin.blob("Head", [0, 1.63, 0.015], [0.082, 0.115, 0.098], 20, 24)
    skin.blob("Head", [0, 1.62, 0.112], [0.014, 0.022, 0.02], 6, 8)
    skin.tube(["Neck"], (0, 1.57, 0.01), [(0, 0.055, 0.055), (1, 0.048, 0.05)], 6, 16)
    for x in (-0.032, 0.032):
        hair.blob("Head", [x, 1.645, 0.105], [0.011, 0.014, 0.01], 6, 8)  # eyes, as dark
    hair.blob("Head", [0, 1.652, -0.004], [0.095, 0.118, 0.105], 14, 24, 0, 0.47)
    tunic.tube(["Hips", "Spine", "Spine2", "Chest", "Neck"], (0, 1.5, 0),
               [(0, 0.195, 0.135), (0.25, 0.15, 0.108), (0.6, 0.18, 0.12), (0.82, 0.185, 0.11), (0.93, 0.1, 0.075),
                (1, 0.052, 0.052)], 24, 28)
    # Its skirt, below the belt.
    first = len(tunic.positions)
    tunic.tube(["Hips"], (0, 0.76, 0), [(0, 0.195, 0.135), (1, 0.225, 0.17)], 8, 28)
    for i in range(first, len(tunic.positions)):  # partly with the legs, lower down
        x, y, _ = tunic.positions[i]
        legs, left = min(0.7, max(0, (0.93 - y) * 5)), min(1, max(0, 0.5 + x * 5))
        tunic.joints[i] = [INDEX["Hips"], INDEX["LeftUpperLeg"], INDEX["RightUpperLeg"], 0]
        tunic.weights[i] = [1 - legs, legs * left, legs * (1 - left), 0]
    for side, x in (("Left", 1), ("Right", -1)):
        tunic.tube([side + "Shoulder", side + "UpperArm", side + "LowerArm"], AT[side + "Hand"],
                   [(0, 0.03, 0.03), (0.2, 0.062, 0.062), (0.3, 0.06, 0.06), (0.62, 0.047, 0.05), (1, 0.042, 0.045)],
                   22, 16)
        skin.blob(side + "Hand", [0.265 * x, 0.825, 0.008], [0.02, 0.062, 0.046], 10, 14)
        for finger, z, y, length in FINGERS:
            skin.tube([f"{side}{finger}{k}" for k in (1, 2, 3)], (0.265 * x, y - length, z),
                      [(0, 0.0105, 0.0105), (0.8, 0.0085, 0.0085), (1, 0.002, 0.002)], 8, 8, 0.008)
        trousers.tube([side + "UpperLeg", side + "LowerLeg"], AT[side + "Foot"],
                      [(0, 0.085, 0.09), (0.5, 0.058, 0.062), (0.7, 0.056, 0.062), (1, 0.045, 0.048)], 22, 18)
        boots.tube([side + "Foot"], (0.1 * x, 0.32, 0), [(0, 0.052, 0.056), (1, 0.064, 0.068)], 6, 16)
        boots.tube([side + "Foot", side + "Toes"], (0.1 * x, 0.04, 0.2),
                   [(0, 0.05, 0.055), (0.6, 0.048, 0.04), (0.9, 0.035, 0.03), (1, 0.004, 0.004)], 14, 16, 0.03)
        boots.blob(side + "Foot", [0.1 * x, 0.055, -0.02], [0.05, 0.055, 0.058], 8, 16)
    return {"Skin": skin, "Hair": hair, "Tunic": tunic, "Trousers": trousers, "Boots": boots}


def turn(x=0.0, y=0.0, z=0.0):
    """Turned about X, then Y, then Z."""
    q = [0.0, 0.0, 0.0, 1.0]
    for axis, angle in ((0, x), (1, y), (2, z)):
        s, c = math.sin(angle / 2), math.cos(angle / 2)
        r = [s if i == axis else 0.0 for i in range(3)] + [c]
        q = [r[3] * q[0] + r[0] * q[3] + r[1] * q[2] - r[2] * q[1],
             r[3] * q[1] - r[0] * q[2] + r[1] * q[3] + r[2] * q[0],
             r[3] * q[2] + r[0] * q[1] - r[1] * q[0] + r[2] * q[3],
             r[3] * q[3] - r[0] * q[0] - r[1] * q[1] - r[2] * q[2]]
    return q


def curl(pose, amount):
    for side in ("Left", "Right"):
        for i, (finger, *_) in enumerate(FINGERS):
            for k in range(3):
                pose[f"{side}{finger}{k + 1}"] = turn(z=(-1 if side == "Left" else 1) * amount * (0.4 if i == 0 else 1 + 0.1 * i))


def walk(t):
    """Every joint's rotation, and the hips' place, t seconds into the walk. The legs
    swing 0.4 either way: over their 0.9 m, two steps a second make 1.4 m/s."""
    phase = 2 * math.pi * t
    pose = {}
    curl(pose, 0.3 + 0.05 * math.sin(phase))
    for side, sign in (("Left", 1), ("Right", -1)):
        swing = sign * math.sin(phase)
        forward = max(0.0, sign * math.cos(phase))  # while the leg comes forward
        pose[side + "UpperLeg"] = turn(x=-0.4 * swing - 0.15 * forward)
        pose[side + "LowerLeg"] = turn(x=0.08 + 0.9 * forward)
        pose[side + "Foot"] = turn(x=0.2 * swing - 0.25 * forward)
        pose[side + "Toes"] = turn(x=-0.35 * max(0.0, -swing))
        pose[side + "Shoulder"] = turn(y=0.06 * swing)
        pose[side + "UpperArm"] = turn(x=0.42 * swing, z=sign * 0.06)
        pose[side + "LowerArm"] = turn(x=-0.35 - 0.2 * max(0.0, -swing))
        pose[side + "Hand"] = turn(x=-0.08 * swing)
    pose["Hips"] = turn(y=-0.08 * math.sin(phase), z=0.03 * math.cos(phase))
    pose["Spine"] = turn(x=0.03, y=0.05 * math.sin(phase))
    pose["Spine2"] = turn(y=0.05 * math.sin(phase), z=-0.02 * math.cos(phase))
    pose["Chest"] = turn(y=0.06 * math.sin(phase))
    pose["Neck"] = turn(y=-0.04 * math.sin(phase))
    pose["Head"] = turn(x=0.02 * math.cos(2 * phase), y=-0.05 * math.sin(phase))
    return pose, [0.012 * math.cos(phase), 0.95 - 0.035 + 0.022 * math.cos(2 * phase), 0]


def idle(t):
    breath, sway = math.sin(math.pi * t), math.sin(math.pi / 2 * t)
    pose = {}
    curl(pose, 0.35 + 0.04 * sway)
    for side, sign in (("Left", 1), ("Right", -1)):
        pose[side + "UpperLeg"] = turn(z=-0.03 * sway)
        pose[side + "LowerLeg"] = turn(x=0.03)
        pose[side + "Foot"] = turn(z=0.03 * sway)
        pose[side + "Toes"] = turn()
        pose[side + "Shoulder"] = turn(z=sign * 0.02 * breath)
        pose[side + "UpperArm"] = turn(x=0.03 * sway, z=sign * (0.08 + 0.01 * breath))
        pose[side + "LowerArm"] = turn(x=-0.22 - 0.03 * breath)
        pose[side + "Hand"] = turn(x=0.04 * sway)
    pose["Hips"] = turn(z=0.03 * sway)
    pose["Spine"] = turn(x=0.015 * breath, z=-0.015 * sway)
    pose["Spine2"] = turn(x=-0.02 * breath, z=-0.015 * sway)
    pose["Chest"] = turn(x=-0.025 * breath)
    pose["Neck"] = turn(x=0.015 * breath)
    pose["Head"] = turn(x=0.02 * breath, y=0.25 * sway)
    return pose, [0.02 * sway, 0.948 + 0.002 * breath, 0]


CLIPS = {"Walk": (1.0, walk), "Idle": (4.0, idle)}


class Buffer:
    def __init__(self):
        self.data, self.views, self.accessors = bytearray(), [], []

    def add(self, rows, kind, component, target=None, bounds=False):
        while len(self.data) % 4:
            self.data.append(0)
        flat = [value for row in rows for value in (row if isinstance(row, (list, tuple)) else [row])]
        data = struct.pack(f"<{len(flat)}{'f' if component == 5126 else 'H'}", *flat)
        self.views.append({"buffer": 0, "byteOffset": len(self.data), "byteLength": len(data),
                           **({"target": target} if target else {})})
        self.data += data
        accessor = {"bufferView": len(self.views) - 1, "componentType": component, "count": len(rows), "type": kind}
        if bounds:
            columns = list(zip(*[row if isinstance(row, (list, tuple)) else [row] for row in rows]))
            # As the file's 32-bit floats hold them.
            accessor["min"], accessor["max"] = ([struct.unpack("<f", struct.pack("<f", pick(c)))[0] for c in columns]
                                                for pick in (min, max))
        self.accessors.append(accessor)
        return len(self.accessors) - 1

    def primitive(self, mesh, material, skinned=False):
        attributes = {"POSITION": self.add(mesh.positions, "VEC3", 5126, 34962, True),
                      "NORMAL": self.add(mesh.normals, "VEC3", 5126, 34962),
                      "TEXCOORD_0": self.add(mesh.uvs, "VEC2", 5126, 34962)}
        if skinned:
            attributes["JOINTS_0"] = self.add(mesh.joints, "VEC4", 5123, 34962)
            attributes["WEIGHTS_0"] = self.add(mesh.weights, "VEC4", 5126, 34962)
        return {"attributes": attributes, "indices": self.add(mesh.indices, "SCALAR", 5123, 34963),
                "material": material}


def material(name, color, roughness=0.8, metallic=0.0):
    return {"name": name, "pbrMetallicRoughness": {"baseColorFactor": [*color, 1], "metallicFactor": metallic,
                                                    "roughnessFactor": roughness}}


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(data if isinstance(data, str) else json.dumps(data, indent=2) + "\n", newline="\n")


def write_model(name, buffer, gltf, meta, buffer_id):
    folder = ASSETS / "Models"
    write(folder / f"{name}.gltf", {
        "asset": {"version": "2.0", "generator": "Crucible samples/CrowdBench/make_crowd.py"}, "scene": 0, **gltf,
        "accessors": buffer.accessors, "bufferViews": buffer.views,
        "buffers": [{"uri": f"{name}.bin", "byteLength": len(buffer.data)}]})
    (folder / f"{name}.bin").write_bytes(bytes(buffer.data))
    write(folder / f"{name}.gltf.crmeta", meta)
    write(folder / f"{name}.bin.crmeta", {"Guid": buffer_id, "Importer": ""})


def figures():
    parts = figure()
    for look, about in LOOKS.items():
        colors = {"Skin": [0.72, 0.47, 0.34], "Hair": [0.13, 0.08, 0.05], "Tunic": about["tunic"],
                  "Trousers": [0.2, 0.18, 0.16], "Boots": [0.17, 0.09, 0.05]}
        rough = {"Skin": 0.55, "Hair": 0.6, "Tunic": 0.9, "Trousers": 0.95, "Boots": 0.4}
        buffer = Buffer()
        primitives = [buffer.primitive(mesh, i, True) for i, mesh in enumerate(parts.values())]
        binds = [[1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -at[0], -at[1], -at[2], 1] for _, _, at in JOINTS]
        inverse = buffer.add(binds, "MAT4", 5126)
        nodes = [{"name": "Figure", "mesh": 0, "skin": 0}]
        for name, parent, at in JOINTS:
            nodes.append({"name": name, "translation": [round(v, 5) for v in (sub(at, AT[parent]) if parent else at)]})
        for i, (_, parent, _) in enumerate(JOINTS):
            if parent:
                nodes[1 + INDEX[parent]].setdefault("children", []).append(1 + i)
        animations = []
        for clip, (seconds, pose) in CLIPS.items():
            times = [i / 24 for i in range(int(seconds * 24) + 1)]
            time = buffer.add(times, "SCALAR", 5126, bounds=True)
            poses = [pose(t) for t in times]
            channels, samplers = [], []

            def track(joint, path, rows, kind):
                samplers.append({"input": time, "output": buffer.add(rows, kind, 5126), "interpolation": "LINEAR"})
                channels.append({"sampler": len(samplers) - 1, "target": {"node": 1 + INDEX[joint], "path": path}})
            for joint, _, _ in JOINTS:
                track(joint, "rotation", [rotations[joint] for rotations, _ in poses], "VEC4")
            track("Hips", "translation", [hips for _, hips in poses], "VEC3")
            animations.append({"name": clip, "channels": channels, "samplers": samplers})
        settings = ({"Outline": {"Width": 1.5, "Color": [0.08, 0.05, 0.05], "Tint": 0.3}} if look == "Toon"
                    else {"Shading": "Pbr"})
        write_model(f"Figure{look}", buffer, {
            "scenes": [{"nodes": [0, 1]}], "nodes": nodes, "meshes": [{"name": "Figure", "primitives": primitives}],
            "materials": [material(name, colors[name], rough[name]) for name in parts],
            "skins": [{"name": "Figure", "joints": [1 + i for i in range(len(JOINTS))],
                       "inverseBindMatrices": inverse, "skeleton": 1}], "animations": animations},
            {"Guid": about["model"], "Importer": "Mesh", "Settings": settings,
             "SubAssets": {"Idle": about["Idle"], "Walk": about["Walk"]}}, about["buffer"])
        write(ASSETS / "Models" / f"Figure{look}.cranimstates", {
            "Parameters": [{"Name": "Speed", "Type": "Float", "Default": 0}],
            "States": [{"Name": clip, "Clip": about[clip]} for clip in ("Idle", "Walk")], "Start": "Idle",
            "Transitions": [
                {"From": "Idle", "To": "Walk", "Blend": 0.25, "Conditions": [{"Parameter": "Speed", "Op": ">", "Value": 0.1}]},
                {"From": "Walk", "To": "Idle", "Blend": 0.25, "Conditions": [{"Parameter": "Speed", "Op": "<", "Value": 0.1}]}]})
        write(ASSETS / "Models" / f"Figure{look}.cranimstates.crmeta", {"Guid": states(look), "Importer": "AnimationStateMachine"})
        write(ASSETS / "Prefabs" / f"Figure{look}.crprefab", {"$guid": about["prefab"], "Entities": [{
            "Id": "0000000000000001", "Prefab": about["model"], "Overrides": {"0000000000000001": {"Components": {
                "Crucible.Scenes.EntityName": {"Value": f"Figure{look}"},
                "Crucible.Animation.Animator": {"Skeleton": about["model"], "Speed": 1, "RootMotion": False},
                "Crucible.Animation.StateMachineAnimationSource": {"StateMachine": states(look)},
                "Crucible.Physics.CharacterController": {"StepHeight": 0.3, "SlopeLimit": 0.785, "GravityScale": 1,
                                                         "StepSmoothing": 0.1},
                "Crucible.Physics.RigidBody": {"Kind": "Kinematic", "Layers": 1, "Mask": 4294967295},
                "Crucible.Physics.CapsuleCollider": {"Radius": 0.3, "Height": 1.75, "Offset": [0, 0.875, 0]}}}}}]})
        print(f"Figure{look}: {sum(len(m.positions) for m in parts.values())} vertices, "
              f"{sum(len(m.indices) for m in parts.values()) // 3} triangles, {len(JOINTS)} joints")


def states(look):
    return LOOKS[look]["model"][:-2] + ("15" if look == "Toon" else "25")


# The wall: each side's middle and size, in Crucible's space.
WALLS = [([0, 0.5, side * (HALF + 0.2)], [2 * HALF + 0.8, 1, 0.4]) for side in (-1, 1)] + \
        [([side * (HALF + 0.2), 0.5, 0], [0.4, 1, 2 * HALF]) for side in (-1, 1)]


def square():
    paving, wall, buffer = Mesh(), Mesh(), Buffer()
    ids = [paving.vertex([x * HALF, 0, z * HALF], [0, 1, 0], [x * 20, z * 20]) for x, z in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    paving.triangle(ids[0], ids[1], ids[2], [0, 1, 0])
    paving.triangle(ids[0], ids[2], ids[3], [0, 1, 0])
    for center, size in WALLS:
        wall.box([center[i] - size[i] / 2 for i in range(3)], [center[i] + size[i] / 2 for i in range(3)])
    stone = material("Paving", [1, 1, 1], 0.9)
    stone["pbrMetallicRoughness"]["baseColorTexture"] = {"index": 0}
    write_model("Square", buffer, {
        "meshes": [{"name": "Square", "primitives": [buffer.primitive(paving, 0), buffer.primitive(wall, 1)]}],
        "materials": [stone, material("Wall", [0.42, 0.38, 0.33], 0.9)], "textures": [{"source": 0}],
        "images": [{"uri": "../Textures/Paving.png"}], "scenes": [{"nodes": [0]}],
        "nodes": [{"name": "Square", "mesh": 0}]},
        {"Guid": SQUARE, "Importer": "Mesh", "Settings": {"GenerateLods": False}}, SQUARE_BUFFER)

    def slab(x, y):
        """Two meters of paving: four slabs, each its own shade."""
        if x % 64 < 2 or y % 64 < 2:
            return 92, 86, 78
        shade = (0, 9, -7, 4)[x // 64 + 2 * (y // 64)] + (x * 7 + y * 13) % 5
        return 146 + shade, 138 + shade, 126 + shade
    rows = b"".join(b"\0" + bytes(v for x in range(128) for v in slab(x, y)) for y in range(128))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    folder = ASSETS / "Textures"
    folder.mkdir(parents=True, exist_ok=True)
    (folder / "Paving.png").write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 128, 128, 8, 2, 0, 0, 0)) +
                                        chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))
    write(folder / "Paving.png.crmeta", {"Guid": PAVING, "Importer": "Texture"})


def scene():
    entities = []

    def entity(name, components):
        entities.append({"Id": f"c20d{len(entities) + 1:012x}",
                         "Components": {"Crucible.Scenes.EntityName": {"Value": name}, **components}})

    def place(position, rotation=(0, 0, 0, 1)):
        return {"Crucible.Scenes.LocalTransform": {"Position": list(position), "Rotation": [round(v, 6) for v in rotation],
                                                   "Scale": [1, 1, 1]}}

    def box(size):
        return {"Crucible.Physics.BoxCollider": {"Size": size, "Offset": [0, 0, 0], "Friction": 0.6, "Restitution": 0,
                                                 "IsTrigger": False}}
    entity("Sky", {"Crucible.Render.Sky": {"ZenithColor": [0.16, 0.34, 0.75], "HorizonColor": [0.7, 0.8, 0.9],
                                           "GroundColor": [0.3, 0.28, 0.25], "Intensity": 1, "SunSize": 0.04,
                                           "SunIntensity": 6},
                   "Crucible.Render.AmbientLight": {"SkyColor": [0.42, 0.5, 0.62], "GroundColor": [0.24, 0.22, 0.19],
                                                    "Intensity": 0.8}})
    x, y, z = normalize([0.55, -0.7, 0.45])  # where +Z, which a light shines along, turns to
    entity("Sun", {"Crucible.Render.DirectionalLight": {"Color": [1, 0.93, 0.8], "Intensity": 1.1, "CastsShadows": True,
                                                        "ShadowDistance": 80},
                   **place([0, 10, 0], [c / math.sqrt(2 + 2 * z) for c in (-y, x, 0, 1 + z)])})
    entity("Camera", {"Crucible.Render.Camera": {"Projection": "Perspective", "FieldOfViewY": 1.0, "OrthographicHeight": 0,
                                                 "NearPlane": 0.1, "FarPlane": 1000, "Priority": 0},
                      "Crucible.Audio.AudioListener": {},
                      **place([-20, 1.7, 0], [0, math.sin(math.pi / 4), 0, math.cos(math.pi / 4)])})
    entity("Square", {"Crucible.Scenes.MeshInstance": {"Model": SQUARE, "Mesh": 0, "NoShadows": False}, **place([0, 0, 0])})
    entity("Ground", {**place([0, -0.5, 0]), **box([2 * HALF + 2, 1, 2 * HALF + 2])})
    for i, (center, size) in enumerate(WALLS):
        entity(f"Wall {i + 1}", {**place(center), **box(size)})
    entity("Crowd", {"CrowdBench.CrowdPrefabs": {look: about["prefab"] for look, about in LOOKS.items()}})
    write(ASSETS / "Scenes" / "Crowd.crscene", {"$guid": SCENE, "Entities": entities})
    write(HERE / "Project" / "CrowdBench.crproject",
          {"Name": "CrowdBench", "Official": ["Physics", "CharacterController"], "Plugins": 3,
           "Build": {"Scenes": [SCENE], "Include": []}})


if __name__ == "__main__":
    figures()
    square()
    scene()
