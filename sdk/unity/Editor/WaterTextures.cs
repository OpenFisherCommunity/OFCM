// Editor-only BC7 encoder for tiled surface maps, including packed material channels.
using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ofcm.Authoring
{
    public static class WaterTextures
    {
        /// <summary>Write one complete BC7 slice. Call array.Apply(false, true) after the last slice.</summary>
        public static void WriteSlice(Texture2DArray array, int index, Color32[] pixels)
        {
            if (!array || !array.isReadable || array.format != TextureFormat.BC7)
                throw new ArgumentException("Expected a writable BC7 texture array", nameof(array));
            if (index < 0 || index >= array.depth)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (pixels == null || pixels.Length != array.width * array.height)
                throw new ArgumentException("Expected width × height RGBA pixels", nameof(pixels));
            bool repeatX = Repeat(array.wrapModeU), repeatY = Repeat(array.wrapModeV);
            bool linear = !array.isDataSRGB;
            var src = new Texture2D(array.width, array.height, TextureFormat.RGBA32, array.mipmapCount, linear);
            try
            {
                src.SetPixels32(pixels);
                src.Apply(true, false);
                bool aligned = (src.width | src.height) % 4 == 0;
                for (int m = 0; m < src.mipmapCount; m++)
                {
                    int w = Math.Max(1, src.width >> m), h = Math.Max(1, src.height >> m);
                    if (aligned && WholeBlocks(w, h)) continue;
                    WritePadded(array, index, m, src.GetPixels32(m), w, h, linear, repeatX, repeatY);
                }
                if (!aligned) return;
                Compress(src);
                if (src.mipmapCount != array.mipmapCount)
                    throw new InvalidOperationException("BC7 encoder changed the mip count");
                for (int m = 0; m < src.mipmapCount; m++)
                {
                    int w = Math.Max(1, src.width >> m), h = Math.Max(1, src.height >> m);
                    if (WholeBlocks(w, h)) Copy(src, m, array, index, m, w, h);
                }
            }
            finally { Object.DestroyImmediate(src); }
        }

        static bool Repeat(TextureWrapMode mode)
        {
            if (mode == TextureWrapMode.Repeat) return true;
            if (mode == TextureWrapMode.Clamp) return false;
            throw new ArgumentException("Surface wrap must be Repeat or Clamp");
        }

        // The editor can leave the right/bottom partial blocks unencoded in NPOT mips.
        // Single-block tail levels use the normal encoder. Keep the logical mip size.
        static bool WholeBlocks(int w, int h) =>
            ((w | h) & 3) == 0 || (w == h && w <= 2);

        static void WritePadded(Texture2DArray array, int index, int mip, Color32[] pixels,
                                int w, int h, bool linear, bool repeatX, bool repeatY)
        {
            int pitch = (w + 3) & ~3, rows = (h + 3) & ~3;
            var padded = new Color32[pitch * rows];
            for (int y = 0; y < rows; y++)
            {
                int sy = repeatY ? y % h : Math.Min(y, h - 1);
                for (int x = 0; x < pitch; x++)
                {
                    int sx = repeatX ? x % w : Math.Min(x, w - 1);
                    padded[y * pitch + x] = pixels[sy * w + sx];
                }
            }
            var tile = new Texture2D(pitch, rows, TextureFormat.RGBA32, false, linear);
            try
            {
                tile.SetPixels32(padded);
                tile.Apply(false, false);
                Compress(tile);
                Copy(tile, 0, array, index, mip, w, h);
            }
            finally { Object.DestroyImmediate(tile); }
        }

        static void Compress(Texture2D texture)
        {
            EditorUtility.CompressTexture(texture, TextureFormat.BC7, TextureCompressionQuality.Normal);
            if (texture.format != TextureFormat.BC7)
                throw new InvalidOperationException("BC7 compression unavailable");
        }

        static void Copy(Texture2D src, int level, Texture2DArray array, int index, int mip, int w, int h)
        {
            var bytes = src.GetPixelData<byte>(level);
            if (bytes.Length != ((w + 3) / 4) * ((h + 3) / 4) * 16)
                throw new InvalidOperationException($"BC7 slice {index}, mip {mip} ({w}×{h}): {bytes.Length} bytes");
            // Modes 0..7 each set at least one bit in the first byte of the block.
            for (int i = 0; i < bytes.Length; i += 16)
                if (bytes[i] == 0)
                    throw new InvalidOperationException($"BC7 slice {index}, mip {mip} ({w}×{h}): invalid block {i / 16}");
            array.SetPixelData(bytes, mip, index);
        }
    }
}
