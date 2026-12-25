#!/usr/bin/env python3
"""Inspect and semantically merge RF4 Unity BuildSettings.

The merge input is always a clean `.ofcm/native/baseline/globalgamemanagers`.
OFCM allocates build indexes; mods only provide their scene source file and
Unity scene path.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import tempfile
from pathlib import Path
from typing import Any

try:
    import UnityPy
except ImportError:
    print("UnityPy is required. Install client/tools/bundle/requirements.txt.", flush=True)
    raise


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(8 * 1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def load_build_settings(path: Path) -> tuple[Any, Any]:
    if not path.is_file():
        raise FileNotFoundError(path)
    env = UnityPy.load(str(path))
    reader = next((item for item in env.objects if item.type.name == "BuildSettings"), None)
    if reader is None:
        raise RuntimeError(f"BuildSettings object not found: {path}")
    return env, reader.read()


def scene_paths(build_settings: Any) -> list[str]:
    return [str(value) for value in (getattr(build_settings, "scenes", None) or [])]


def inspect_baseline(path: Path) -> dict[str, Any]:
    _, build_settings = load_build_settings(path)
    paths = scene_paths(build_settings)
    return {
        "baseline": str(path),
        "sha256": sha256_file(path),
        "sceneCount": len(paths),
        "scenes": [{"buildIndex": index, "sceneAssetPath": value} for index, value in enumerate(paths)],
    }


def merge(request: dict[str, Any]) -> dict[str, Any]:
    baseline = Path(request["baseline"]).resolve()
    output = Path(request["output"]).resolve()
    expected_count = int(request["expectedBaselineSceneCount"])
    rows = request.get("scenes") or []
    env, build_settings = load_build_settings(baseline)
    baseline_paths = scene_paths(build_settings)
    if len(baseline_paths) != expected_count:
        raise RuntimeError(
            f"Baseline scene count changed: expected {expected_count}, got {len(baseline_paths)}."
        )

    merged_paths = list(baseline_paths)
    assigned: dict[int, str] = {}
    reserved = {Path(p.replace("\\", "/")).stem.casefold() for p in baseline_paths if p}
    paths = {p.replace("\\", "/").casefold() for p in baseline_paths if p}
    for row in rows:
        build_index = int(row["buildIndex"])
        scene_path = str(row["sceneAssetPath"]).strip()
        scene_name = str(row.get("sceneName") or "")
        canonical = scene_path.replace("\\", "/")
        names = {scene_name.strip().casefold(), Path(canonical).stem.casefold()}
        if not all(names) or names & reserved or canonical.casefold() in paths:
            raise RuntimeError(f"Conflicting scene name or path in active BuildSettings: {scene_name}, {scene_path}")
        reserved.update(names)
        paths.add(canonical.casefold())
        if build_index < expected_count:
            raise RuntimeError(
                f"Managed scene '{scene_name}' index {build_index} overlaps the baseline scene range."
            )
        if not scene_path.startswith("Assets/") or not scene_path.endswith(".unity"):
            raise RuntimeError(f"Managed scene '{scene_name}' has an invalid Unity scene path: {scene_path}")
        if build_index in assigned and assigned[build_index] != scene_path:
            raise RuntimeError(f"Build index {build_index} was assigned to multiple scene paths.")
        while len(merged_paths) <= build_index:
            merged_paths.append("")
        current = merged_paths[build_index]
        if current and current != scene_path:
            raise RuntimeError(
                f"Build index {build_index} is already occupied by '{current}', cannot assign '{scene_path}'."
            )
        merged_paths[build_index] = scene_path
        assigned[build_index] = scene_path

    non_empty = [value for value in merged_paths if value]
    if len(non_empty) != len(set(non_empty)):
        raise RuntimeError("Merged BuildSettings contains duplicate scene paths.")

    build_settings.scenes = merged_paths
    build_settings.save()

    output.parent.mkdir(parents=True, exist_ok=True)
    media = {}
    if request.get("media"):
        from ofcm_map_media import merge_media, verify_bindings
        media = merge_media(request, env)
    with tempfile.TemporaryDirectory(prefix="ofcm-native-scene-") as temp_dir:
        temp_path = Path(temp_dir)
        env.save(pack="none", out_path=str(temp_path))
        generated = next(
            (path for path in temp_path.iterdir() if path.is_file() and path.name.startswith("globalgamemanagers")),
            None,
        )
        if generated is None:
            raise RuntimeError("UnityPy did not generate globalgamemanagers.")
        shutil.copy2(generated, output)

    _, verified = load_build_settings(output)
    verified_paths = scene_paths(verified)
    for build_index, scene_path in assigned.items():
        actual = verified_paths[build_index] if build_index < len(verified_paths) else None
        if actual != scene_path:
            raise RuntimeError(
                f"Merged BuildSettings verification failed at index {build_index}: expected '{scene_path}', got '{actual}'."
            )

    if media:
        verify_bindings(output, media)
    return {
        **media,
        "baseline": str(baseline),
        "baselineSha256": sha256_file(baseline),
        "baselineSceneCount": expected_count,
        "output": str(output),
        "outputSha256": sha256_file(output),
        "sceneCount": len(verified_paths),
        "assignedScenes": [
            {
                "buildIndex": build_index,
                "sceneAssetPath": scene_path,
            }
            for build_index, scene_path in sorted(assigned.items())
        ],
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="command", required=True)
    inspect_parser = subparsers.add_parser("inspect")
    inspect_parser.add_argument("--baseline", type=Path, required=True)
    merge_parser = subparsers.add_parser("merge")
    merge_parser.add_argument("--request", type=Path, required=True)
    args = parser.parse_args()

    if args.command == "inspect":
        result = inspect_baseline(args.baseline)
    else:
        request = json.loads(args.request.read_text(encoding="utf-8"))
        result = merge(request)

    print(json.dumps(result, ensure_ascii=True, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
