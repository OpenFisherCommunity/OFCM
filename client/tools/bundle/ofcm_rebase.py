"""Build a QDP1 patch for two strictly additive UnityFS variants of one original."""
import argparse
import hashlib
import json
import struct
import tempfile
import zlib
from contextlib import ExitStack
from pathlib import Path

import lz4.block
from UnityPy.files import SerializedFile
from UnityPy.streams import EndianBinaryReader


def require(condition, message):
    if not condition:
        raise ValueError(message)


def chunks(stream, count):
    while count:
        data = stream.read(min(count, 4 << 20))
        require(data, "Truncated input")
        count -= len(data)
        yield data


def digest(stream):
    stream.seek(0)
    return hashlib.file_digest(stream, "sha256").digest()


def encode(data):
    packed = lz4.block.compress(data, store_size=False)
    return (packed, 2) if len(packed) < len(data) else (data, 0)


def decode(data, size, flags):
    mode = flags & 63
    require(mode in (0, 2, 3), "Expected plain or LZ4 blocks")
    result = lz4.block.decompress(data, size) if mode else data
    require(len(result) == size, "Incorrect block length")
    return result


class Bundle:
    """UnityFS v8, one serialized file followed by its unchanged resource stream."""

    def __init__(self, stream, cab):
        self.stream = stream
        self.cab = cab
        stream.seek(0)
        header = stream.read(128)
        require(header.startswith(b"UnityFS\0\0\0\0\x08"), "Expected UnityFS v8")
        end = header.index(0, header.index(0, 12) + 1) + 1
        self.prefix = header[:end]
        size, packed, raw, flags = struct.unpack_from(">QIII", header, end)
        require(size == stream.seek(0, 2) and flags & 64, "Invalid UnityFS length or directory")
        offset = (end + 20 + 15) & ~15
        stream.seek(size - packed if flags & 128 else offset)
        info = decode(stream.read(packed), raw, flags)
        if not flags & 128:
            offset += packed
        if flags & 512:
            offset = (offset + 15) & ~15
        self.blocks = []
        position = 0
        count = struct.unpack_from(">I", info, 16)[0]
        for length, stored, mode in struct.iter_unpack(">IIH", info[20:20 + count * 10]):
            require(length and stored and (mode & 63) in (0, 2, 3), "Unsupported data block")
            self.blocks.append((position, offset, length, stored, mode))
            offset += stored
            position += length
        require(offset == size - (packed if flags & 128 else 0), "Invalid block extents")
        pos = 20 + count * 10
        require(struct.unpack_from(">I", info, pos)[0] == 2, "Expected exactly two bundle members")
        pos += 4
        self.members = []
        for _ in range(2):
            start, length, mode = struct.unpack_from(">QQI", info, pos)
            pos += 20
            end = info.index(0, pos)
            self.members.append((start, length, mode, info[pos:end]))
            pos = end + 1
        first, second = self.members
        require(first[0] == 0 and first[1] == second[0] and second[0] + second[1] == position
                and second[3] == first[3] + b".resS", "Unsupported CAB layout")
        self.length = position
        resource = hashlib.sha256()
        for start, offset, length, stored, mode in self.blocks:
            stream.seek(offset)
            if mode & 63:
                require(length <= 64 << 20, "Compressed block too large")
                data = [decode(stream.read(stored), length, mode)]
            else:
                require(length == stored, "Invalid plain block")
                data = chunks(stream, length)
            for part in data:
                split = min(len(part), max(0, first[1] - start))
                cab.write(part[:split])
                resource.update(part[split:])
                start += len(part)
        self.resource = resource.digest()
        cab.seek(0)
        self.file = SerializedFile(EndianBinaryReader(cab))
        header = self.file.header
        require(header.version == 22 and header.endian == "<" and header.file_size == first[1],
                "Expected a little-endian serialized file v22")
        self.objects = self.file.objects
        roots = [obj for obj in self.objects.values() if obj.type.name == "AssetBundle"]
        require(len(roots) == 1, "Expected one AssetBundle")
        self.root = roots[0]
        self.index = self.root.read_typetree()
        self.types = [(t.class_id, t.old_type_hash, t.script_id, t.script_type_index) for t in self.file.types]
        self.read_table()

    def read_table(self):
        header = self.file.header
        self.cab.seek(0)
        raw = self.cab.read(48 + header.metadata_size)
        table = b"".join(struct.pack("<qqIi", obj.path_id, obj.byte_start - header.data_offset,
                                    obj.byte_size, obj.type_id) for obj in self.objects.values())
        pos = raw.index(table)
        # Only the first path ID is aligned, after the unaligned object count.
        offsets = [p for p in range(pos - 7, pos - 3)
                   if struct.unpack_from("<I", raw, p)[0] == len(self.objects) and not any(raw[p + 4:pos])]
        require(len(offsets) == 1, "Bad object count")
        self.count_offset = offsets[0]
        self.before = raw[:pos]
        self.after = raw[pos + len(table):]


def merge_index(base, current, extension):
    def entries(index):
        result = {}
        for path, value in index["m_Container"]:
            key = path.replace("\\", "/").lower()
            require(key not in result, f"Duplicate internal path: {path}")
            result[key] = (path, value)
        return result

    preloads = base["m_PreloadTable"]
    original, active, donor = map(entries, (base, current, extension))
    for variant, paths in ((current, active), (extension, donor)):
        require(variant["m_PreloadTable"][:len(preloads)] == preloads, "Base preloads changed")
        for key in paths.keys() - original.keys():
            path, value = paths[key]
            start, size = value["preloadIndex"], value["preloadSize"]
            require(start >= 0 and size >= 0 and start + size <= len(variant["m_PreloadTable"]),
                    f"Invalid preload range: {path}")
            require(not start < len(preloads) < start + size, f"Preload range crosses base boundary: {path}")
        require(all(paths.get(k) == v for k, v in original.items()), "Base container changed")
        require(all(variant.get(k) == v for k, v in base.items() if k not in ("m_PreloadTable", "m_Container")),
                "Bundle identity or dependencies changed")
    delta = len(current["m_PreloadTable"]) - len(preloads)
    for key in sorted(donor.keys() - original.keys()):
        path, value = donor[key]
        require(key not in active, f"Both variants added {path}")
        if value["preloadIndex"] >= len(preloads):
            value = dict(value, preloadIndex=value["preloadIndex"] + delta)
        active[key] = (path, value)
    return dict(current, m_Container=sorted(active.values()),
                m_PreloadTable=current["m_PreloadTable"] + extension["m_PreloadTable"][len(preloads):])


def validate_variant(base, variant):
    require(variant.prefix == base.prefix and variant.resource == base.resource
            and variant.members[0][2:] == base.members[0][2:] and variant.types == base.types
            and variant.after == base.after and variant.root.path_id == base.root.path_id
            and variant.file.target_platform == base.file.target_platform, "Incompatible bundle metadata or stream")
    for key, obj in base.objects.items():
        other = variant.objects.get(key)
        require(other and obj.type_id == other.type_id and
                (obj is base.root or obj.get_raw_data() == other.get_raw_data()), f"Base object changed: {key}")

    for pointer in variant.index["m_PreloadTable"][len(base.index["m_PreloadTable"]):]:
        if pointer["m_FileID"] == 0 and pointer["m_PathID"] != 0:
            require(pointer["m_PathID"] in variant.objects, "Dangling local preload")
    for path, value in variant.index["m_Container"]:
        pointer = value["asset"]
        if pointer["m_FileID"] == 0 and pointer["m_PathID"] != 0:
            require(pointer["m_PathID"] in variant.objects, f"Dangling container entry: {path}")


def check_only(base, donor):
    with ExitStack() as stack:
        def read(path):
            return Bundle(stack.enter_context(path.open("rb")),
                          stack.enter_context(tempfile.TemporaryFile(dir=donor.parent)))
        original, variant = read(base), read(donor)
        validate_variant(original, variant)
        merge_index(original.index, original.index, variant.index)


def merge(base, current, extension):
    for variant in (current, extension):
        validate_variant(base, variant)
    added = extension.objects.keys() - base.objects.keys()
    conflicts = added & current.objects.keys()
    require(not conflicts, f"Overlapping object IDs: {sorted(conflicts)[:5]}")
    index = merge_index(base.index, current.index, extension.index)
    current.root.save_typetree(index)
    root = current.root
    header = current.file.header
    old_end = (root.byte_start + root.byte_size + 7) & ~7
    replacement = root.data + bytes(-len(root.data) % 8)
    delta = len(replacement) - (old_end - root.byte_start)
    rows = {}
    for key, obj in current.objects.items():
        pos = obj.byte_start - header.data_offset + (delta if obj.byte_start >= old_end else 0)
        rows[key] = (pos, len(root.data) if key == root.path_id else obj.byte_size, obj.type_id)
    pos = header.file_size - header.data_offset + delta
    for key in sorted(added):
        obj = extension.objects[key]
        rows[key] = (pos, obj.byte_size, obj.type_id)
        pos += (obj.byte_size + 7) & ~7
    metadata = bytearray(current.before)
    struct.pack_into("<I", metadata, current.count_offset, len(rows))
    for key in sorted(rows):
        metadata.extend(struct.pack("<qqIi", key, *rows[key]))
    metadata.extend(current.after)
    offset = (len(metadata) + 15) & ~15
    length = offset + pos
    struct.pack_into(">IQQ", metadata, 20, len(metadata) - 48, length, offset)
    metadata.extend(bytes(offset - len(metadata)))
    yield bytes(metadata)
    yield (header.data_offset, root.byte_start)
    yield replacement
    yield (old_end, header.file_size)
    for key in sorted(added):
        data = extension.objects[key].get_raw_data()
        yield data + bytes(-len(data) % 8)
    yield (header.file_size, current.length)


def write_bundle(current, pieces, output):
    """Use QDP COPY for whole blocks, including blocks stored compressed."""
    prefix = current.prefix
    start = (len(prefix) + 20 + 15) & ~15
    output.write(bytes(start))
    blocks = []
    copies = []
    pending = bytearray()

    def flush():
        if pending:
            data, mode = encode(bytes(pending))
            blocks.append((len(pending), len(data), mode))
            output.write(data)
            pending.clear()

    def literal(data):
        for pos in range(0, len(data), 131072):
            pending.extend(data[pos:pos + 131072])
            if len(pending) >= 131072:
                flush()

    for piece in pieces:
        if isinstance(piece, bytes):
            literal(piece)
            continue
        left, right = piece
        for pos, src, size, stored, mode in current.blocks:
            if pos >= right or pos + size <= left:
                continue
            if left <= pos and pos + size <= right:
                flush()
                if copies and copies[-1][1] + copies[-1][2] == src and copies[-1][0] + copies[-1][2] == output.tell():
                    copies[-1][2] += stored
                else:
                    copies.append([output.tell(), src, stored])
                blocks.append((size, stored, mode))
                current.stream.seek(src)
                for chunk in chunks(current.stream, stored):
                    output.write(chunk)
            else:
                first, last = max(0, left - pos), min(size, right - pos)
                current.stream.seek(src)
                if mode & 63:
                    literal(decode(current.stream.read(stored), size, mode)[first:last])
                else:
                    current.stream.seek(src + first)
                    for chunk in chunks(current.stream, last - first):
                        literal(chunk)
    flush()
    info = bytearray(16) + struct.pack(">I", len(blocks))
    for block in blocks:
        info.extend(struct.pack(">IIH", *block))
    info.extend(struct.pack(">I", 2))
    resource_size = current.members[1][1]
    cab_size = sum(row[0] for row in blocks) - resource_size
    for (offset, length), member in zip(((0, cab_size), (cab_size, resource_size)), current.members):
        info.extend(struct.pack(">QQI", offset, length, member[2]) + member[3] + b"\0")
    data, mode = encode(bytes(info))
    output.write(data)
    size = output.tell()
    output.seek(0)
    output.write(prefix + struct.pack(">QIII", size, len(data), len(info), 0xC0 | mode))
    return copies


def varint(value):
    data = bytearray()
    while value >= 128:
        data.append((value & 127) | 128)
        value >>= 7
    data.append(value)
    return bytes(data)


def write_patch(source, output, copies, patch):
    size = output.seek(0, 2)
    source_hash, target_hash = digest(source), digest(output)
    patch.write(struct.pack("<4sIQQ32s32s16x", b"QDP1", 1, source.seek(0, 2), size, source_hash, target_hash))
    compressor = zlib.compressobj(1)
    position = 0
    for start, src, length in [*copies, (size, 0, 0)]:
        if start > position:
            patch.write(compressor.compress(b"\x02" + varint(start - position)))
            output.seek(position)
            for chunk in chunks(output, start - position):
                patch.write(compressor.compress(chunk))
        if length:
            patch.write(compressor.compress(b"\x01" + varint(src) + varint(length)))
        position = start + length
    patch.write(compressor.compress(b"\0") + compressor.flush())
    return {"baseSha256": source_hash.hex(), "targetSha256": target_hash.hex(), "size": size}


def merge_checked(original, active, expanded, output, stack, temp):
    copies = write_bundle(active, merge(original, active, expanded), output)
    result = Bundle(output, stack.enter_context(tempfile.TemporaryFile(dir=temp)))
    expected = merge_index(original.index, active.index, expanded.index)
    require(result.index == expected and result.resource == active.resource, "Output index or resource mismatch")
    require(result.objects.keys() == active.objects.keys() | expanded.objects.keys(), "Object set mismatch")
    for key, obj in result.objects.items():
        source = active.objects.get(key) or expanded.objects[key]
        require(obj.type_id == source.type_id and
                (key == result.root.path_id or obj.get_raw_data() == source.get_raw_data()),
                f"Output object mismatch: {key}")
    return copies, result


def compose(base, inputs, output):
    """Fold independently materialized donors in the order supplied by OFCM."""
    require(len(inputs) >= 2, "At least two contributors required")
    if output.exists():
        raise FileExistsError(output)
    with tempfile.TemporaryDirectory(dir=output.parent) as temp:
        def read(stack, path):
            return Bundle(stack.enter_context(path.open("rb")),
                          stack.enter_context(tempfile.TemporaryFile(dir=temp)))

        with ExitStack() as original_files:
            original = read(original_files, base)
            current = inputs[0]
            for number, donor in enumerate(inputs[1:]):
                pending = Path(temp) / str(number)
                with ExitStack() as step:
                    active, expanded = read(step, current), read(step, donor)
                    stream = step.enter_context(pending.open("w+b"))
                    merge_checked(original, active, expanded, stream, step, temp)
                if number:
                    current.unlink()
                current = pending
        current.rename(output)


def rebase(base, current, extension, patch):
    if patch.exists():
        raise FileExistsError(patch)
    with tempfile.TemporaryDirectory(dir=patch.parent) as temp:
        with ExitStack() as stack:
            def read(path):
                return Bundle(stack.enter_context(path.open("rb")),
                              stack.enter_context(tempfile.TemporaryFile(dir=temp)))

            original, active, expanded = map(read, (base, current, extension))
            output = stack.enter_context(tempfile.TemporaryFile(dir=temp))
            copies, result = merge_checked(original, active, expanded, output, stack, temp)
            path = Path(temp) / "patch"
            with path.open("wb") as stream:
                report = write_patch(active.stream, output, copies, stream)
            report.update(objects=len(result.objects), paths=len(result.index["m_Container"]))
        if patch.exists():
            raise FileExistsError(patch)
        path.rename(patch)
        return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--input", dest="inputs", type=Path, action="append")
    parser.add_argument("--output", type=Path)
    for name in ("current", "extension", "patch"):
        parser.add_argument("--" + name, type=Path)
    parser.add_argument("--check-only", action="store_true")
    args = parser.parse_args()
    if args.check_only:
        if len(args.inputs or []) != 1 or any((args.output, args.current, args.extension, args.patch)):
            parser.error("--check-only requires a base and one input")
        check_only(args.base, args.inputs[0])
        raise SystemExit(0)
    if args.inputs and args.output and not any((args.current, args.extension, args.patch)):
        compose(args.base, args.inputs, args.output)
    elif len(args.inputs or []) == 1 and args.patch and not (args.current or args.extension or args.output):
        # Export only the author's additions, referenced to the unmodified baseline.
        print(json.dumps(rebase(args.base, args.base, args.inputs[0], args.patch)))
    elif all((args.current, args.extension, args.patch)) and not (args.inputs or args.output):
        print(json.dumps(rebase(args.base, args.current, args.extension, args.patch)))
    else:
        parser.error("Supply --input --patch, --input ... --output or --current --extension --patch")
