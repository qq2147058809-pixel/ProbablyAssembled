using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

// Persisted text format shared by item snapshots and business records.
// No game state or native item graph is accessed here.
internal static class StoredJson
{
    internal const int MaxDecodedBytes = 256 * 1024 * 1024;
    internal static JToken Parse(string raw)
    {
        var json = DecodeJson(raw);
        using (var input = new StringReader(json))
        using (var reader = new JsonTextReader(input) { DateParseHandling = DateParseHandling.None, MaxDepth = 512 })
        {
            var token = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error, CommentHandling = CommentHandling.Ignore });
            if (reader.Read()) throw Error("JSON尾部有额外内容");
            return token;
        }
    }
    internal static JObject ParseObject(string raw) => Parse(raw) as JObject ?? throw Error("JSON对象不是对象");
    internal static string Encode(JToken value)
    {
        var json = value.ToString(Formatting.None); var bytes = Encoding.UTF8.GetBytes(json);
        if (bytes.Length > MaxDecodedBytes) throw Error("记录超过支持大小");
        if (json.Length < 4096) return json;
        using (var output = new MemoryStream())
        {
            using (var zip = new GZipStream(output, System.IO.Compression.CompressionLevel.Fastest, true)) zip.Write(bytes, 0, bytes.Length);
            var packed = "PCGZ3:" + Convert.ToBase64String(output.ToArray()); return packed.Length < json.Length ? packed : json;
        }
    }
    internal static string DecodeJson(string raw)
    {
        if (!raw.StartsWith("PCGZ3:", StringComparison.Ordinal)) { if (Encoding.UTF8.GetByteCount(raw) > MaxDecodedBytes) throw Error("记录超过支持大小"); return raw; }
        if (raw.Length - 6 > (long)MaxDecodedBytes * 4 / 3 + 4) throw Error("压缩记录过大");
        using (var input = new MemoryStream(Convert.FromBase64String(raw.Substring(6))))
        using (var zip = new GZipStream(input, CompressionMode.Decompress))
        using (var output = new MemoryStream())
        {
            var buffer = new byte[81920]; int count;
            while ((count = zip.Read(buffer, 0, buffer.Length)) != 0) { if (output.Length + count > MaxDecodedBytes) throw Error("解压记录过大"); output.Write(buffer, 0, count); }
            return new UTF8Encoding(false, true).GetString(output.ToArray());
        }
    }
    internal static bool Equal(JToken? a, JToken? b)
    {
        if (a == null || b == null) return a == null && b == null;
        if (a.Type != b.Type) return false;
        if (a is JObject left && b is JObject right) return left.Count == right.Count && left.Properties().All(p => right.TryGetValue(p.Name, StringComparison.Ordinal, out var other) && Equal(p.Value, other));
        if (a is JArray aa && b is JArray bb) return aa.Count == bb.Count && aa.Zip(bb, Equal).All(n => n);
        // Exact primitive values have identical JSON without allocating two
        // writers per field. Floats keep the original spelling comparison
        // (decimal scale, signed zero and non-finite values included).
        if (a is JValue av && b is JValue bv)
        {
            if (a.Type == JTokenType.Null) return true;
            if ((a.Type == JTokenType.String || a.Type == JTokenType.Boolean || a.Type == JTokenType.Integer) &&
                av.Value != null && bv.Value != null && av.Value.GetType() == bv.Value.GetType())
                return av.Value.Equals(bv.Value);
        }
        return a.ToString(Formatting.None) == b.ToString(Formatting.None);
    }
    private static InvalidOperationException Error(string message) =>
        new InvalidOperationException(message + "；原记录保留，拒绝继续物品交接。");
}
