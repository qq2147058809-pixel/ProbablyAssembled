using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

// Economic records use decimal parsing independently of the native item codec.
internal static class FormalServerRoomJson
{
    private sealed class StrictReader : JsonTextReader
    {
        internal StrictReader(string raw, int depth) : base(new StringReader(raw))
        { MaxDepth = depth; DateParseHandling = DateParseHandling.None; FloatParseHandling = FloatParseHandling.Decimal; }
        public override bool Read()
        {
            var read = base.Read();
            if (read && (TokenType == JsonToken.Comment || TokenType == JsonToken.PropertyName && QuoteChar != '"'))
                throw new JsonReaderException("机房记录不是严格JSON。");
            return read;
        }
    }

    internal static JToken Parse(string raw, int depth)
    {
        RequireSyntax(raw);
        using var reader = new StrictReader(raw, depth);
        var token = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (reader.Read()) throw new JsonReaderException("机房记录包含多余内容。");
        return token;
    }

    private static readonly Regex token = new Regex(
        "\\G(?:[ \\t\\r\\n]+|\"(?:[^\"\\\\\\x00-\\x1f]|\\\\(?:[\"\\\\/bfnrt]|u[0-9a-fA-F]{4}))*\"|-?(?:0|[1-9][0-9]*)(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?(?![0-9A-Za-z.+-])|true|false|null|[{}\\[\\]:,])",
        RegexOptions.CultureInvariant);
    private static void RequireSyntax(string raw)
    {
        var position = 0; var comma = false;
        while (position < raw.Length)
        {
            var match = token.Match(raw, position);
            if (!match.Success) throw new JsonReaderException("机房记录含非法JSON标记。");
            position += match.Length;
            if (char.IsWhiteSpace(match.Value[0])) continue;
            if (comma && (match.Value == "}" || match.Value == "]")) throw new JsonReaderException("机房记录含尾随逗号。");
            comma = match.Value == ",";
        }
    }

    internal static T Decode<T>(JToken value)
    {
        RequireTypes(value, typeof(T));
        return value.ToObject<T>(JsonSerializer.Create(new JsonSerializerSettings {
            MissingMemberHandling = MissingMemberHandling.Error, MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            TypeNameHandling = TypeNameHandling.None, FloatParseHandling = FloatParseHandling.Decimal,
            DateParseHandling = DateParseHandling.None })) ?? throw new InvalidOperationException("机房记录不是对象。");
    }

    // The installed parser drops the scale of decimal zero (0.00000 -> 0.0).
    // Canonicalize zero on write so a committed day matches its frozen plan.
    private sealed class DecimalWriter : JsonConverter
    {
        public override bool CanConvert(Type type) => type == typeof(decimal);
        public override bool CanRead => false;
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            var number = (decimal)value!;
            writer.WriteValue(number == 0m ? 0m : number);
        }
        public override object ReadJson(JsonReader reader, Type type, object? existing, JsonSerializer serializer) =>
            throw new NotSupportedException();
    }
    private static readonly JsonConverter decimalWriter = new DecimalWriter();
    internal static string Serialize(object value) => JsonConvert.SerializeObject(value, Formatting.None,
        new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None, DateParseHandling = DateParseHandling.None,
            Converters = { decimalWriter } });

    internal static void RequireTypes(JToken value, Type type)
    {
        var nullable = Nullable.GetUnderlyingType(type);
        if (nullable != null) { if (value.Type == JTokenType.Null) return; RequireTypes(value, nullable); return; }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            if (value is not JArray array) throw new InvalidOperationException("机房列表字段无效。");
            foreach (var entry in array) RequireTypes(entry, type.GetGenericArguments()[0]);
            return;
        }
        if (type == typeof(string)) { Require(value.Type == JTokenType.String); return; }
        if (type == typeof(bool)) { Require(value.Type == JTokenType.Boolean); return; }
        if (type == typeof(decimal)) { Require(value.Type is JTokenType.Integer or JTokenType.Float); return; }
        if (type.IsPrimitive) { Require(value.Type == JTokenType.Integer); return; }
        if (value is not JObject obj) throw new InvalidOperationException("机房记录缺少对象。");
        var properties = Properties(type).ToDictionary(property => property.Name, StringComparer.Ordinal);
        foreach (var field in obj.Properties())
        {
            if (!properties.TryGetValue(field.Name, out var property)) throw new InvalidOperationException("机房字段不支持：" + field.Name);
            RequireTypes(field.Value, property.PropertyType);
        }
    }
    // Persisted schemas are finite; never enumerate members of arbitrary runtime types.
    internal static System.Reflection.PropertyInfo[] Properties(Type type)
    {
        if (type == typeof(ServerRoomState.Document)) return typeof(ServerRoomState.Document).GetProperties();
        if (type == typeof(ServerRoomState.Upgrade)) return typeof(ServerRoomState.Upgrade).GetProperties();
        if (type == typeof(ServerRoomState.RackReference)) return typeof(ServerRoomState.RackReference).GetProperties();
        if (type == typeof(ServerRoomState.Coin)) return typeof(ServerRoomState.Coin).GetProperties();
        if (type == typeof(ServerRoomState.Maintenance)) return typeof(ServerRoomState.Maintenance).GetProperties();
        if (type == typeof(ServerRoomState.AutoSalePolicy)) return typeof(ServerRoomState.AutoSalePolicy).GetProperties();
        if (type == typeof(ServerRoomState.MarketState)) return typeof(ServerRoomState.MarketState).GetProperties();
        if (type == typeof(ServerRoomState.Quote)) return typeof(ServerRoomState.Quote).GetProperties();
        if (type == typeof(ServerRoomState.Lease)) return typeof(ServerRoomState.Lease).GetProperties();
        if (type == typeof(ServerRoomState.VisitState)) return typeof(ServerRoomState.VisitState).GetProperties();
        if (type == typeof(ServerRoomLedger.Amounts)) return typeof(ServerRoomLedger.Amounts).GetProperties();
        if (type == typeof(ServerRoomLedger.Day)) return typeof(ServerRoomLedger.Day).GetProperties();
        if (type == typeof(ServerRoomLedger.State)) return typeof(ServerRoomLedger.State).GetProperties();
        if (type == typeof(ServerRoomNetworkModel.State)) return typeof(ServerRoomNetworkModel.State).GetProperties();
        if (type == typeof(ServerOrderCatalog.Model)) return typeof(ServerOrderCatalog.Model).GetProperties();
        if (type == typeof(ServerOrderRules.Document)) return typeof(ServerOrderRules.Document).GetProperties();
        if (type == typeof(ServerOrderRules.Order)) return typeof(ServerOrderRules.Order).GetProperties();
        if (type == typeof(ServerOrderRules.Purchase)) return typeof(ServerOrderRules.Purchase).GetProperties();
        throw new InvalidOperationException("未允许的机房存档类型：" + type.FullName);
    }

    private static void Require(bool condition)
    { if (!condition) throw new InvalidOperationException("机房字段类型无效，保留原文。"); }
}
