using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using PCExpansion.FormalR02;

namespace PCExpansion;

// Serialization of this project's plans, with explicit custody DTO converters.
// This is not a substitute for the native codec or for the publication gate.
internal static class WorkroomJson
{
    internal static readonly JsonSerializerSettings Settings = CreateSettings();
    private static JsonSerializerSettings CreateSettings()
    {
        var settings = new JsonSerializerSettings { DateParseHandling = DateParseHandling.None, MaxDepth = 512,
            Culture = CultureInfo.InvariantCulture, NullValueHandling = NullValueHandling.Include, FloatFormatHandling = FloatFormatHandling.String };
        settings.Converters.Add(new CustodyConverter());
        return settings;
    }
    internal static string Serialize<T>(T value, JsonSerializerSettings? options = null) => Token(value, options).ToString(Formatting.None);
    internal static byte[] Utf8<T>(T value, JsonSerializerSettings? options = null) => Encoding.UTF8.GetBytes(Serialize(value, options));
    internal static void Serialize<T>(System.IO.Stream output,T value,JsonSerializerSettings? options=null)
    {
        using var text=new System.IO.StreamWriter(output,new UTF8Encoding(false),8192,true);
        using var writer=new JsonTextWriter(text){CloseOutput=false,Formatting=Formatting.None};
        JsonSerializer.Create(options??Settings).Serialize(writer,value);writer.Flush();text.Flush();
    }
    internal static JToken Token<T>(T value, JsonSerializerSettings? options = null) => value == null ? JValue.CreateNull() : JToken.FromObject(value, JsonSerializer.Create(options ?? Settings));
    internal static T? Deserialize<T>(string raw, JsonSerializerSettings? options = null)
    {
        var token = StoredJson.Parse(raw); var serializer = JsonSerializer.Create(options ?? Settings);
        RequireTypes(token, typeof(T), serializer); return token.ToObject<T>(serializer);
    }
    private static void RequireTypes(JToken token, Type type, JsonSerializer serializer)
    {
        var nullable = Nullable.GetUnderlyingType(type);
        if (token.Type == JTokenType.Null)
        { if (!type.IsValueType || nullable != null) return; throw new JsonException("非空值字段为null。"); }
        type = nullable ?? type;
        if (typeof(JToken).IsAssignableFrom(type)) return;
        if (CustodyConverter.Handles(type)) return; // Exact manual converters validate these DTOs.
        if (type == typeof(string)) { if (token.Type != JTokenType.String) throw new JsonException("字符串字段类型无效。"); return; }
        if (type == typeof(bool)) { if (token.Type != JTokenType.Boolean) throw new JsonException("布尔字段类型无效。"); return; }
        if (type.IsEnum || type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
        { if (token.Type != JTokenType.Integer) throw new JsonException("整数字段类型无效。"); return; }
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
        {
            if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float &&
                !(type != typeof(decimal) && token.Type == JTokenType.String && new[] { "NaN", "Infinity", "-Infinity" }.Contains(token.Value<string>())))
                throw new JsonException("浮点字段类型无效。");
            return;
        }
        if (type == typeof(byte[])) { if (token.Type != JTokenType.String) throw new JsonException("字节字段必须为base64。"); Convert.FromBase64String(token.Value<string>()!); return; }
        var contract = serializer.ContractResolver.ResolveContract(type);
        if (contract is JsonDictionaryContract dictionary)
        {
            if (token is not JObject map) throw new JsonException("映射字段必须为对象。");
            foreach (var field in map.Properties()) RequireTypes(field.Value, dictionary.DictionaryValueType!, serializer);
        }
        else if (contract is JsonArrayContract array)
        {
            if (token is not JArray values) throw new JsonException("列表字段必须为数组。");
            foreach (var item in values) RequireTypes(item, array.CollectionItemType!, serializer);
        }
        else if (contract is JsonObjectContract obj)
        {
            if (token is not JObject value) throw new JsonException("结构字段必须为对象。");
            foreach (var field in value.Properties())
            {
                var property = obj.Properties.FirstOrDefault(p => p.PropertyName == field.Name && !p.Ignored);
                if (property != null) RequireTypes(field.Value, property.PropertyType!, serializer);
                else if (obj.Properties.Any(p => string.Equals(p.PropertyName, field.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new JsonException("字段大小写不匹配：" + field.Name);
            }
        }
    }

    private sealed class CustodyConverter : JsonConverter
    {
        private static readonly Type[] types = { typeof(WorkroomItemCodec.Snapshot), typeof(WorkroomItemCodec.Node), typeof(WorkroomStorageState.Record),
            typeof(WorkroomMachineAssembly.MachineInfo), typeof(WorkroomComponentParts.PartInfo), typeof(WorkroomComponentParts.ClaimInfo), typeof(WorkroomCrateContents.Document) };
        internal static bool Handles(Type type) => types.Contains(type);
        public override bool CanConvert(Type type) => Handles(type);
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            JToken token = value is WorkroomStorageState.Record record ? StorageDocumentCodec.RecordToken(record) :
                value is WorkroomItemCodec.Node node ? ItemSnapshotCodec.NodeToken(node) : ItemSnapshotCodec.ToToken(value);
            token.WriteTo(writer);
        }
        public override object? ReadJson(JsonReader reader, Type type, object? existing, JsonSerializer serializer)
        {
            var token = JToken.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (token.Type == JTokenType.Null) return null;
            if (type == typeof(WorkroomItemCodec.Snapshot)) return ItemSnapshotCodec.ReadSnapshot((JObject)token);
            if (type == typeof(WorkroomStorageState.Record)) return StorageDocumentCodec.ReadRecord((JObject)token);
            if (type == typeof(WorkroomMachineAssembly.MachineInfo)) return ItemSnapshotCodec.FromToken<WorkroomMachineAssembly.MachineInfo>(token);
            if (type == typeof(WorkroomComponentParts.PartInfo)) return ItemSnapshotCodec.FromToken<WorkroomComponentParts.PartInfo>(token);
            if (type == typeof(WorkroomComponentParts.ClaimInfo)) return ItemSnapshotCodec.FromToken<WorkroomComponentParts.ClaimInfo>(token);
            if (type == typeof(WorkroomCrateContents.Document)) return ItemSnapshotCodec.FromToken<WorkroomCrateContents.Document>(token);
            throw new NotSupportedException("节点只能在完整物品快照中读取。");
        }
    }
}

internal static class FormalJsonFields
{
    internal static IEnumerable<JProperty> Properties(this JToken value) => (value as JObject ?? throw new JsonException("记录必须为对象。")).Properties();
    internal static IEnumerable<JToken> Elements(this JToken value) => value is JArray array ? array : throw new JsonException("记录必须为数组。");
    internal static int IntValue(this JToken value) => value.Type == JTokenType.Integer ? value.Value<int>() : throw new JsonException("记录必须为整数。");
    internal static long LongValue(this JToken value) => value.Type == JTokenType.Integer ? value.Value<long>() : throw new JsonException("记录必须为长整数。");
    internal static bool BoolValue(this JToken value) => value.Type == JTokenType.Boolean ? value.Value<bool>() : throw new JsonException("记录必须为布尔值。");
    internal static string? TextValue(this JToken value) => value.Type == JTokenType.Null ? null : value.Type == JTokenType.String ? value.Value<string>() : throw new JsonException("记录必须为字符串。");
    internal static JToken Required(this JToken value, string name) => value is JObject obj && obj.TryGetValue(name, StringComparison.Ordinal, out var token)
        ? token : throw new JsonException("记录缺少字段：" + name);
    internal static bool TryField(this JToken value, string name, out JToken token)
    { token = null!; return value is JObject obj && obj.TryGetValue(name, StringComparison.Ordinal, out token); }
    internal static bool TryInt(this JToken value, out int number)
    {
        var ok = TryInteger(value, int.MinValue, int.MaxValue, out var integer);
        number = ok ? (int)integer : 0; return ok;
    }
    internal static bool TryLong(this JToken value, out long number)
    {
        var ok = TryInteger(value, long.MinValue, long.MaxValue, out var integer);
        number = ok ? (long)integer : 0; return ok;
    }
    private static bool TryInteger(JToken value, BigInteger minimum, BigInteger maximum, out BigInteger number)
    {
        number = 0;
        if (value.Type != JTokenType.Integer || value is not JValue scalar) return false;
        switch (scalar.Value)
        {
            case BigInteger n: number = n; break;
            case long n: number = n; break;
            case ulong n: number = n; break;
            case int n: number = n; break;
            case uint n: number = n; break;
            case short n: number = n; break;
            case ushort n: number = n; break;
            case byte n: number = n; break;
            case sbyte n: number = n; break;
            default: return false;
        }
        return number >= minimum && number <= maximum;
    }

}

internal static class FormalOperationsHash
{
    internal static byte[] Bytes(byte[] data) { using var sha = SHA256.Create(); return sha.ComputeHash(data); }
    internal static byte[] Bytes(ReadOnlySpan<byte> data) => Bytes(data.ToArray());
    internal static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");
    internal static uint UInt32(ReadOnlySpan<byte> data) => (uint)(data[0] | data[1] << 8 | data[2] << 16 | data[3] << 24);
}
