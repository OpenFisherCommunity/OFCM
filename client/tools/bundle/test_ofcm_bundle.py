from __future__ import annotations

import hashlib
import tempfile
import unittest
from io import StringIO
from unittest.mock import patch
from types import SimpleNamespace
from pathlib import Path

import ofcm_bundle


class NameTests(unittest.TestCase):
    def test_root_script_hint_preserves_export_and_skips_uncertain_references(self):
        def prefab(*refs):
            types = {1: "Transform", 2: "MonoBehaviour", 3: "UnknownType"}
            objects = {i: SimpleNamespace(type=SimpleNamespace(name=name)) for i, name in types.items()}
            tree = {"m_Component": [{"component": {"m_FileID": file, "m_PathID": pid}} for file, pid in refs]}
            obj = SimpleNamespace(type=SimpleNamespace(name="GameObject"), read_typetree=lambda: tree,
                                  assets_file=SimpleNamespace(unity_version="2022.3.62f3", objects=objects))
            return SimpleNamespace(deref=lambda: obj)

        plain = prefab((0, 1))
        container = {"family.prefab": plain, "model.prefab": prefab((0, 1), (0, 2))}
        args = ("example.alpha", "starter", Path("test"), "assets/models")
        item = {"id": "example.alpha.rod", "systemId": "rod", "categoryId": 3}
        with patch.object(ofcm_bundle, "asset_index", return_value=(container, {})):
            with patch("sys.stderr", new_callable=StringIO) as log:
                ofcm_bundle.fish_assets(*args, "family.prefab", "model.prefab")
                self.assertIn("family.prefab", log.getvalue())
                self.assertNotIn("model.prefab", log.getvalue())
            with patch("sys.stderr", new_callable=StringIO) as log:
                output = ofcm_bundle.gear_assets(*args, "rod", item, "family.prefab")
                self.assertIn("MonoBehaviour", log.getvalue())
            for ref in ((0, 2), (0, 3), (0, 99), (1, 1)):
                with self.subTest(ref=ref), patch("sys.stderr", new_callable=StringIO) as log:
                    container["family.prefab"] = prefab((0, 1), ref)
                    self.assertEqual(output, ofcm_bundle.gear_assets(*args, "rod", item, "family.prefab"))
                    self.assertEqual(log.getvalue(), "")

    def test_generate_fish_assets(self):
        obj = SimpleNamespace(type=SimpleNamespace(name="GameObject"),
                              assets_file=SimpleNamespace(unity_version="2022.3.62f3"))
        pointer = SimpleNamespace(deref=lambda: obj)
        index = SimpleNamespace(type=SimpleNamespace(name="AssetBundle"),
                                read_typetree=lambda: {"m_AssetBundleName": "marine"})
        env = SimpleNamespace(files={"bundle": SimpleNamespace(files={"CAB-abc": None})}, objects=[index],
                              container={"family.prefab": pointer, "model.prefab": pointer})
        with tempfile.TemporaryDirectory() as temp, patch.object(ofcm_bundle.UnityPy, "load", return_value=env):
            bundle = Path(temp) / "sample.bundle"
            bundle.write_bytes(b"example")
            args = ("example.alpha", "silver", bundle)
            result = ofcm_bundle.fish_assets(*args, "assets/models", "family.prefab", "model.prefab")
            self.assertEqual(result["fishKey"], "ofcm_63321a3533541def_silver")
            self.assertEqual(result["modelAssetIds"], [row["id"] for row in result["content"]])
            self.assertEqual([row["properties"]["fishRole"] for row in result["content"]], ["family", "model"])
            for record in result["content"]:
                self.assertEqual(record["properties"]["bundleName"], "marine")
                self.assertEqual(record["properties"]["cabNames"], "CAB-abc")
            for path, model in [("../models", "model.prefab"), ("models", "absent"), ("models", "family.prefab")]:
                with self.assertRaises(ValueError):
                    ofcm_bundle.fish_assets(*args, path, "family.prefab", model)

    def test_gear_keeps_item_configuration_and_checks_roles(self):
        def pointer(name):
            return SimpleNamespace(deref=lambda: SimpleNamespace(type=SimpleNamespace(name=name),
                                   assets_file=SimpleNamespace(unity_version="2022.3.62f3")))
        container = {"rod.prefab": pointer("GameObject"), "icon": pointer("Sprite"), "mat": pointer("Material")}
        item = {"id": "example.alpha.rod", "systemId": "existing_rod", "categoryId": 3,
                "configFields": {"weight": "1"}, "assetIds": ["example.alpha.other"]}
        args = ("example.alpha", "starter", Path("test"), "assets/models", "rod", item)
        with patch.object(ofcm_bundle, "asset_index", return_value=(container, {"sha256": "a" * 64})):
            rows = ofcm_bundle.gear_assets(*args, "rod.prefab", "icon", "mat")["content"]
            self.assertEqual([r["assetKind"] for r in rows[:-1]], ["ItemModel", "ItemIcon", "ItemMaterial"])
            gear = rows[-1]
            self.assertEqual(gear["item"]["systemId"], "existing_rod")
            self.assertEqual(gear["item"]["configFields"], item["configFields"])
            self.assertEqual(gear["item"]["assetIds"], item["assetIds"] + [r["id"] for r in rows[:-1]])
            self.assertEqual(gear["properties"]["modelAssetId"], rows[0]["id"])
            for paths in [("missing.prefab",), ("icon",), ("rod.prefab", "mat"), ("rod.prefab", "icon", "icon")]:
                with self.assertRaises(ValueError):
                    ofcm_bundle.gear_assets(*args, *paths)

    def test_original_dependencies_are_explicit_and_must_match_the_export(self):
        cab = ofcm_bundle.GAME_CABS["lures"]
        source = SimpleNamespace(unity_version="2022.3.62f3", externals=[SimpleNamespace(path=f"archive:/{cab}/{cab}")])
        obj = SimpleNamespace(type=SimpleNamespace(name="GameObject"), assets_file=source)
        container = {"model.prefab": SimpleNamespace(deref=lambda: obj)}
        identity = {"bundleName": "independent", "cabNames": "CAB-test"}
        item = {"id": "example.alpha.item", "systemId": "@starter", "categoryId": 17}
        args = ("example.alpha", "starter", Path("test"), "models", "spinnerLure", item, "model.prefab")
        with patch.object(ofcm_bundle, "asset_index", return_value=(container, identity)):
            rows = ofcm_bundle.gear_assets(*args, game_bundle="lures", brand_bundle="lures_test")["content"]
            self.assertEqual("lures", rows[0]["properties"]["gameBundle"])
            self.assertEqual("spinnerLure", rows[1]["gearKind"])
            for name in ("baits", "../lures"):
                with self.assertRaises(ValueError):
                    ofcm_bundle.gear_assets(*args, game_bundle=name)
            source.externals.clear()
            with self.assertRaises(ValueError):
                ofcm_bundle.gear_assets(*args, game_bundle="lures")
            rows = ofcm_bundle.gear_assets(*args)["content"]
            self.assertNotIn("gameBundle", rows[0]["properties"])

    def test_visual_binding_metadata_is_not_an_asset_reference(self):
        def pointer(name):
            return SimpleNamespace(deref=lambda: SimpleNamespace(type=SimpleNamespace(name=name),
                                   assets_file=SimpleNamespace(unity_version="2022.3.62f3")))
        container = {"rod.prefab": pointer("GameObject"), "mat": pointer("Material")}
        item = {"id": "example.alpha.rod", "systemId": "@starter", "categoryId": 3}
        args = ("example.alpha", "starter", Path("test"), "models", "rod", item, "rod.prefab")
        with patch.object(ofcm_bundle, "asset_index", return_value=(container, {})):
            rows = ofcm_bundle.gear_assets(*args, material="mat", material_renderer="Body", material_slot=1,
                                          brand_bundle="rods_example", mounts=["example.alpha.grip=Body/Grip"])["content"]
            gear = rows[-1]
            self.assertEqual([row["id"] for row in rows[:-1]], gear["item"]["assetIds"])
            self.assertEqual(["example.alpha.grip"], gear["componentItemIds"])
            self.assertEqual("Body/Grip", gear["properties"]["mount.example.alpha.grip"])
            self.assertEqual("1", gear["properties"]["materialSlot"])
            self.assertEqual("rods_example", gear["properties"]["brandBundle"])
            for kwargs in [dict(brand_bundle="reels_example"), dict(material_renderer="Body"),
                           dict(material_slot=1), dict(mounts=["example.alpha.grip=../Grip"]),
                           dict(mounts=["example.alpha.grip=Grip", "example.alpha.rodBlank=Grip"])]:
                with self.assertRaises(ValueError):
                    ofcm_bundle.gear_assets(*args, **kwargs)

    def test_boat_models_support_private_skin_textures_and_engine_mounts(self):
        def pointer(name):
            return SimpleNamespace(deref=lambda: SimpleNamespace(type=SimpleNamespace(name=name),
                                   assets_file=SimpleNamespace(unity_version="2022.3.62f3")))
        assets = {"boat.prefab": pointer("GameObject"), "skin.png": pointer("Texture2D"), "sprite": pointer("Sprite")}
        item = {"id": "example.alpha.hull", "systemId": "@starter", "categoryId": 3}
        args = ("example.alpha", "starter", Path("test"), "models", "boat", item, "boat.prefab")
        with patch.object(ofcm_bundle, "asset_index", return_value=(assets, {})):
            skin = dict(texture="skin.png", texture_property="_BaseMap", material_renderer="Hull")
            model, texture, gear = ofcm_bundle.gear_assets(*args, **skin, mounts=["example.alpha.motor=Stem"])["content"]
            self.assertEqual("ItemTexture", texture["assetKind"])
            self.assertEqual(texture["id"], gear["properties"]["textureAssetId"])
            self.assertEqual("_BaseMap", gear["properties"]["textureProperty"])
            self.assertEqual([model["id"], texture["id"]], gear["item"]["assetIds"])
            self.assertEqual("Stem", gear["properties"]["mount.example.alpha.motor"])
            engine = (*args[:4], "boatEngine", *args[5:])
            self.assertEqual("boatEngine", ofcm_bundle.gear_assets(*engine)["content"][-1]["gearKind"])
            for invalid in (dict(texture="skin.png"), dict(texture_property="_BaseMap"),
                            {**skin, "texture": "sprite"}, {**skin, "texture_property": " "},
                            {**skin, "material_renderer": "../Body"}):
                with self.assertRaises(ValueError):
                    ofcm_bundle.gear_assets(*args, **invalid)
            with self.assertRaises(ValueError):
                ofcm_bundle.gear_assets(*engine, mounts=["example.alpha.part=Stem"])

    def test_scene_media_emits_typed_assets_and_bindings(self):
        def pointer(name):
            return SimpleNamespace(deref=lambda: SimpleNamespace(type=SimpleNamespace(name=name),
                                   assets_file=SimpleNamespace(unity_version="2022.3.62f3")))
        assets = {"music": pointer("AudioClip"), "badge": pointer("Sprite"), "poster": pointer("Texture2D")}
        args = ("example.alpha", "theme", Path("test"), "assets/media.bundle")
        with patch.object(ofcm_bundle, "asset_index", return_value=(assets, {"sha256": "a" * 64})):
            for target, key, kind in (("audioSource", "music", "AudioClip"), ("image", "badge", "UiSprite"),
                                      ("rawImage", "poster", "UiTexture")):
                doc = ofcm_bundle.scene_media(*args, target, "Root/Node", key)
                self.assertEqual(kind, doc["content"][0]["assetKind"])
                self.assertEqual(doc["content"][0]["id"], doc["sceneMedia"][0]["assetId"])
                self.assertNotIn("loop", doc["sceneMedia"][0])
            row = ofcm_bundle.scene_media(*args, "audioSource", "Root", "music",
                                          play_on_enter=True, loop=False)["sceneMedia"][0]
            other = ofcm_bundle.scene_media("example.beta", *args[1:], "audioSource", "Root", "music")
            self.assertNotEqual(row["id"], other["sceneMedia"][0]["id"])
            self.assertNotEqual(row["assetId"], other["content"][0]["id"])
            self.assertTrue(row["playOnEnter"])
            self.assertFalse(row["loop"])
            for target, anchor, asset in (("audioSource", "Root", "badge"), ("image", "Root", "poster"),
                                          ("rawImage", ".", "poster"), ("rawImage", "../Root", "poster"),
                                          ("audioSource", "Root", "missing")):
                with self.assertRaises(ValueError):
                    ofcm_bundle.scene_media(*args, target, anchor, asset)
            with self.assertRaises(ValueError):
                ofcm_bundle.scene_media(*args, "image", "Root", "badge", loop=False)

    def test_media_subassets_use_path_and_type(self):
        def entry(name):
            return "same.png", SimpleNamespace(deref=lambda: SimpleNamespace(type=SimpleNamespace(name=name),
                                   assets_file=SimpleNamespace(unity_version="2022.3.62f3")))
        entries = [entry("Sprite"), entry("Texture2D")]
        index = SimpleNamespace(items=lambda: entries)
        with patch.object(ofcm_bundle, "asset_index", return_value=(index, {})):
            def emit(target):
                return ofcm_bundle.scene_media("example.alpha", "icon", Path("test"), "file.bundle",
                                               target, "Root", "same.png")["content"][0]["assetKind"]
            self.assertEqual("UiSprite", emit("image"))
            self.assertEqual("UiTexture", emit("rawImage"))
            entries.append(entry("Sprite"))
            with self.assertRaisesRegex(ValueError, "found 2"):
                emit("image")

    def test_object_allocation(self):
        a = ofcm_bundle.allocation("example.alpha", "model")
        b = ofcm_bundle.allocation("example.beta", "model")
        self.assertEqual(a, ofcm_bundle.allocation("example.alpha", "model"))
        self.assertNotEqual(a["assetPath"], b["assetPath"])
        self.assertNotEqual(a["pathId"], b["pathId"])
        self.assertNotEqual(a["cabName"], b["cabName"])
        self.assertRegex(a["cabName"], r"^CAB-[a-f0-9]{32}$")
        self.assertTrue(0 < int(a["pathId"]) < 1 << 63)

    def test_scoped_name_matches_client_and_server(self):
        self.assertEqual(ofcm_bundle.scoped_name("example.alpha", "float"), "ofcm_63321a3533541def_float")
        self.assertNotEqual(ofcm_bundle.scoped_name("example.beta", "float"), "ofcm_63321a3533541def_float")
        with self.assertRaises(ValueError):
            ofcm_bundle.scoped_name("example.alpha", "bad/path")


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

    def test_validate_rejects_nonpositive_asset_bundle_path_id(self) -> None:
        report = base_report()
        report["asset_bundles"][0]["path_id"] = 0
        errors = ofcm_bundle.validate_report(report, False)
        self.assertTrue(any("path_id must be positive" in error for error in errors))

    def test_validate_accepts_unity_built_scene_metadata(self) -> None:
        report = base_report()
        bundle = report["asset_bundles"][0]
        bundle["path_id"] = 2
        bundle["asset_bundle_name"] = ""
        bundle["is_streamed_scene"] = True
        bundle["container"] = ["Assets/Scenes/Main.unity"]
        self.assertEqual([], ofcm_bundle.validate_report(report, False))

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

    def test_validate_ignores_monobehaviour_read_errors_when_allowed(self) -> None:
        report = base_report()
        report["types"]["MonoBehaviour"] = 1
        report["read_errors"] = ["MonoBehaviour:42: expected 64 bytes, read 32"]
        self.assertTrue(ofcm_bundle.validate_report(report, False))
        self.assertEqual([], ofcm_bundle.validate_report(report, True))

    def test_validate_still_rejects_other_read_errors_when_monobehaviour_allowed(self) -> None:
        report = base_report()
        report["read_errors"] = ["Mesh:42: malformed index buffer"]
        errors = ofcm_bundle.validate_report(report, True)
        self.assertTrue(any("malformed index buffer" in error for error in errors))

    def test_selected_asset_and_global_names(self):
        report = base_report()
        report["asset_bundles"][0].update(asset_bundle_name="", container=["default", "rod"])
        report["bundle_files"][0]["serialized_files"] += ["CAB-sample.resS", "CAB-2", "CAB-2.resource"]
        args = (report, "alpha.rod", "assets/same.bundle", False, "ItemModel")
        asset = ofcm_bundle.make_manifest(*args, "rod", ["beta.base", "beta.base"])["content"][0]
        self.assertEqual(asset["properties"]["bundleName"], "sample")
        self.assertEqual(asset["properties"]["cabNames"], "CAB-2,CAB-sample")
        self.assertEqual(asset["assetPath"], "rod")
        self.assertEqual(asset["assetKind"], "ItemModel")
        self.assertEqual(asset["dependencies"], ["beta.base"])
        for path, deps in [("absent", []), ("rod", ["alpha.rod"]), ("rod", [" "])]:
            with self.assertRaises(ValueError):
                ofcm_bundle.make_manifest(*args, path, deps)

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
