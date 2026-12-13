import hashlib
import io
import struct
import unittest
import zlib

from ofcm_rebase import merge_index, write_patch


def index(*keys):
    return {"m_Name": "common", "m_PreloadTable": list(keys),
            "m_Container": [(key, {"preloadIndex": pos, "preloadSize": 1})
                            for pos, key in enumerate(keys)]}


class RebaseTests(unittest.TestCase):
    def test_offsets_and_existing_content(self):
        current = index("base", "existing", "more")
        donor = index("base", "added")
        result = merge_index(index("base"), current, donor)
        self.assertEqual(result["m_PreloadTable"], ["base", "existing", "more", "added"])
        self.assertEqual(dict(result["m_Container"])["added"]["preloadIndex"], 3)
        self.assertEqual(donor, index("base", "added"))
        self.assertEqual(current, index("base", "existing", "more"))

    def test_conflicting_inputs(self):
        for donor in [index("base", "Existing"), index("changed"), index("base", "base")]:
            with self.assertRaises(ValueError):
                merge_index(index("base"), index("base", "existing"), donor)
        donor = index("base", "new")
        donor["m_Container"][1][1]["preloadSize"] = 2
        with self.assertRaises(ValueError):
            merge_index(index("base"), index("base", "existing"), donor)

    def test_patch_layout(self):
        source = b"abc"
        target = b"xabc" + b"y" * 130
        patch = io.BytesIO()
        write_patch(io.BytesIO(source), io.BytesIO(target), [(1, 0, 3)], patch)
        data = patch.getvalue()
        self.assertEqual(struct.unpack("<4sIQQ32s32s16x", data[:104]),
                         (b"QDP1", 1, 3, 134, hashlib.sha256(source).digest(), hashlib.sha256(target).digest()))
        self.assertEqual(zlib.decompress(data[104:]),
                         b"\x02\x01x\x01\x00\x03\x02\x82\x01" + b"y" * 130 + b"\0")
