from __future__ import annotations

import hashlib
import tempfile
import unittest
from pathlib import Path

import ofcm_bundle


def base_report() -> dict:
    return {
        "sha256": "a" * 64,
        "unity_version": "2022.3.62f3",
        "object_count": 3,
        "types": {"AssetBundle": 1, "GameObject": 1, "Transform": 1},
        "bundle_files": [{
            "name": "sample",
            "signature": "UnityFS",
            "player_version": "5.x.x",
            "unity_version": "2022.3.62f3",
            "data_flags": 195,
            "serialized_files": ["CAB-sample"],
        }],
        "asset_bundles": [{
            "path_id": 1,
            "serialized_file": "CAB-sample",
            "name": "sample",
            "asset_bundle_name": "sample",
            "container": ["assets/ofcm/sample.prefab"],
            "native_dependencies": [],
            "is_streamed_scene": False,
        }],
        "pptr_count": 2,
        "external_pptr_count": 0,
        "pptr_issues": [],
        "read_errors": [],
        "mesh_issues": [],
        "container_targets_missing": [],
    }


class OfcmBundleTests(unittest.TestCase):
    def test_sha256_file(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "sample.bundle"
            path.write_bytes(b"ofcm")
            self.assertEqual(hashlib.sha256(b"ofcm").hexdigest(), ofcm_bundle.sha256_file(path))

    def test_validate_accepts_expected_shape(self) -> None:
        self.assertEqual([], ofcm_bundle.validate_report(base_report(), False))

    def test_validate_rejects_wrong_asset_bundle_path_id(self) -> None:
        report = base_report()
        report["asset_bundles"][0]["path_id"] = 2
        errors = ofcm_bundle.validate_report(report, False)
        self.assertTrue(any("path_id must be 1" in error for error in errors))

    def test_validate_rejects_missing_unity_version(self) -> None:
        report = base_report()
        report["unity_version"] = None
        errors = ofcm_bundle.validate_report(report, False)
        self.assertTrue(any("Unity version" in error for error in errors))

    def test_validate_rejects_monobehaviour_by_default(self) -> None:
        report = base_report()
        report["types"]["MonoBehaviour"] = 1
        errors = ofcm_bundle.validate_report(report, False)
        self.assertTrue(any("MonoBehaviour" in error for error in errors))
        self.assertEqual([], ofcm_bundle.validate_report(report, True))

    def test_manifest_contains_integrity_metadata(self) -> None:
        manifest = ofcm_bundle.make_manifest(
            base_report(),
            "example.mod.bundle",
            "assets/sample.bundle",
            False,
        )
        entry = manifest["content"][0]
        self.assertEqual("example.mod.bundle", entry["id"])
        self.assertEqual("AssetBundle", entry["assetKind"])
        self.assertEqual("a" * 64, entry["properties"]["sha256"])
        self.assertEqual("2022.3.62f3", entry["properties"]["unityVersion"])
        self.assertEqual("false", entry["properties"]["allowMonoBehaviour"])


if __name__ == "__main__":
    unittest.main()
