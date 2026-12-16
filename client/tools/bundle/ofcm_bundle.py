#!/usr/bin/env python3
"""OFCM AssetBundle inspection and validation."""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from collections import Counter
from pathlib import Path
from typing import Any, Iterator

try:
    import UnityPy
except ImportError:
    print("UnityPy is required. Install tools/bundle/requirements.txt.", file=sys.stderr)
    raise


def scoped_name(owner: str, local: str) -> str:
    if not re.fullmatch(r"[a-z0-9._-]{3,128}", owner) or not re.fullmatch(r"[a-z0-9_]{1,74}", local):
        raise ValueError("Expected a Mod ID and 1-74 lowercase letters, digits or underscores")
    return f"ofcm_{hashlib.sha256(owner.encode()).hexdigest()[:16]}_{local}"


def allocation(owner: str, local: str) -> dict:
    name = scoped_name(owner, local)
    digest = hashlib.sha256(f"ofcm.pathid.v1/{owner}/{local}".encode()).digest()
    path_id = (int.from_bytes(digest[:8], "little") & ((1 << 63) - 1)) or 1
    return {"name": name, "assetPath": f"assets/ofcm/{owner}/{local}", "pathId": str(path_id),
            "cabName": "CAB-" + hashlib.sha256(name.encode()).hexdigest()[:32]}


def bundle_identity(name: str, files: list[str]) -> dict[str, str]:
    """Use actual serialized file names, excluding streamed companion files."""
    cabs = sorted({file for file in files if file.lower().startswith("cab-")
                   and not file.lower().endswith((".ress", ".resource"))})
    if any("," in file for file in cabs):
        raise ValueError("CAB names cannot contain commas")
    result = {"bundleName": name} if name else {}
    if cabs:
        result["cabNames"] = ",".join(cabs)
    return result


def relative_bundle_path(value: str) -> str:
    relative = value.replace("\\", "/")
    if not relative or ":" in relative or any(p in ("", ".", "..") for p in relative.split("/")):
        raise ValueError("Expected a Mod-relative bundle path")
    return relative


def asset_index(bundle: Path):
    env = UnityPy.load(str(bundle))
    files = list(env.files.values())
    if len(files) != 1 or not hasattr(files[0], "files"):
        raise ValueError("Expected one Unity AssetBundle")
    indexes = [obj.read_typetree() for obj in env.objects if obj.type.name == "AssetBundle"]
    if len(indexes) != 1:
        raise ValueError("Expected one AssetBundle metadata object")
    index = indexes[0]
    identity = bundle_identity(index.get("m_AssetBundleName") or index.get("m_Name"), list(files[0].files))
    return env.container, {**identity, "sha256": sha256_file(bundle)}


GAME_CABS = {
    "baits": "CAB-10b56bc94526f085df719ac200d70d1c",
    "lures": "CAB-641ebba920ce47ca0fc480aff4dad9f6",
}


GEAR_KINDS = ("rod", "reel", "line", "float", "hook", "rodBlank", "rodGrip", "rodRingSet", "reelSpool",
              "bait", "lure", "spinnerLure", "boat", "boatEngine")


def transform_path(path: str) -> str:
    if path != "." and ("\\" in path or any(not part or part != part.strip() or part in (".", "..")
                                           or any(ord(ch) < 32 or 127 <= ord(ch) <= 159 for ch in part)
                                           for part in path.split("/"))):
        raise ValueError(f"Expected a relative transform path, got {path!r}")
    return path


def typed_asset(container, asset_path: str, expected: str):
    # ContainerHelper indexing drops subassets with the same path. Match LoadAsset<T>.
    matches = [obj for path, ref in container.items() if path == asset_path
               and (obj := ref.deref()).type.name == expected]
    if len(matches) != 1:
        raise ValueError(f"Expected one {expected} for {asset_path}, found {len(matches)}")
    return matches[0]


def hint_root_script(obj, path: str, role: str) -> None:
    # The client uses GetComponent on the root. A Mod can still supply it at runtime.
    try:
        for pair in obj.read_typetree()["m_Component"]:
            ref = pair["component"]
            if ref["m_FileID"] != 0:
                return
            component = obj.assets_file.objects.get(ref["m_PathID"])
            if component is None or component.type.name in ("MonoBehaviour", "UnknownType"):
                return
    except Exception:
        # An unreadable or unfamiliar component layout is inconclusive.
        return
    print(f"ofcm-bundle: {role} {path!r} has no MonoBehaviour on its root; "
          "check the runtime component binding.", file=sys.stderr)


def gear_assets(owner: str, local: str, bundle: Path, bundle_file: str, kind: str, item: dict,
                model: str, icon: str | None = None, material: str | None = None, *,
                brand_bundle: str | None = None, game_bundle: str | None = None, material_renderer: str | None = None,
                material_slot: int | None = None, mounts: list[str] | None = None,
                texture: str | None = None, texture_property: str | None = None) -> dict:
    """Bind an existing item configuration without rewriting a published identity."""
    scoped_name(owner, local)
    relative = relative_bundle_path(bundle_file)
    if kind not in GEAR_KINDS:
        raise ValueError(f"Unsupported gear kind: {kind}")
    if not isinstance(item, dict) or item.get("kind", "item") != "item":
        raise ValueError("Expected one item object")
    item_id = item.get("id")
    if not isinstance(item_id, str) or not item_id.startswith(owner + ".") or not item_id[len(owner)+1:].strip():
        raise ValueError(f"Expected an item ID under {owner}.")
    system_id = item.get("systemId")
    if not isinstance(system_id, str) or not system_id.strip() or type(item.get("categoryId")) is not int:
        raise ValueError("Expected item systemId and integer categoryId")
    if system_id.strip().startswith("@"):
        scoped_name(owner, system_id.strip()[1:])
    refs = item.get("assetIds", [])
    if not isinstance(refs, list) or any(not isinstance(r, str) or not r.strip() for r in refs):
        raise ValueError("Expected item.assetIds to be an array of content IDs")
    if not model.lower().endswith(".prefab"):
        raise ValueError("Expected a .prefab model path")
    bindings = {}
    if brand_bundle is not None:
        prefix = {"rod": "rods", "rodBlank": "rods", "rodGrip": "rods",
                  "reel": "reels", "reelSpool": "reels", "lure": "lures", "spinnerLure": "lures"}.get(kind)
        if not prefix or not re.fullmatch(prefix + "_[a-z0-9_]+", brand_bundle):
            raise ValueError(f"Invalid brand bundle {brand_bundle} for {kind}")
        bindings["brandBundle"] = brand_bundle
    if texture is not None or texture_property is not None:
        if (not texture or not texture_property or not material_renderer or texture_property != texture_property.strip()
                or any(ord(ch) < 32 or 127 <= ord(ch) <= 159 for ch in texture_property)):
            raise ValueError("A skin requires --texture, --texture-property and --material-renderer")
        bindings["textureProperty"] = texture_property
    if material_renderer is not None:
        if not material and not texture:
            raise ValueError("--material-renderer requires --material or --texture")
        bindings["materialRenderer"] = transform_path(material_renderer)
    if material_slot is not None:
        if material_renderer is None or not 0 <= material_slot <= 2147483647:
            raise ValueError("--material-slot requires --material-renderer and a non-negative Int32")
        bindings["materialSlot"] = str(material_slot)
    parts = {}
    for mount in mounts or []:
        part, sep, path = mount.partition("=")
        if kind not in ("rod", "reel", "boat") or not sep or not part.startswith(owner + ".") or part == item_id or (
                not part[len(owner)+1:].strip() or part in parts or path in parts.values()):
            raise ValueError(f"Invalid or duplicate mount {mount}, expected a local part item ID and unique socket")
        parts[part] = transform_path(path)
    container, identity = asset_index(bundle)
    if game_bundle is not None:
        if game_bundle != {"bait": "baits", "lure": "lures", "spinnerLure": "lures"}.get(kind):
            raise ValueError(f"Invalid game bundle {game_bundle} for {kind}")
        if not identity.get("bundleName") or not identity.get("cabNames"):
            raise ValueError("Expected bundle and CAB names when referencing original assets")
        identity = {**identity, "gameBundle": game_bundle}
    gear_id = f"{owner}.gear.{local}"
    entries = []
    for role, path, types in (("model", model, ("GameObject",)), ("icon", icon, ("Sprite", "Texture2D")),
                              ("material", material, ("Material",)), ("texture", texture, ("Texture2D",))):
        if path is None:
            continue
        if path not in container:
            raise ValueError(f"Missing {role} path: {path}")
        obj = typed_asset(container, path, types[0]) if role == "texture" else container[path].deref()
        if obj.type.name not in types:
            raise ValueError(f"Expected {' or '.join(types)} for {path}, got {obj.type.name}")
        if game_bundle is not None:
            cab = GAME_CABS[game_bundle]
            expected = f"archive:/{cab}/{cab}"
            if expected not in {ref.path for ref in obj.assets_file.externals}:
                raise ValueError(f"Missing external reference to original {game_bundle} in {path}")
            if identity["bundleName"].lower() in GAME_CABS or set(identity["cabNames"].lower().split(",")) & {
                    name.lower() for name in GAME_CABS.values()}:
                raise ValueError("A Mod cannot reuse original bundle or CAB names")
        if role == "model":
            hint_root_script(obj, path, kind)
        key = f"{gear_id}.{role}"
        bindings[role + "AssetId"] = key
        entries.append({"id": key, "kind": "asset", "assetKind": "Item" + role.title(),
                        "bundleFile": relative, "assetPath": path,
                        "properties": {**identity, "unityVersion": obj.assets_file.unity_version}})
    generated_ids = [row["id"] for row in entries]
    if item_id in (gear_id, *generated_ids):
        raise ValueError(f"Generated gear content conflicts with item ID {item_id}")
    bound = {**item, "assetIds": list(dict.fromkeys([*refs, *generated_ids]))}
    gear = {"id": gear_id, "kind": "gear", "gearKind": kind, "displayName": item.get("displayName") or item_id,
            "item": bound, "properties": bindings}
    if parts:
        gear["componentItemIds"] = list(parts)
        bindings.update({"mount." + part: path for part, path in parts.items()})
    entries.append(gear)
    return {"content": entries}


MEDIA_TARGETS = {
    "audioSource": ("AudioClip", "AudioClip"),
    "image": ("UiSprite", "Sprite"),
    "rawImage": ("UiTexture", "Texture2D"),
}


def scene_media(owner: str, local: str, bundle: Path, bundle_file: str, target: str, anchor: str,
                asset_path: str, *, play_on_enter: bool = False, loop: bool | None = None) -> dict:
    """Emit a reusable asset definition and a map-local binding, without copying a map."""
    scoped_name(owner, local)
    if target not in MEDIA_TARGETS or transform_path(anchor) == ".":
        raise ValueError("Expected a supported component and a path from a scene root")
    if target != "audioSource" and (play_on_enter or loop is not None):
        raise ValueError("Only audioSource accepts --play-on-enter and --loop/--no-loop")
    relative = relative_bundle_path(bundle_file)
    container, identity = asset_index(bundle)
    kind, expected = MEDIA_TARGETS[target]
    obj = typed_asset(container, asset_path, expected)
    asset_id = f"{owner}.media.{local}"
    asset = {"id": asset_id, "kind": "asset", "assetKind": kind, "bundleFile": relative,
             "assetPath": asset_path, "properties": {**identity, "unityVersion": obj.assets_file.unity_version}}
    binding = {"id": asset_id, "assetId": asset_id, "anchorPath": anchor, "target": target}
    if play_on_enter:
        binding["playOnEnter"] = True
    if loop is not None:
        binding["loop"] = loop
    return {"content": [asset], "sceneMedia": [binding]}


def fish_assets(owner: str, local: str, bundle: Path, bundle_file: str, family: str, model: str) -> dict:
    """Generate model declarations after the author has exported the scoped prefabs."""
    key = scoped_name(owner, local)
    relative = relative_bundle_path(bundle_file)
    if family.casefold() == model.casefold():
        raise ValueError("Family and model prefabs must differ")
    container, identity = asset_index(bundle)
    entries = []
    for role, path in (("family", family), ("model", model)):
        if path not in container:
            raise ValueError(f"Missing {role} prefab: {path}")
        obj = container[path].deref()
        if obj.type.name != "GameObject":
            raise ValueError(f"Expected a GameObject for {path}")
        hint_root_script(obj, path, "FishFamilyAsset" if role == "family" else "FishAsset")
        entries.append({
            "id": f"{owner}.fish.{local}.{role}", "kind": "asset", "assetKind": "FishModel",
            "bundleFile": relative, "assetPath": path,
            "properties": {**identity, "fishRole": role, "unityVersion": obj.assets_file.unity_version},
        })
    return {"fishKey": key, "modelAssetIds": [entry["id"] for entry in entries], "content": entries}


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def read_attr(value: Any, *names: str, default: Any = None) -> Any:
    for name in names:
        if hasattr(value, name):
            try:
                return getattr(value, name)
            except Exception:
                pass
    if isinstance(value, dict):
        for name in names:
            if name in value:
                return value[name]
    return default


def container_entries(bundle_data: Any) -> list[str]:
    container = read_attr(bundle_data, "m_Container", default=[]) or []
    out: list[str] = []
    for entry in container:
        if isinstance(entry, (tuple, list)) and entry:
            out.append(str(entry[0]))
            continue
        name = read_attr(entry, "first", "key", "name", default=None)
        if name is not None:
            out.append(str(name))
    return out


def dependency_names(bundle_data: Any) -> list[str]:
    dependencies = read_attr(bundle_data, "m_Dependencies", default=[]) or []
    out: list[str] = []
    for dependency in dependencies:
        if isinstance(dependency, str):
            out.append(dependency)
            continue
        name = read_attr(dependency, "m_Name", "name", "first", default=None)
        if name is not None:
            out.append(str(name))
    return out


def extract_pptr(value: Any) -> tuple[int | None, int | None]:
    if value is None:
        return None, None
    if isinstance(value, dict):
        file_id = read_attr(value, "m_FileID", "fileID")
        path_id = read_attr(value, "m_PathID", "pathID")
    else:
        file_id = read_attr(value, "m_FileID", "fileID", "file_id")
        path_id = read_attr(value, "m_PathID", "pathID", "path_id")
    try:
        return (None if file_id is None else int(file_id), None if path_id is None else int(path_id))
    except (TypeError, ValueError):
        return None, None


def iter_pptrs(value: Any, path: str = "$") -> Iterator[tuple[int | None, int | None, str]]:
    if isinstance(value, dict):
        if ("m_FileID" in value or "fileID" in value) and (
            "m_PathID" in value or "pathID" in value
        ):
            file_id, path_id = extract_pptr(value)
            yield file_id, path_id, path
        for key, item in value.items():
            yield from iter_pptrs(item, f"{path}.{key}")
    elif isinstance(value, (list, tuple)):
        for index, item in enumerate(value):
            yield from iter_pptrs(item, f"{path}[{index}]")


def bundle_file_reports(env: Any) -> list[dict[str, Any]]:
    reports: list[dict[str, Any]] = []
    for entry in env.files.values():
        if not hasattr(entry, "signature") or not hasattr(entry, "files"):
            continue
        data_flags = read_attr(entry, "dataflags", default=0)
        try:
            data_flags = int(data_flags)
        except (TypeError, ValueError):
            data_flags = 0
        reports.append({
            "name": str(read_attr(entry, "name", default="")),
            "signature": str(read_attr(entry, "signature", default="")),
            "format_version": int(read_attr(entry, "version", default=0) or 0),
            "player_version": str(read_attr(entry, "version_player", default="")),
            "unity_version": str(read_attr(entry, "version_engine", default="")),
            "data_flags": data_flags,
            "serialized_files": sorted(str(name) for name in getattr(entry, "files", {})),
        })
    return reports


def discover_unity_version(env: Any, files: list[dict[str, Any]]) -> str | None:
    for file_report in files:
        version = file_report.get("unity_version")
        if version:
            return version
    for entry in env.files.values():
        nested = getattr(entry, "files", {})
        if not isinstance(nested, dict):
            continue
        for serialized in nested.values():
            version = read_attr(serialized, "unity_version", "version_engine", default=None)
            if isinstance(version, str) and version.strip():
                return version.strip()
    return None


def inspect_bundle(path: Path) -> dict[str, Any]:
    if not path.is_file():
        raise FileNotFoundError(path)
    env = UnityPy.load(str(path))
    objects = list(env.objects)
    types = Counter(obj.type.name for obj in objects)
    files = bundle_file_reports(env)
    unity_version = discover_unity_version(env, files)

    path_ids_by_file: dict[str, set[int]] = {}
    for obj in objects:
        serialized_name = str(read_attr(obj.assets_file, "name", default=""))
        path_ids_by_file.setdefault(serialized_name, set()).add(int(obj.path_id))

    asset_bundles: list[dict[str, Any]] = []
    read_errors: list[str] = []
    mesh_issues: list[str] = []
    pptr_issues: list[str] = []
    pptr_count = 0
    external_pptr_count = 0

    for obj in objects:
        serialized_name = str(read_attr(obj.assets_file, "name", default=""))
        try:
            data = obj.read()
        except Exception as exc:
            read_errors.append(f"{obj.type.name}:{obj.path_id}: {exc}")
            continue

        if obj.type.name == "AssetBundle":
            asset_bundles.append({
                "path_id": int(obj.path_id),
                "serialized_file": serialized_name,
                "name": read_attr(data, "m_Name", "name", default=""),
                "asset_bundle_name": read_attr(data, "m_AssetBundleName", default=""),
                "container": container_entries(data),
                "native_dependencies": dependency_names(data),
                "is_streamed_scene": bool(read_attr(data, "m_IsStreamedSceneAssetBundle", default=False)),
            })

        if obj.type.name == "Mesh":
            issue = validate_mesh(data, obj.path_id)
            if issue:
                mesh_issues.append(issue)

        try:
            typetree = obj.read_typetree()
        except Exception:
            continue
        local_path_ids = path_ids_by_file.get(serialized_name, set())
        for file_id, path_id, pptr_path in iter_pptrs(typetree):
            if not path_id:
                continue
            # Shader.m_Dependencies uses a special Unity-side reference list whose
            # entries do not necessarily resolve to SerializedFile objects.
            if obj.type.name == "Shader" and ".m_Dependencies" in pptr_path:
                continue
            pptr_count += 1
            if file_id not in (None, 0):
                external_pptr_count += 1
                continue
            if path_id not in local_path_ids:
                issue = f"{obj.type.name}:{obj.path_id}: missing local PPtr {path_id} at {pptr_path} in {serialized_name or '<unknown>'}"
                if issue not in pptr_issues:
                    pptr_issues.append(issue)

    container_targets_missing: list[str] = []
    for bundle in asset_bundles:
        serialized_name = bundle["serialized_file"]
        local_path_ids = path_ids_by_file.get(serialized_name, set())
        for obj in objects:
            if obj.type.name != "AssetBundle" or int(obj.path_id) != bundle["path_id"]:
                continue
            raw = obj.read()
            container = read_attr(raw, "m_Container", default=[]) or []
            for entry in container:
                asset_pptr = read_attr(entry, "second", "value", default=None)
                if asset_pptr is None and isinstance(entry, (tuple, list)) and len(entry) > 1:
                    asset_pptr = entry[1]
                file_id, path_id = extract_pptr(asset_pptr)
                if path_id is None or file_id not in (None, 0):
                    continue
                if path_id not in local_path_ids:
                    container_targets_missing.append(
                        f"{bundle['name']}:{path_id} in {serialized_name or '<unknown>'}"
                    )

    return {
        "path": str(path.resolve()),
        "size": path.stat().st_size,
        "sha256": sha256_file(path),
        "unity_version": unity_version,
        "object_count": len(objects),
        "types": dict(sorted(types.items())),
        "bundle_files": files,
        "asset_bundles": asset_bundles,
        "pptr_count": pptr_count,
        "external_pptr_count": external_pptr_count,
        "pptr_issues": pptr_issues,
        "read_errors": read_errors,
        "mesh_issues": mesh_issues,
        "container_targets_missing": container_targets_missing,
    }


def validate_mesh(data: Any, path_id: int) -> str | None:
    raw_index = read_attr(data, "m_IndexBuffer", "indexBuffer", default=None)
    submeshes = read_attr(data, "m_SubMeshes", "subMeshes", default=None) or []
    if raw_index is None or not submeshes:
        return None
    try:
        index_count = sum(
            int(read_attr(submesh, "m_IndexCount", "indexCount", default=0) or 0)
            for submesh in submeshes
        )
        index_format = read_attr(data, "m_IndexFormat", "indexFormat", default=0)
        index_size = 4 if int(index_format) == 1 else 2
        actual = len(bytes(raw_index))
        expected = index_count * index_size
        if expected and actual != expected:
            return f"Mesh:{path_id}: index bytes {actual} != expected {expected} ({index_count} indices x {index_size})"
    except Exception:
        return None
    return None


def validate_report(report: dict[str, Any], allow_monobehaviour: bool) -> list[str]:
    errors: list[str] = []
    read_errors = report["read_errors"]
    if allow_monobehaviour:
        # Stripped IL2CPP scene bundles intentionally omit the managed type tree.
        # Unity resolves those fields from the game's global metadata at runtime,
        # so read failures scoped to MonoBehaviour bodies are not structural errors.
        read_errors = [
            item for item in read_errors
            if not item.startswith("MonoBehaviour:")
        ]
    if read_errors:
        errors.extend("read error: " + item for item in read_errors[:20])
    if report["mesh_issues"]:
        errors.extend(report["mesh_issues"][:20])
    if report["pptr_issues"]:
        errors.extend(report["pptr_issues"][:20])
    if report["container_targets_missing"]:
        errors.extend("missing container target: " + item for item in report["container_targets_missing"][:20])
    if not report["unity_version"]:
        errors.append("serialized file Unity version is missing or unreadable")
    if not report["bundle_files"]:
        errors.append("bundle container metadata is missing")
    if not report["asset_bundles"]:
        errors.append("bundle has no AssetBundle metadata object")

    asset_bundle_names: list[str] = []
    for bundle in report["asset_bundles"]:
        if bundle["path_id"] <= 0:
            errors.append(f"AssetBundle path_id must be positive, got {bundle['path_id']}")
        if not bundle["name"]:
            errors.append("AssetBundle m_Name is empty")
        # Unity-built bundles commonly leave m_AssetBundleName empty, including
        # streamed-scene bundles where the AssetBundle object uses path_id 2.
        if bundle["asset_bundle_name"]:
            asset_bundle_names.append(str(bundle["asset_bundle_name"]))
        if not bundle["container"]:
            errors.append(f"bundle {bundle['name']} has no container entries")
        duplicate_container = sorted(
            name for name, count in Counter(bundle["container"]).items() if count > 1
        )
        if duplicate_container:
            errors.append(f"bundle {bundle['name']} has duplicate container paths: {duplicate_container[:5]}")
        if bundle["asset_bundle_name"] and bundle["asset_bundle_name"] in bundle["native_dependencies"]:
            errors.append(f"bundle {bundle['name']} depends on itself")

    duplicate_asset_bundle_names = sorted(
        name for name, count in Counter(asset_bundle_names).items() if count > 1
    )
    if duplicate_asset_bundle_names:
        errors.append(f"duplicate m_AssetBundleName values: {duplicate_asset_bundle_names[:5]}")

    mono = int(report["types"].get("MonoBehaviour", 0))
    if mono and not allow_monobehaviour:
        errors.append(
            f"bundle contains {mono} MonoBehaviour object(s); handcrafted bundles without a matching type tree can crash"
        )
    return errors


def make_manifest(
    report: dict[str, Any],
    content_id: str,
    bundle_file: str,
    allow_monobehaviour: bool,
    asset_kind: str = "AssetBundle",
    asset_path: str | None = None,
    dependencies: list[str] | None = None,
) -> dict[str, Any]:
    if len(report["asset_bundles"]) != 1 or len(report["bundle_files"]) != 1:
        raise ValueError("Expected one bundle and one AssetBundle metadata object")
    first = report["asset_bundles"][0]
    identity = bundle_identity(first["asset_bundle_name"] or first["name"],
                               report["bundle_files"][0]["serialized_files"])
    container = first.get("container", [])
    if not container:
        raise ValueError("bundle has no container asset path")
    if asset_path is not None and asset_path not in container:
        raise ValueError(f"Missing container path: {asset_path}")
    refs = list(dict.fromkeys(dep.strip() for dep in dependencies or []))
    if "" in refs or content_id in refs:
        raise ValueError("Expected non-empty dependency IDs other than this content ID")
    return {
        "content": [{
            "id": content_id,
            "kind": "asset",
            "assetKind": asset_kind,
            "bundleFile": relative_bundle_path(bundle_file),
            "assetPath": asset_path or container[0],
            "dependencies": refs,
            "properties": {
                **identity,
                "sha256": report["sha256"],
                "unityVersion": report["unity_version"] or "",
                "allowMonoBehaviour": "true" if allow_monobehaviour else "false",
                "bundleDependencies": ",".join(first.get("native_dependencies", [])),
            },
        }]
    }


def print_human(report: dict[str, Any], errors: list[str] | None = None) -> None:
    print(f"Bundle: {report['path']}")
    print(f"SHA-256: {report['sha256']}")
    print(f"Size: {report['size']:,} bytes")
    print(f"Unity: {report['unity_version'] or 'unknown'}")
    print(f"Objects: {report['object_count']}")
    print(f"PPtrs: local/external={report['pptr_count']}/{report['external_pptr_count']}")
    print("Types:")
    for name, count in report["types"].items():
        print(f"  {name}: {count}")
    for file in report["bundle_files"]:
        print(
            "BundleFile: "
            f"name={file['name']} signature={file['signature']} "
            f"player={file['player_version']} unity={file['unity_version']} flags={file['data_flags']}"
        )
        print(f"  serializedFiles={file['serialized_files']}")
    for bundle in report["asset_bundles"]:
        print(f"AssetBundle: name={bundle['name']} path_id={bundle['path_id']}")
        print(f"  assetBundleName={bundle['asset_bundle_name']}")
        print(f"  container={bundle['container']}")
        print(f"  bundleDependencies={bundle['native_dependencies']}")
        print(f"  streamedScene={bundle['is_streamed_scene']}")
    if errors is not None:
        if errors:
            print("Validation: FAILED")
            for error in errors:
                print(f"  ERROR {error}")
        else:
            print("Validation: OK")


def main() -> int:
    parser = argparse.ArgumentParser(prog="ofcm-bundle", description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    names = sub.add_parser("name", help="compute a Mod-scoped item or bundle name before export")
    names.add_argument("mod_id")
    names.add_argument("local")

    allocate = sub.add_parser("allocate", help="derive a stable name, asset path and candidate Unity object ID")
    allocate.add_argument("mod_id")
    allocate.add_argument("local")

    fish = sub.add_parser("fish", help="emit independent fish prefab declarations for one species")
    fish.add_argument("mod_id")
    fish.add_argument("local")
    fish.add_argument("bundle", type=Path)
    for option in ("bundle-file", "family", "model"):
        fish.add_argument("--" + option, required=True)

    gear = sub.add_parser("gear", help="bind a gear item to an independent prefab and optional icon and material")
    gear.add_argument("mod_id")
    gear.add_argument("local")
    gear.add_argument("bundle", type=Path)
    gear.add_argument("--kind", choices=GEAR_KINDS, required=True)
    gear.add_argument("--item", type=Path, required=True, help="JSON file containing one item configuration")
    gear.add_argument("--bundle-file", required=True)
    gear.add_argument("--model", required=True)
    gear.add_argument("--icon")
    gear.add_argument("--material")
    gear.add_argument("--texture", help="Texture2D container path for a private material copy")
    gear.add_argument("--texture-property", help="exact shader texture property, for example _MainTex")
    gear.add_argument("--game-bundle", choices=["baits", "lures"], help="require a verified original archive")
    gear.add_argument("--brand-bundle", help="exact branded request bundle in addition to the base request")
    gear.add_argument("--material-renderer", help="renderer transform path relative to the model, or . for root")
    gear.add_argument("--material-slot", type=int, help="zero-based index into sharedMaterials")
    gear.add_argument("--mount", action="append", metavar="PART_ITEM_ID=PATH", help="visual part and socket, repeatable")

    media = sub.add_parser("scene-media", help="emit a map audio or UI asset and its scene binding")
    media.add_argument("mod_id")
    media.add_argument("local")
    media.add_argument("bundle", type=Path)
    media.add_argument("--bundle-file", required=True)
    media.add_argument("--asset-path", required=True)
    media.add_argument("--target", required=True, choices=MEDIA_TARGETS)
    media.add_argument("--anchor", required=True, help="exact Transform path from a scene root")
    media.add_argument("--play-on-enter", action="store_true")
    media.add_argument("--loop", action=argparse.BooleanOptionalAction, default=None)

    inspect_parser = sub.add_parser("inspect", help="inspect bundle objects and metadata")
    inspect_parser.add_argument("bundle")
    inspect_parser.add_argument("--json", action="store_true")

    validate_parser = sub.add_parser("validate", help="validate known RF4 bundle invariants")
    validate_parser.add_argument("bundle")
    validate_parser.add_argument("--allow-monobehaviour", action="store_true")
    validate_parser.add_argument("--json", action="store_true")

    manifest_parser = sub.add_parser("manifest", help="emit a OFCM asset content definition")
    manifest_parser.add_argument("bundle")
    manifest_parser.add_argument("--content-id", required=True)
    manifest_parser.add_argument("--bundle-file", required=True)
    manifest_parser.add_argument("--asset-kind", default="AssetBundle",
                                 choices=["AssetBundle", "Generic", "ItemModel", "ItemIcon", "ItemMaterial", "ItemTexture", "FishModel", "MapThumbnail",
                                          "AudioClip", "UiSprite", "UiTexture"])
    manifest_parser.add_argument("--asset-path", help="exact container path (defaults to the first entry)")
    manifest_parser.add_argument("--dependency", action="append", help="required OFCM asset ID, repeat as needed")
    manifest_parser.add_argument("--allow-monobehaviour", action="store_true")

    args = parser.parse_args()
    try:
        if args.command == "name":
            print(scoped_name(args.mod_id, args.local))
            return 0
        if args.command == "allocate":
            print(json.dumps(allocation(args.mod_id, args.local)))
            return 0
        if args.command == "scene-media":
            result = scene_media(args.mod_id, args.local, args.bundle, args.bundle_file, args.target, args.anchor,
                                 args.asset_path, play_on_enter=args.play_on_enter, loop=args.loop)
            print(json.dumps(result, ensure_ascii=False, indent=2))
            return 0
        if args.command == "gear":
            item = json.loads(args.item.read_text(encoding="utf-8-sig"))
            result = gear_assets(args.mod_id, args.local, args.bundle, args.bundle_file, args.kind, item,
                                 args.model, args.icon, args.material, brand_bundle=args.brand_bundle,
                                 material_renderer=args.material_renderer, material_slot=args.material_slot,
                                 mounts=args.mount, game_bundle=args.game_bundle,
                                 texture=args.texture, texture_property=args.texture_property)
            print(json.dumps(result, ensure_ascii=False, indent=2))
            return 0
        if args.command == "fish":
            result = fish_assets(args.mod_id, args.local, args.bundle, args.bundle_file, args.family, args.model)
            print(json.dumps(result, ensure_ascii=False, indent=2))
            return 0
        report = inspect_bundle(Path(args.bundle))
        if args.command == "inspect":
            if args.json:
                print(json.dumps(report, ensure_ascii=False, indent=2))
            else:
                print_human(report)
            return 0

        errors = validate_report(report, args.allow_monobehaviour)
        if args.command == "validate":
            if args.json:
                print(json.dumps({"report": report, "errors": errors}, ensure_ascii=False, indent=2))
            else:
                print_human(report, errors)
            return 0 if not errors else 1

        if errors:
            for error in errors:
                print(f"ERROR {error}", file=sys.stderr)
            return 1
        manifest = make_manifest(
            report,
            args.content_id,
            args.bundle_file,
            args.allow_monobehaviour,
            args.asset_kind, args.asset_path, args.dependency,
        )
        print(json.dumps(manifest, ensure_ascii=False, indent=2))
        return 0
    except Exception as exc:
        print(f"ofcm-bundle: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
