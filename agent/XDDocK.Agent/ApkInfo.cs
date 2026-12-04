using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace XDDocK.Agent;

/// <summary>What an APK file says about itself in its (binary) AndroidManifest.xml: enough to offer it to a phone.</summary>
public sealed record ApkInfo(string Package, long VersionCode, string VersionName)
{
    private const int VersionCodeAttr = 0x0101021b, VersionNameAttr = 0x0101021c;
    private const int MaxManifest = 4 * 1024 * 1024;

    /// <summary>Reads the manifest of an APK; null when the file is not an APK or its manifest cannot be read.</summary>
    public static ApkInfo? Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("AndroidManifest.xml");
            if (entry is null || entry.Length is <= 8 or > MaxManifest) return null;
            var bytes = new byte[entry.Length];
            using (var stream = entry.Open()) stream.ReadExactly(bytes);
            return Parse(bytes);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Parses Android's binary XML up to the &lt;manifest&gt; element; null when it is not one.</summary>
    internal static ApkInfo? Parse(ReadOnlySpan<byte> xml)
    {
        try
        {
            if (xml.Length < 8 || U16(xml, 0) != 0x0003) return null;
            string[] strings = [];
            uint[] ids = [];
            var at = (int)U16(xml, 2);
            while (at + 8 <= xml.Length)
            {
                int type = U16(xml, at), header = U16(xml, at + 2), size = (int)U32(xml, at + 4);
                if (size < 8 || header < 8 || at + size > xml.Length) return null;
                var chunk = xml.Slice(at, size);
                if (type == 0x0001) strings = Strings(chunk);
                else if (type == 0x0180)
                {
                    ids = new uint[(size - header) / 4];
                    for (var i = 0; i < ids.Length; i++) ids[i] = U32(chunk, header + i * 4);
                }
                else if (type == 0x0102) return Manifest(chunk, header, strings, ids);
                at += size;
            }
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or ArgumentException) { }
        return null;
    }

    private static ApkInfo? Manifest(ReadOnlySpan<byte> chunk, int header, string[] strings, uint[] ids)
    {
        string Text(uint index) => index < strings.Length ? strings[index] : "";
        if (Text(U32(chunk, header + 4)) != "manifest") return null; // the first element of a manifest is <manifest>
        int start = header + U16(chunk, header + 8), each = U16(chunk, header + 10), count = U16(chunk, header + 12);
        if (each < 20) return null;
        string? package = null, versionName = null;
        long? versionCode = null;
        for (var i = 0; i < count; i++)
        {
            var a = chunk.Slice(start + i * each, 20);
            uint name = U32(a, 4), raw = U32(a, 8), data = U32(a, 16);
            var dataType = a[15];
            var id = name < ids.Length ? ids[name] : 0;
            string Value() => dataType == 0x03 ? Text(data) : raw != 0xFFFFFFFF ? Text(raw) : data.ToString();
            if (id == VersionCodeAttr || (id == 0 && Text(name) == "versionCode")) versionCode = dataType == 0x03 ? long.Parse(Text(data)) : data;
            else if (id == VersionNameAttr || (id == 0 && Text(name) == "versionName")) versionName = Value();
            else if (id == 0 && Text(name) == "package") package = Value();
        }
        return package is { Length: > 0 } && versionCode is { } code ? new ApkInfo(package, code, versionName ?? "") : null;
    }

    private static string[] Strings(ReadOnlySpan<byte> pool)
    {
        int count = (int)U32(pool, 8), start = (int)U32(pool, 20);
        var utf8 = (U32(pool, 16) & 0x100) != 0;
        int offsets = U16(pool, 2);
        var result = new string[count];
        for (var i = 0; i < count; i++)
        {
            var at = start + (int)U32(pool, offsets + i * 4);
            if (utf8)
            {
                at += (pool[at] & 0x80) != 0 ? 2 : 1; // the length in characters, not needed
                int length = pool[at++];
                if ((length & 0x80) != 0) length = ((length & 0x7F) << 8) | pool[at++];
                result[i] = Encoding.UTF8.GetString(pool.Slice(at, length));
            }
            else
            {
                int length = U16(pool, at);
                at += 2;
                if ((length & 0x8000) != 0) { length = ((length & 0x7FFF) << 16) | U16(pool, at); at += 2; }
                result[i] = Encoding.Unicode.GetString(pool.Slice(at, length * 2));
            }
        }
        return result;
    }

    private static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(at, 2));
    private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at, 4));
}
