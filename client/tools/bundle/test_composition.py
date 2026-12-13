"""Synthetic UnityFS files for the SDK tests and packaged Player smoke test."""
import json
import zlib
import struct
import subprocess
import sys
import tempfile
import unittest
from hashlib import sha256
from pathlib import Path
from types import SimpleNamespace

from UnityPy.helpers import Tpk, TypeTreeHelper
from UnityPy.helpers.UnityVersion import UnityVersion
from UnityPy.streams import EndianBinaryWriter

if __name__ == "__main__":
    sys.path.insert(0, str(Path(__file__).resolve().parent))

from ofcm_rebase import Bundle, check_only, compose, rebase, varint, write_bundle


def sample(path, *keys, resource=b"stream"):
    version = "2022.3.62f3"
    node = Tpk.get_typetree_node(142, UnityVersion.from_str(version))
    pointers = [dict(m_FileID=0, m_PathID=key) for key in keys]
    entries = [(f"assets/{key}", dict(preloadIndex=i, preloadSize=1, asset=pointer))
               for i, (key, pointer) in enumerate(zip(keys, pointers))]
    index = dict(m_Name="sample", m_PreloadTable=pointers, m_Container=entries,
                 m_MainAsset=dict(preloadIndex=0, preloadSize=0, asset=dict(m_FileID=0, m_PathID=0)),
                 m_RuntimeCompatibility=0, m_AssetBundleName="sample", m_Dependencies=[],
                 m_IsStreamedSceneAssetBundle=False, m_ExplicitDataLayout=0, m_PathFlags=0, m_SceneHashes=[])
    writer = EndianBinaryWriter(endian="<")
    TypeTreeHelper.write_typetree(index, node, writer)
    types = b"".join(struct.pack("<i?h16x", cls, False, -1) for cls in (142, 49))
    metadata = version.encode() + b"\0" + struct.pack("<i?i", 19, False, 2) + types
    metadata += struct.pack("<i", 1 + len(keys))
    metadata += bytes(-len(metadata) % 4)
    data = b""
    for key, blob in [(1, writer.bytes), *((key, struct.pack("<ii", 0, 0)) for key in keys)]:
        metadata += struct.pack("<qqIi", key, len(data), len(blob), int(key != 1))
        data += blob + bytes(-len(blob) % 8)
    metadata += bytes(13)
    offset = (48 + len(metadata) + 15) & ~15
    header = struct.pack(">8xI8xIQQ8x", 22, len(metadata), offset + len(data), offset)
    cab = (header + metadata).ljust(offset, b"\0") + data
    bundle = SimpleNamespace(prefix=b"UnityFS\0\0\0\0\x085.x.x\0" + version.encode() + b"\0",
                             members=[(0, len(cab), 4, b"CAB-sample"),
                                      (len(cab), len(resource), 0, b"CAB-sample.resS")])
    with path.open("wb") as stream:
        write_bundle(bundle, [cab, resource], stream)
    return sha256(path.read_bytes()).hexdigest()


class CompositionTests(unittest.TestCase):
    def test_three_contributors(self):
        with tempfile.TemporaryDirectory() as temp:
            base, a, b, c, out = (Path(temp) / name for name in "0abco")
            sample(base, 2)
            for key, path in enumerate((a, b, c), 3):
                sample(path, 2, key)
            check_only(base, a)
            patch = Path(temp) / "export.qdp"
            report = rebase(base, base, a, patch)
            self.assertEqual(report["baseSha256"], sha256(base.read_bytes()).hexdigest())
            self.assertEqual(report["objects"], 3)
            self.assertEqual(report["paths"], 2)
            compose(base, [a, b, c], out)
            with out.open("rb") as stream, tempfile.TemporaryFile() as cab:
                bundle = Bundle(stream, cab)
                self.assertEqual(set(bundle.objects), {1, 2, 3, 4, 5})
                self.assertEqual([v["preloadIndex"] for _, v in bundle.index["m_Container"]], [0, 1, 2, 3])

    def test_conflict_preserves_inputs(self):
        with tempfile.TemporaryDirectory() as temp:
            base, a, b, out = (Path(temp) / name for name in "0abo")
            original = sample(base, 2)
            sample(a, 2, 3)
            sample(b, 2, 4, resource=b"changed")
            for donor in (a, b):
                with self.assertRaises(ValueError):
                    compose(base, [a, donor], out)
                self.assertFalse(out.exists())
                self.assertEqual(sha256(base.read_bytes()).hexdigest(), original)


def smoke(player):
    with tempfile.TemporaryDirectory() as temp:
        root = Path(temp)
        mods = root / "Mods"
        target = root / "example.unityfs"
        base = sample(target, 2)
        for owner, key in (("example.right", 4), ("example.left", 3)):
            folder = mods / owner
            folder.mkdir(parents=True)
            donor = root / "donor"
            result = sample(donor, 2, key)
            data = donor.read_bytes()
            header = struct.pack("<4sIQQ32s32s16x", b"QDP1", 1, target.stat().st_size, len(data),
                                 bytes.fromhex(base), bytes.fromhex(result))
            patch = folder / "models.qdp"
            patch.write_bytes(header + zlib.compress(b"\x02" + varint(len(data)) + data + b"\0"))
            entry = dict(id="models", mode="qdp", merge="unityfs-additive", path=target.name,
                         source=patch.name, baseSha256=base, targetSha256=result)
            manifest = dict(id=owner, version="1.0.0", client=dict(runtime="none", native=dict(files=[entry])))
            (folder / "mod.json").write_text(json.dumps(manifest))
        args = [player, "native", "plan", mods, "--game-dir", root]
        result = subprocess.run(args, check=True, stdout=subprocess.PIPE)
        assert b"Merged 2" in result.stdout and b"example.left, example.right" in result.stdout
        patch.write_bytes(b"invalid")
        assert subprocess.run(args, capture_output=True).returncode == 1
        assert sha256(target.read_bytes()).hexdigest() == base
        assert not list((root / ".ofcm/native/compose").iterdir())


if __name__ == "__main__":
    smoke(sys.argv[1])
