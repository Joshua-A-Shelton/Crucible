#!/usr/bin/env python3
"""Makes the particle benchmark's project (ADR 0185): its models, textures,
materials, and scene, in samples/EffectsBench/Project/Assets.

  Ground       60 m square, flat
  Pillar       stands among the effects, so particles meet something solid
  Fire, Smoke, Rain, Spark   a square a particle is drawn with, each with a
               material of its own; the game code places them (Project/Code)
  Campfire, Rain, Sparks   the same particles as the Particles plugin's
               effects, played by the game code
  Effects.crscene  a dusk sky, a low sun, a breeze, the camera, the ground,
               14 pillars, EffectModels naming the four squares, and
               EffectAssets the effects

Standard library only. Run it again after changing it, and commit the output.
"""

import json
import math
import pathlib
import struct
import zlib

HERE = pathlib.Path(__file__).resolve().parent
ASSETS = HERE / "Project" / "Assets"
ID = "effec750-0185-4000-8000-0000000000"  # and two digits
SCENE = ID + "01"
NONE = "00000000-0000-0000-0000-000000000000"
MODELS = {name: ID + f"{i + 16:02x}" for i, name in enumerate(["Ground", "Pillar", "Fire", "Smoke", "Rain", "Spark"])}
BUFFERS = {name: ID + f"{i + 48:02x}" for i, name in enumerate(MODELS)}
TEXTURES = {"Soft.png": ID + "50", "Puff.png": ID + "51"}
SHADER = ID + "60"  # Materials/Particle.slang, written by hand
PARTICLES = {
    "Fire": ("GlowingParticle", {"color": [1, 0.34, 0.06, 0.55], "brightness": 2.2}, "Soft.png"),
    "Smoke": ("LitParticle", {"color": [0.5, 0.48, 0.5, 0.22]}, "Puff.png"),
    "Rain": ("GlowingParticle", {"color": [0.6, 0.7, 0.9, 0.3], "brightness": 0.8}, "Soft.png"),
    "Spark": ("GlowingParticle", {"color": [1, 0.85, 0.4, 1], "brightness": 3}, "Soft.png")}
MATERIALS = {name: ID + f"{i + 112:02x}" for i, name in enumerate(PARTICLES)}
# The effects' own, of the Particles plugin's types.
PLUGIN_SHADER = "9a871c1e-0185-4000-8000-000000000001"  # the plugin's Particles.slang
EFFECT_MATERIALS = {
    "FireGlow": ("ParticleUnlit", {"color": [1, 0.75, 0.3, 0.4], "brightness": 2}, "Soft.png"),
    "SoftSmoke": ("ParticleToon", {"color": [0.5, 0.48, 0.5, 0.3]}, "Puff.png"),
    "SparkGlow": ("ParticleUnlit", {"color": [1, 0.85, 0.4, 1], "brightness": 3, "softDistance": 0}, "Soft.png"),
    "RainStreak": ("ParticleUnlit", {"color": [0.6, 0.7, 0.9, 0.3], "brightness": 0.8, "additive": 0,
                                     "softDistance": 0}, "Soft.png")}
MATERIALS |= {name: ID + f"{i + 128:02x}" for i, name in enumerate(EFFECT_MATERIALS)}
EFFECTS = {name: ID + f"{i + 144:02x}" for i, name in enumerate(["Campfire", "Rain", "Sparks"])}


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(data if isinstance(data, str) else json.dumps(data, indent=2) + "\n", newline="\n")


def png(size, alpha):
    """White, with `alpha(x, y)` from -1 to 1 across."""
    at = lambda i: (i + 0.5) / size * 2 - 1
    rows = b"".join(b"\x00" + b"".join(bytes((255, 255, 255, round(255 * min(max(alpha(at(x), at(y)), 0), 1))))
                                       for x in range(size)) for y in range(size))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b""))


def write_model(name, faces, color, material=NONE):
    """faces: [(four corners around, normal)], glTF's way: right-handed, counter-clockwise from the front."""
    corners = [corner for face, _ in faces for corner in face]
    normals = [normal for _, normal in faces for _ in range(4)]
    uvs = [uv for _ in faces for uv in ((0, 1), (1, 1), (1, 0), (0, 0))]
    indices = [base * 4 + i for base in range(len(faces)) for i in (0, 1, 2, 0, 2, 3)]
    flat = lambda rows: [value for row in rows for value in row]
    parts = [struct.pack(f"<{len(corners) * 3}f", *flat(corners)), struct.pack(f"<{len(corners) * 3}f", *flat(normals)),
             struct.pack(f"<{len(corners) * 2}f", *flat(uvs)), struct.pack(f"<{len(indices)}H", *indices)]
    views, offset = [], 0
    for i, part in enumerate(parts):
        views.append({"buffer": 0, "byteOffset": offset, "byteLength": len(part), "target": 34963 if i == 3 else 34962})
        offset += len(part)
    write(ASSETS / "Models" / f"{name}.gltf", {
        "asset": {"version": "2.0", "generator": "Crucible make_effects.py (ADR 0185)"}, "scene": 0,
        "scenes": [{"nodes": [0]}], "nodes": [{"name": name, "mesh": 0}],
        "meshes": [{"name": name, "primitives": [
            {"attributes": {"POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2}, "indices": 3, "material": 0}]}],
        "materials": [{"name": name, "pbrMetallicRoughness": {"baseColorFactor": [*color, 1], "metallicFactor": 0.0,
                                                              "roughnessFactor": 0.9}}],
        "buffers": [{"uri": f"{name}.bin", "byteLength": offset}], "bufferViews": views,
        "accessors": [
            {"bufferView": 0, "componentType": 5126, "count": len(corners), "type": "VEC3",
             "min": [min(c[i] for c in corners) for i in range(3)], "max": [max(c[i] for c in corners) for i in range(3)]},
            {"bufferView": 1, "componentType": 5126, "count": len(corners), "type": "VEC3"},
            {"bufferView": 2, "componentType": 5126, "count": len(corners), "type": "VEC2"},
            {"bufferView": 3, "componentType": 5123, "count": len(indices), "type": "SCALAR"}]})
    (ASSETS / "Models" / f"{name}.bin").write_bytes(b"".join(parts))
    settings = {"GenerateLods": False, **({"Materials": [material]} if material != NONE else {})}
    write(ASSETS / "Models" / f"{name}.gltf.crmeta", {"Guid": MODELS[name], "Importer": "Mesh", "Settings": settings})
    write(ASSETS / "Models" / f"{name}.bin.crmeta", {"Guid": BUFFERS[name], "Importer": ""})


def models():
    write_model("Ground", [([[-30, 0, 30], [30, 0, 30], [30, 0, -30], [-30, 0, -30]], [0, 1, 0])], [0.13, 0.12, 0.11])
    w, h = 0.35, 3
    write_model("Pillar", [
        ([[-w, 0, w], [w, 0, w], [w, h, w], [-w, h, w]], [0, 0, 1]),
        ([[w, 0, -w], [-w, 0, -w], [-w, h, -w], [w, h, -w]], [0, 0, -1]),
        ([[w, 0, w], [w, 0, -w], [w, h, -w], [w, h, w]], [1, 0, 0]),
        ([[-w, 0, -w], [-w, 0, w], [-w, h, w], [-w, h, -w]], [-1, 0, 0]),
        ([[-w, h, w], [w, h, w], [w, h, -w], [-w, h, -w]], [0, 1, 0])], [0.3, 0.27, 0.24])
    # A meter square facing -Z, as a camera's own back does.
    square = [([[0.5, -0.5, 0], [-0.5, -0.5, 0], [-0.5, 0.5, 0], [0.5, 0.5, 0]], [0, 0, -1])]
    for name in PARTICLES:
        write_model(name, square, [1, 1, 1], MATERIALS[name])
    for name, (type_, values, texture) in (PARTICLES | EFFECT_MATERIALS).items():
        own = name in PARTICLES
        write(ASSETS / "Materials" / f"{name}.crmaterial", {
            "$guid": MATERIALS[name], "Shader": SHADER if own else PLUGIN_SHADER, "Type": type_, "AlphaMode": "Blend",
            "DoubleSided": True, "Values": values, "Textures": {"shape" if own else "baseColor": TEXTURES[texture]}})
    write(ASSETS / "Materials" / "Particle.slang.crmeta", {"Guid": SHADER, "Importer": "Shader"})


def effects():
    """Alive at once: a campfire 60 and 40, rain 400, a burst of sparks 40."""
    def write_effect(name, *emitters):
        write(ASSETS / "Effects" / f"{name}.crparticles", {"$guid": EFFECTS[name], "Emitters": list(emitters)})

    write_effect("Campfire", {
        "Name": "Fire", "MaxParticles": 100,
        "Emission": {"Rate": 63},
        "Shape": {"Kind": "Cone", "Radius": 0.35, "Angle": -10},
        "Start": {"Lifetime": [0.7, 1.2], "Speed": [0.9, 1.7], "Size": [0.5, 0.7], "Turn": [0, 360]},
        "OverLife": {"Size": [[0, 0.3], [0.15, 1], [1, 0.2]], "Opacity": [[0, 0], [0.1, 1], [0.6, 0.8], [1, 0]],
                     "Color": [[0, [1, 1, 0.8]], [0.4, [1, 0.65, 0.4]], [1, [0.8, 0.15, 0.08]]]},
        "Forces": {"Turbulence": 0.25, "TurbulenceSize": 0.8, "Wind": 0.05},
        "Look": {"Material": MATERIALS["FireGlow"], "Sorted": False}
    }, {
        "Name": "Smoke", "MaxParticles": 80,
        "Emission": {"Rate": 8},
        "Shape": {"Kind": "Cone", "Radius": 0.2, "Angle": 8},
        "Start": {"Lifetime": [4, 6], "Speed": [1, 1.4], "Size": [2, 2.4], "Turn": [0, 360], "Spin": [-25, 25]},
        "OverLife": {"Size": [[0, 0.2], [1, 1]], "Opacity": [[0, 0], [0.2, 1], [0.6, 0.7], [1, 0]]},
        "Forces": {"Turbulence": 0.3, "TurbulenceSize": 3, "Wind": 0.25},
        "Look": {"Material": MATERIALS["SoftSmoke"]}})
    write_effect("Rain", {
        "Name": "Drops", "MaxParticles": 500,
        "Emission": {"Rate": 444},
        "Shape": {"Kind": "Box", "Size": [36, 0, 36]},
        "Start": {"Lifetime": 0.9, "Speed": -10, "Size": 0.025},
        "Forces": {"Wind": 0.5},
        "Look": {"Material": MATERIALS["RainStreak"], "Facing": "Along", "Stretch": 0.047, "Sorted": False}})
    write_effect("Sparks", {
        "Name": "Sparks", "MaxParticles": 40,
        "Emission": {"Looping": False, "Duration": 0, "Rate": 0, "Bursts": [{"Count": 40}]},
        "Shape": {"Kind": "Cone", "Radius": 0.05, "Angle": 70},
        "Start": {"Lifetime": [0.7, 1.2], "Speed": [2, 6], "Size": [0.03, 0.06]},
        "OverLife": {"Size": [[0, 1], [1, 0]], "Color": [[0, [1, 1, 1]], [1, [1, 0.4, 0.2]]]},
        "Forces": {"Gravity": 1, "Drag": 0.6},
        "Look": {"Material": MATERIALS["SparkGlow"], "Facing": "Along", "Stretch": 0.04, "Sorted": False}})


def textures():
    folder = ASSETS / "Textures"
    folder.mkdir(parents=True, exist_ok=True)
    (folder / "Soft.png").write_bytes(png(64, lambda x, y: (1 - min(math.hypot(x, y), 1)) ** 1.5))

    def puff(x, y):
        lumps = sum(math.exp(-((x - math.cos(a) * 0.38) ** 2 + (y - math.sin(a) * 0.38) ** 2) * 9)
                    for a in (0.3, 1.7, 2.6, 3.9, 5.2))
        return (0.35 + 0.65 * lumps) * max(1 - math.hypot(x, y) ** 2, 0)
    (folder / "Puff.png").write_bytes(png(64, puff))
    for texture, guid in TEXTURES.items():
        write(folder / f"{texture}.crmeta", {"Guid": guid, "Importer": "Texture"})


def facing(direction):
    """The rotation that turns +Z to face `direction`."""
    x, y, z = (v / math.sqrt(sum(c * c for c in direction)) for v in direction)
    yaw, pitch = math.atan2(x, z) / 2, -math.asin(y) / 2
    cy, sy, cp, sp = math.cos(yaw), math.sin(yaw), math.cos(pitch), math.sin(pitch)
    return [cy * sp, sy * cp, -sy * sp, cy * cp]


def scene():
    entities = []

    def entity(name, components):
        entities.append({"Id": f"effe{len(entities) + 1:012x}",
                         "Components": {"Crucible.Scenes.EntityName": {"Value": name}, **components}})

    def transform(position, rotation=(0, 0, 0, 1), scale=1.0):
        return {"Crucible.Scenes.LocalTransform": {"Position": [round(v, 4) + 0.0 for v in position],
                                                   "Rotation": [round(v, 6) + 0.0 for v in rotation],
                                                   "Scale": [round(scale, 4)] * 3}}

    def mesh(model):
        return {"Crucible.Scenes.MeshInstance": {"Model": MODELS[model], "Mesh": 0, "NoShadows": False}}

    entity("Sky", {"Crucible.Render.Sky": {"ZenithColor": [0.03, 0.05, 0.14], "HorizonColor": [0.35, 0.2, 0.18],
                                           "GroundColor": [0.05, 0.05, 0.06], "Intensity": 1, "SunSize": 0.03,
                                           "SunIntensity": 2},
                   "Crucible.Render.AmbientLight": {"SkyColor": [0.2, 0.22, 0.34], "GroundColor": [0.12, 0.1, 0.1],
                                                    "Intensity": 0.8}})
    entity("Sun", {"Crucible.Render.DirectionalLight": {"Color": [1, 0.6, 0.4], "Intensity": 0.8,
                                                        "CastsShadows": True, "ShadowDistance": 60},
                   **transform([0, 10, 0], facing([0.6, -0.35, 0.5]))})
    entity("Camera", {"Crucible.Render.Camera": {"Projection": "Perspective", "FieldOfViewY": 1.0,
                                                 "OrthographicHeight": 0, "NearPlane": 0.1, "FarPlane": 500,
                                                 "Priority": 0},
                      "Crucible.Audio.AudioListener": {},
                      **transform([0, 5, -21], facing([0, -0.17, 1]))})
    entity("Ground", {**mesh("Ground"), **transform([0, 0, 0])})
    entity("Effects", {"EffectsBench.EffectModels": {name: MODELS[name] for name in PARTICLES},
                       "EffectsBench.EffectAssets": EFFECTS})
    entity("Wind", {"Crucible.Render.Wind": {"Direction": [1, 0, 0.4], "Speed": 2, "Gusts": 0.4, "GustLength": 12}})
    for i in range(14):
        r, a = 3.1 * math.sqrt(i + 1.5), i * 2.39996 + 1.1
        entity(f"Pillar {i + 1}", {**mesh("Pillar"), **transform([r * math.cos(a), 0, r * math.sin(a)],
                                                                 [0, math.sin(a), 0, math.cos(a)], 0.6 + i % 3 * 0.25)})
    body = ",\n    ".join(json.dumps(e) for e in entities)
    write(ASSETS / "Scenes" / "Effects.crscene",
          f'{{\n  "$guid": "{SCENE}",\n  "Entities": [\n    {body}\n  ]\n}}\n')
    write(HERE / "Project" / "EffectsBench.crproject",
          {"Name": "EffectsBench", "Official": ["Particles"], "Plugins": 3, "Build": {"Scenes": [SCENE], "Include": []}})


if __name__ == "__main__":
    textures()
    models()
    effects()
    scene()
