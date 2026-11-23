using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

// Newtonsoft supplies the detached tree. The small syntax pass retains the
// original strict JSON contract (its reader otherwise accepts JSON extensions).
internal static class ContentJson
{
    internal static string Utf8(byte[] bytes)
    {
        var value = new UTF8Encoding(false, true).GetString(bytes);
        return value.Length > 0 && value[0] == '\uFEFF' ? value.Substring(1) : value;
    }

    internal static JObject ParseObject(string json)
    {
        new Syntax(json).Validate();
        using var input = new StringReader(json);
        using var reader = new JsonTextReader(input) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 };
        var value = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (reader.Read()) throw new FormatException("JSON含尾部内容。");
        return Object(value);
    }

    internal static JObject Object(JToken? value) => value as JObject ??
        throw new FormatException("配置字段必须为对象。");
    internal static string String(JToken? value) => value?.Type == JTokenType.String
        ? value.Value<string>()! : throw new FormatException("配置字段必须为字符串。");
    internal static string? NullableString(JToken? value) => value?.Type == JTokenType.Null ? null : String(value);
    internal static bool Boolean(JToken? value) => value?.Type == JTokenType.Boolean
        ? value.Value<bool>() : throw new FormatException("配置字段必须为布尔值。");
    internal static int Integer(JToken? value)
    {
        if (value?.Type != JTokenType.Integer) throw new FormatException("配置字段必须为整数。");
        if (!int.TryParse(value.ToString(Formatting.None), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var number)) throw new FormatException("配置整数字段越界。");
        return number;
    }
    internal static Dictionary<string, string> StringMap(JObject value)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in value.Properties()) result.Add(field.Name, String(field.Value));
        return result;
    }
    internal static void Fields(JObject value, params string[] names)
    {
        if (!new HashSet<string>(value.Properties().Select(field => field.Name), StringComparer.Ordinal).SetEquals(names))
            throw new FormatException("剧情配置字段不完整或含未知字段。");
    }

    private sealed class Syntax
    {
        private readonly string text;
        private int at;
        internal Syntax(string text) { this.text = text; }
        internal void Validate()
        {
            Value(0);
            White();
            if (at != text.Length) Fail();
        }
        private void Value(int depth)
        {
            White();
            if (at == text.Length) Fail();
            var c = text[at];
            if (c == '{' || c == '[')
            {
                if (depth >= 64) Fail();
                at++;
                White();
                var close = c == '{' ? '}' : ']';
                if (Take(close)) return;
                while (true)
                {
                    if (c == '{') { Quoted(); White(); Require(':'); }
                    Value(depth + 1);
                    White();
                    if (Take(close)) return;
                    Require(',');
                    White();
                }
            }
            if (c == '"') { Quoted(); return; }
            if (c == 't') { Literal("true"); return; }
            if (c == 'f') { Literal("false"); return; }
            if (c == 'n') { Literal("null"); return; }
            Number();
        }
        private void Quoted()
        {
            Require('"');
            while (at < text.Length)
            {
                var c = text[at++];
                if (c == '"') return;
                if (c < 0x20) Fail();
                if (c == '\\')
                {
                    if (at == text.Length) Fail();
                    c = text[at++];
                    if (c == 'u')
                    {
                        var code = Hex4();
                        if (code >= 0xD800 && code <= 0xDBFF)
                        {
                            Require('\\'); Require('u');
                            var low = Hex4();
                            if (low < 0xDC00 || low > 0xDFFF) Fail();
                        }
                        else if (code >= 0xDC00 && code <= 0xDFFF) Fail();
                    }
                    else if (c != '"' && c != '\\' && c != '/' && c != 'b' && c != 'f' && c != 'n' && c != 'r' && c != 't') Fail();
                }
                else if (char.IsHighSurrogate(c))
                {
                    if (at == text.Length || !char.IsLowSurrogate(text[at++])) Fail();
                }
                else if (char.IsLowSurrogate(c)) Fail();
            }
            Fail();
        }
        private int Hex4()
        {
            var value = 0;
            for (var i = 0; i < 4; i++)
            {
                if (at == text.Length) Fail();
                var c = text[at++];
                var digit = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
                if (digit < 0) Fail();
                value = value * 16 + digit;
            }
            return value;
        }
        private void Number()
        {
            Take('-');
            if (!Take('0')) Digits();
            if (Take('.')) Digits();
            if (Take('e') || Take('E')) { if (!Take('+')) Take('-'); Digits(); }
        }
        private void Digits()
        {
            var start = at;
            while (at < text.Length && text[at] >= '0' && text[at] <= '9') at++;
            if (at == start) Fail();
        }
        private void Literal(string expected)
        {
            for (var i = 0; i < expected.Length; i++) Require(expected[i]);
        }
        private void White()
        {
            while (at < text.Length && (text[at] == ' ' || text[at] == '\t' || text[at] == '\r' || text[at] == '\n')) at++;
        }
        private bool Take(char expected)
        {
            if (at == text.Length || text[at] != expected) return false;
            at++; return true;
        }
        private void Require(char expected) { if (!Take(expected)) Fail(); }
        private static void Fail() => throw new FormatException("配置不是有效的严格JSON。");
    }
}
