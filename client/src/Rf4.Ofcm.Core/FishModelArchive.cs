using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;

namespace Rf4.Ofcm.Core;

/// <summary>One validated entry in a LIF6 model archive. Payloads remain on disk until requested.</summary>
public sealed record FishModelRecord(string ModelId, string Name, string Description, string FileName, long Start, int Size)
{
    public BinaryReader Open()
    {
        var file = File.OpenRead(FileName);
        try
        {
            if (Start < 0 || Size < 16 || Start > file.Length - Size)
                throw new InvalidDataException($"Model '{ModelId}' was truncated.");
            file.Position = Start;
            return new BinaryReader(file);
        }
        catch { file.Dispose(); throw; }
    }
}

public static class FishModelArchive
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    internal static bool ValidKey(string key) => Regex.IsMatch(key, @"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z");

    private static string ReadText(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        if (length is < 1 or > 8192) throw new InvalidDataException("Invalid fish text length.");
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        string text = Utf8.GetString(bytes);
        if (string.IsNullOrWhiteSpace(text) || text.IndexOf('\0') >= 0)
            throw new InvalidDataException("Empty or invalid fish text.");
        return text;
    }

    public static IReadOnlyDictionary<string, FishModelRecord> Index(string fileName)
    {
        string path = Path.GetFullPath(fileName);
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (reader.ReadUInt32() != 0x3646494c) throw new InvalidDataException("Expected LIF6 model archive.");
        int count = reader.ReadInt32();
        if (count is < 1 or > 4096) throw new InvalidDataException("Invalid model count.");
        var result = new Dictionary<string, FishModelRecord>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            string key = ReadText(reader), name = ReadText(reader), about = ReadText(reader);
            int size = reader.ReadInt32();
            long start = file.Position;
            if (!ValidKey(key) || size is < 2048 or > 24000000 || start > file.Length - size)
                throw new InvalidDataException($"Invalid fish model record '{key}'.");
            int n = reader.ReadInt32(), indices = reader.ReadInt32();
            int color = reader.ReadInt32(), normal = reader.ReadInt32();
            if (n is < 30 or > 65000 || indices is < 90 or > 600000 || indices % 3 != 0 ||
                color < 1 || normal < 0 || 16L + 32L * n + 4L * indices + color + normal != size)
                throw new InvalidDataException($"Invalid model geometry '{key}'.");
            if (!result.TryAdd(key, new(key, name, about, path, start, size)))
                throw new InvalidDataException($"Duplicate fish model '{key}'.");
            file.Position = start + size;
        }
        if (file.Position != file.Length) throw new InvalidDataException("Unexpected trailing fish model data.");
        return new ReadOnlyDictionary<string, FishModelRecord>(result);
    }
}
