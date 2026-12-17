"""Assemble one streamed fishing scene from the author's scene and local 25034 services.

Only the user's own client is an input. No globalgamemanagers edits, scene
slots, scene-to-scene references, or per-map routing tables are produced.
Run with the framework's isolated UnityPy runtime. Output is a private cache,
never an input to the pack builder or a distributable mod.
"""
from __future__ import annotations

import hashlib
import json
import math
import re
import struct
import sys
from pathlib import Path

import UnityPy

# Validated serialized layouts for this Windows player. Fail closed on changes;
# the byte offsets for script properties below are version-specific.
LAYOUT = {
    "globalgamemanagers.assets": "33b8d37083c8a8a334ee0b730ed580e0f5679e905bd12f0777936d1cf1d48db7",
    "level5": "ef1850aaf09980401396e73e4fb1e6594af08ed22fc96d6f970071c2dc7353de",
}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def local_metadata(folder, name):
    raw = (folder / name).read_bytes()
    require(hashlib.sha256(raw).hexdigest() == LAYOUT[name], "Unsupported 25034 layout: " + name)
    file, = UnityPy.load(raw).files.values()
    return file


def text(value):
    data = value.encode("utf-8")
    return struct.pack("<I", len(data)) + data + bytes(-len(data) % 4)


def vector(t, x, y, z):
    t.x, t.y, t.z = x, y, z


def position(t, x, y, z, sx=1, sz=1):
    vector(t.m_LocalRotation, 0, 0, 0)
    t.m_LocalRotation.w = 1
    vector(t.m_LocalPosition, x, y, z)
    vector(t.m_LocalScale, sx, 1, sz)


def bounds(request):
    x, z, width, height = request["bounds"]
    px, py, pz = request["spawn"]
    require(all(type(v) in (float, int) and math.isfinite(v)
                for v in (x, z, width, height, px, py, pz)), "Non-finite layout")
    require(0 < width <= 5000 and 0 < height <= 5000 and
            abs(px - x) <= width / 2 and abs(pz - z) <= height / 2 and -500 <= py <= 1000,
            "Spawn outside water bounds")
    return x, z, width, height


def services(folder, request, terrain_id):
    """Read only the component graph for the player's common controllers.

    The file supplying the serialized script layout is never loaded as a
    gameplay scene. Scenery, terrain, stock region data, lights, spawn
    choices, shops and cached shore/depth geometry are all excluded.
    """
    x, z, width, height = bounds(request)
    key = request["key"]
    scripts = local_metadata(folder, "globalgamemanagers.assets")
    names = {i: obj.read().m_ClassName for i, obj in scripts.objects.items()
             if obj.type.name == "MonoScript"}
    local = local_metadata(folder, "level5")
    transforms = {i: obj.read() for i, obj in local.objects.items() if obj.type.name == "Transform"}
    nodes = {i: local.objects[t.m_GameObject.path_id].read() for i, t in transforms.items()}

    def find(name, parent=None):
        result, = (i for i, node in nodes.items() if node.m_Name == name and
                   (parent is None or transforms[i].m_Father.path_id == parent))
        return result

    def subtree(i):
        yield i
        for child in transforms[i].m_Children:
            yield from subtree(child.path_id)

    def kind(component):
        if component.type.name != "MonoBehaviour":
            return component.type.name
        script_file, script_id = struct.unpack_from("<iq", component.get_raw_data(), 16)
        return names.get(script_id) if script_file == 1 else None

    def components(i):
        return (local.objects[ref.component.path_id] for ref in nodes[i].m_Component)

    def single(name, group):
        component, = (obj for i in group for obj in components(i) if kind(obj) == name)
        return component

    core, = (i for i, t in transforms.items() if not t.m_Father.path_id and
             any(kind(obj) == "GameCorePrefabController" for obj in components(i)))
    fishing = find("__FishingLocations", core)
    landing = find("base", fishing)
    water = find("_WATER", core)
    selected = {core, fishing, find("LocationsController"), find("NavLocations"),
                *subtree(landing), *subtree(find("__RF4", core)), *subtree(water)}
    area = {find("water_bounds1"), find("waterbody_bounds")}
    selected = {i for i in selected if i in area or not
                nodes[i].m_Name.startswith(("water_bounds", "waterbody_bounds"))}
    objects = {k for i in selected for k in
               [transforms[i].m_GameObject.path_id, *(c.path_id for c in components(i))]}
    local.objects = {k: obj for k, obj in local.objects.items() if k in objects}
    require(not any(obj.type.name in {"Terrain", "TerrainData", "Mesh", "Texture2D", "Material"}
                    for obj in local.objects.values()), "Unexpected service graph")

    position(transforms[core], 0, 0, 0)
    position(transforms[fishing], 0, 0, 0)
    position(transforms[landing], *request["spawn"])
    position(transforms[find("__spawn", landing)], 0, 0, 0)
    for i in area | {find("DepthCache")}:
        position(transforms[i], 0, 0, 0, width, height)
    ocean = next(i for i in selected if any(kind(c) == "OceanRenderer" for c in components(i)))
    simple = find("p_water2")
    for i in (ocean, simple):
        position(transforms[i], x, 0, z)
        collider = single("BoxCollider", [i]).read()
        vector(collider.m_Size, width, 50, height)
        vector(collider.m_Center, 0, -25, 0)
        collider.save()
    for i in selected:
        node = transforms[i]
        node.m_Children = [p for p in node.m_Children if p.path_id in selected]
        require(node.m_Father.path_id in selected | {0}, "Detached service")
        node.save()
    surface = find("water_mesh_01_2")
    for i, name in ((core, key + "_root"), (ocean, "OFCM Ocean"), (surface, "OFCM Surface")):
        nodes[i].m_Name = name
        nodes[i].save()
    mesh = single("MeshFilter", [surface]).read()
    mesh.m_Mesh.m_FileID = mesh.m_Mesh.m_PathID = 0
    mesh.save()
    for obj in local.objects.values():
        if obj.type.name == "MeshRenderer":
            renderer = obj.read()
            renderer.m_StaticBatchInfo.firstSubMesh = renderer.m_StaticBatchInfo.subMeshCount = 0
            renderer.m_StaticBatchRoot.m_FileID = renderer.m_StaticBatchRoot.m_PathID = 0
            renderer.save()

    # In this layout a MonoBehaviour starts with its object + script
    # references and enabled/name fields. All offsets are in the unedited
    # representation and guarded by the layout hash above.
    navigation = single("NavigationLocationController", selected)
    settings = single("FishingSceneSettings", selected)
    raw = bytearray(settings.get_raw_data())
    for offset, value in ((64, z - height / 2), (116, x - width / 2), (180, height), (196, width)):
        struct.pack_into("<f", raw, offset, value)
    struct.pack_into("<iq", raw, 144, 0, navigation.path_id)
    struct.pack_into("<iq", raw, 168, 0, terrain_id)
    struct.pack_into("<iq", raw, 184, 0, 0)
    settings.set_raw_data(bytes(raw[:44]) + text(key) + raw[64:])
    locations = single("LocationController", selected)
    raw = locations.get_raw_data()
    locations.set_raw_data(raw[:48] + struct.pack("<I", 1) + text("base") +
                           struct.pack("<9f", max(width, height), 1, 0, 0, 1, x, 0, z, 1) + raw[-4:])
    navigation.set_raw_data(navigation.get_raw_data()[:56] + struct.pack("<I", 1) +
                            text(key) + struct.pack("<4f", x, width, z, height))
    cache = single("OceanDepthCache", selected)
    raw = cache.get_raw_data()
    cache.set_raw_data(raw[:68] + bytes(12) + raw[80:])
    return local


def remap(node, assets, local_ids, shared_index, default_index, offset):
    if isinstance(node, (tuple, list)):
        children = node
    elif isinstance(node, dict):
        if "m_FileID" in node and "m_PathID" in node:
            file, obj = node["m_FileID"], node["m_PathID"]
            if file == 0:
                if obj:
                    require(obj in local_ids, "Missing local object")
                    node["m_PathID"] += offset
            elif file == 1:
                require(obj in assets, "Missing shared object")
                node["m_FileID"] = shared_index
            elif file == 2:
                node["m_FileID"] = default_index
            else:
                raise ValueError("Foreign scene reference")
            return
        children = node.values()
    else:
        return
    for child in children:
        remap(child, assets, local_ids, shared_index, default_index, offset)


def assemble(folder, source, request):
    key, path = request["key"], request["path"]
    require(re.fullmatch(r"level_[A-Za-z0-9_-]{1,90}", key) and path.startswith("Assets/") and
            path.endswith("/" + key + ".unity") and ".." not in path.split("/"), "Invalid scene key")
    require(hashlib.sha256(source).hexdigest() == request["sha256"], "Source bundle changed")
    archive, = UnityPy.load(source).files.values()
    shared, scene = archive.files.values()
    header, = (v.read_typetree() for v in shared.objects.values() if v.type.name == "AssetBundle")
    require(header["m_IsStreamedSceneAssetBundle"] and [k for k, _ in header["m_Container"]] == [path],
            "Expected exactly the declared streamed scene")
    require(scene.name == "BuildPlayer-" + key and scene._enable_type_tree and
            len(scene.externals) == 2 and scene.externals[0].path.endswith("/" + shared.name) and
            scene.externals[1].path == "Library/unity default resources", "Unsupported scene dependencies")
    require(not any(v.type.name in {"MonoBehaviour", "MonoScript"} for sf in (shared, scene)
                    for v in sf.objects.values()), "Expected a declarative scene without scripts")
    terrain, = (k for k, v in scene.objects.items() if v.type.name == "Terrain")
    offset = 100_000
    output = services(folder, request, terrain + offset)
    require(max(output.objects) < offset and min(scene.objects) > 0 and
            max(scene.objects) < 2**63 - offset, "Scene object range")
    default, = (i for i, dep in enumerate(output.externals, 1) if dep.path == scene.externals[1].path)
    output.externals.append(scene.externals[0])
    types = {(t.class_id, t.old_type_hash): i for i, t in enumerate(output.types)}
    for k, obj in scene.objects.items():
        tree = obj.read_typetree()
        remap(tree, shared.objects, scene.objects, len(output.externals), default, offset)
        obj.save_typetree(tree)
        obj.path_id = k + offset
        item = obj.serialized_type
        identity = (item.class_id, item.old_type_hash)
        if identity not in types:
            types[identity] = len(output.types)
            output.types.append(item)
        obj.type_id = types[identity]
        output.objects[obj.path_id] = obj
    output.name, output.flags = scene.name, scene.flags
    archive.files[scene.name] = output
    return archive.save(packer="none")


def main():
    inputs = json.load(sys.stdin)
    compiled = assemble(Path(inputs["player"]), Path(inputs["source"]).read_bytes(), inputs)
    with Path(inputs["output"]).open("xb") as stream:
        stream.write(compiled)
    print(hashlib.sha256(compiled).hexdigest())


if __name__ == "__main__":
    if sys.argv[1:] == ["--check-runtime"]:
        print("OFCM water scene runtime ready")
    else:
        main()
