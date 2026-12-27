#!/usr/bin/env python3
"""Makes the Sponza benchmark's scene and project: the building
fetch_sponza.py fetches, the sun, the sky, and the camera. The lamps are the
game's (Project/Code/Lamps.cs).

Standard library only. Run it again after changing it, and commit the output.
"""

import json
import math
import pathlib

HERE = pathlib.Path(__file__).resolve().parent
ID = "5b0a2a00-0193-4000-8000-0000000000"  # and two hex digits; fetch_sponza.py's too
SCENE, MODEL = ID + "01", ID + "10"


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2) + "\n", newline="\n")


def scene():
    entities = []

    def entity(name, components):
        entities.append({"Id": f"5b0a{len(entities) + 1:012x}",
                         "Components": {"Crucible.Scenes.EntityName": {"Value": name}, **components}})

    def place(position, rotation=(0, 0, 0, 1), scale=1):
        return {"Crucible.Scenes.LocalTransform": {"Position": list(position), "Rotation": [round(v, 6) for v in rotation],
                                                   "Scale": [scale] * 3}}
    entity("Sky", {"Crucible.Render.Sky": {"ZenithColor": [0.16, 0.34, 0.75], "HorizonColor": [0.7, 0.8, 0.9],
                                           "GroundColor": [0.3, 0.28, 0.25], "Intensity": 1, "SunSize": 0.04,
                                           "SunIntensity": 6},
                   "Crucible.Render.AmbientLight": {"SkyColor": [0.42, 0.5, 0.62], "GroundColor": [0.24, 0.22, 0.19],
                                                    "Intensity": 0.5}})
    x, y, z = 0.25, -0.93, 0.27  # where +Z, which a light shines along, turns to: into the courtyard
    length = math.sqrt(x * x + y * y + z * z)
    x, y, z = x / length, y / length, z / length
    entity("Sun", {"Crucible.Render.DirectionalLight": {"Color": [1, 0.93, 0.8], "Intensity": 3, "CastsShadows": True,
                                                        "ShadowDistance": 40},
                   **place([0, 20, 0], [c / math.sqrt(2 + 2 * z) for c in (-y, x, 0, 1 + z)])})
    entity("Camera", {"Crucible.Render.Camera": {"Projection": "Perspective", "FieldOfViewY": 1.0, "OrthographicHeight": 0,
                                                 "NearPlane": 0.1, "FarPlane": 200, "Priority": 0},
                      "Crucible.Audio.AudioListener": {},
                      **place([-10, 1.7, 0], [0, math.sin(math.pi / 4), 0, math.cos(math.pi / 4)])})
    # The glTF's own scale, which its one node has.
    entity("Sponza", {"Crucible.Scenes.MeshInstance": {"Model": MODEL, "Mesh": 0, "NoShadows": False},
                      **place([0, 0, 0], scale=0.008)})
    write(HERE / "Project" / "Assets" / "Scenes" / "Sponza.crscene", {"$guid": SCENE, "Entities": entities})
    write(HERE / "Project" / "SponzaBench.crproject",
          {"Name": "SponzaBench", "Official": [], "Plugins": 3, "Build": {"Scenes": [SCENE], "Include": []}})


if __name__ == "__main__":
    scene()
