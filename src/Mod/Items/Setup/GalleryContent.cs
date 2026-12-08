using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PCExpansion;

// The host retains the item identities for saves. Only an accepted package enables new visits and the second room.
internal static class GalleryContent
{
    internal const string ModId = "pcexpansiongallery";
    internal const string Channel = ModId + ":catalog_v1";
    internal const string Accepted = "gallery_accepted_v1";
    private static IReadOnlyDictionary<string, byte[]>? images;
    private static Dictionary<string, Rect>? exhibitBounds;
    internal static Rect ExhibitBounds(string name) => exhibitBounds![name];
    internal static bool Enabled => images != null;

    internal static void Accept(IReadOnlyDictionary<string, byte[]> files)
    {
        Texture2D? probe = null;
        bool CanDecode(byte[] data)
        {
            probe ??= new Texture2D(2, 2, TextureFormat.RGBA32, false);
            return ImageConversion.LoadImage(probe, data, false);
        }
        try { AcceptWithDecoder(files, CanDecode); }
        finally { if (probe != null) UnityEngine.Object.Destroy(probe); }
    }

    private static void AcceptWithDecoder(IReadOnlyDictionary<string, byte[]> files, Func<byte[], bool> canDecode)
    {
        if (!files.TryGetValue("catalog.json", out var catalog)) throw new InvalidDataException("缺少展室目录。");
        var manifest = ContentJson.ParseObject(ContentJson.Utf8(catalog));
        if (manifest["models"] is not JArray models || models.Count != GalleryCatalog.All.Count ||
            manifest["images"] is not JObject metadata || metadata.Count != models.Count * 2 + 3)
            throw new InvalidDataException("展室型号目录不完整。");
        var received = images == null ? new Dictionary<string, byte[]>(StringComparer.Ordinal) : null;
        var bounds = new Dictionary<string, Rect>(StringComparer.Ordinal);
        void Add(string name, int width = 0, int height = 0)
        {
            if (!files.TryGetValue(name, out var png) || png.Length < 45 ||
                png[0] != 137 || png[1] != 80 || png[2] != 78 || png[3] != 71 ||
                png[4] != 13 || png[5] != 10 || png[6] != 26 || png[7] != 10 ||
                png[12] != 73 || png[13] != 72 || png[14] != 68 || png[15] != 82 ||
                width != 0 && (ReadInt32BigEndian(png, 16) != width || ReadInt32BigEndian(png, 20) != height) ||
                (string?)metadata[name]?["sha256"] != FormalOperationsHash.Hex(FormalOperationsHash.Bytes(png)))
                throw new InvalidDataException("展室资源与目录不符：" + name);
            if (received != null)
            {
                if (!HasCompletePngChunks(png) || !canDecode(png)) throw new InvalidDataException("展室图片解码失败：" + name);
                received.Add(name, (byte[])png.Clone());
            }
            else if (!images![name].SequenceEqual(png))
                throw new InvalidDataException("展室已启用，资源已更改：" + name);
        }
        foreach (var model in GalleryCatalog.All)
        {
            var row = models[model.Index];
            if (row.Type != JTokenType.Object || (string?)row["key"] != model.Key ||
                (int?)row["year"] != model.Year || (int?)row["width"] != model.Width || (int?)row["height"] != model.Height)
                throw new InvalidDataException("展室型号或占格不匹配：" + model.Id);
            Add("gallery_" + model.Key + ".png", model.Width * 64, model.Height * 64);
            var exhibit = "gallery_exhibit_" + model.Key;
            Add(exhibit + ".png", 256, 256);
            if (metadata[exhibit + ".png"]?["bounds"] is not JArray rect || rect.Count != 4)
                throw new InvalidDataException("缺少展柜边界：" + exhibit);
            var x = (int)rect[0]; var y = (int)rect[1]; var w = (int)rect[2]; var h = (int)rect[3];
            if (x < 0 || y < 0 || w < 1 || h < 1 || w > 256 || h > 256 || x > 256 - w || y > 256 - h)
                throw new InvalidDataException("展柜边界超出画布：" + exhibit);
            var next = new Rect(x, y, w, h);
            if (received == null && !exhibitBounds![exhibit].Equals(next))
                throw new InvalidDataException("展室已启用，展柜边界已更改：" + exhibit);
            bounds.Add(exhibit, next);
        }
        Add("gallery_blind_box.png", 64, 64);
        Add("gallery_sign_right.png");
        Add("gallery_sign_left.png");
        if (files.Count != GalleryCatalog.All.Count * 2 + 4) throw new InvalidDataException("展室资源目录含未知项目。");
        if (received == null) return;
        ForgetSprites();
        exhibitBounds = bounds;
        images = received;
    }

    // Called once per image on cold publication. A decoder may return pixels for an incomplete stream.
    private static bool HasCompletePngChunks(byte[] png)
    {
        const int header = 0x49484452;  // IHDR
        const int imageData = 0x49444154;  // IDAT
        const int end = 0x49454E44;  // IEND
        bool hasData = false;
        for (int offset = 8; offset <= png.Length - 12;)
        {
            int length = ReadInt32BigEndian(png, offset);
            if (length < 0 || length > png.Length - offset - 12) return false;
            int type = ReadInt32BigEndian(png, offset + 4);
            if (type == header && (offset != 8 || length != 13)) return false;

            int checksumOffset = offset + 8 + length;
            uint crc = uint.MaxValue;
            for (int i = offset + 4; i < checksumOffset; i++)
            {
                crc ^= png[i];
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320u;
            }
            if (~crc != unchecked((uint)ReadInt32BigEndian(png, checksumOffset))) return false;

            offset = checksumOffset + 4;
            if (type == imageData && length > 0) hasData = true;
            if (type == end) return hasData && length == 0 && offset == png.Length;
        }
        return false;
    }

    private static int ReadInt32BigEndian(byte[] png, int offset) =>
        png[offset] << 24 | png[offset + 1] << 16 | png[offset + 2] << 8 | png[offset + 3];

    internal static bool TryImage(string filename, out byte[] bytes)
    {
        if (images != null && images.TryGetValue(filename, out bytes)) return true;
        bytes = Array.Empty<byte>();
        return false;
    }

    internal static void Disable()
    {
        if (images == null) return;
        images = null;
        exhibitBounds = null;
        ForgetSprites();
    }

    private static void ForgetSprites()
    {
        ItemSprites.ForgetPlatform(ItemIds());
        static IEnumerable<string> ItemIds()
        {
            yield return GalleryCatalog.BoxId;
            foreach (var model in GalleryCatalog.All) yield return model.Id;
        }
    }
}
