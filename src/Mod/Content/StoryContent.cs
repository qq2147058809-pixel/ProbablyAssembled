using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

/// <summary>One immutable, validated content snapshot per process. No player progress is stored here.</summary>
internal static class StoryContent
{
    internal sealed class Line
    {
        public string Id { get; set; } = "";
        public string? Next { get; set; }
        public string[] Choices { get; set; } = Array.Empty<string>();
        public string? Command { get; set; }
        public bool Player { get; set; }
        public bool Complete { get; set; }
    }
    internal sealed class Content
    {
        public int schemaVersion { get; set; }
        public Dictionary<string, string> texts { get; set; } = new();
        public Dictionary<string, int> parameters { get; set; } = new();
        public Dictionary<string, Line> smallGraph { get; set; } = new();
    }
    private static readonly Lazy<string> DefaultJson = new(() =>
    {
        using var stream = typeof(StoryContent).Assembly.GetManifestResourceStream("PCExpansion.Stories.npc-stories.json")
            ?? throw new InvalidOperationException("缺少内嵌剧情配置。");
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), true);
        return reader.ReadToEnd();
    });
    private static readonly Lazy<Content> Defaults = new(() => ParseShape(DefaultJson.Value));
    private static Content? current;
    private static bool initialized;
    internal static IReadOnlyDictionary<string, Line> SmallGraph => (current ?? Defaults.Value).smallGraph;

    internal static void Initialize()
    {
        if (initialized) return;
        current = Validate(DefaultJson.Value);
        initialized = true;
    }

    internal static string Text(string key, string fallback) =>
        (current ?? Defaults.Value).texts.TryGetValue(key, out var value) ? value : fallback;
    internal static int Number(string key, int fallback) =>
        (current ?? Defaults.Value).parameters.TryGetValue(key, out var value) ? value : fallback;

    internal static Content Validate(string json)
    {
        if (json.Length > 1024 * 1024) throw new FormatException("剧情配置超过限制。");
        var baseline = Defaults.Value;
        var result = ReferenceEquals(json, DefaultJson.Value) ? baseline : ParseShape(json);
        if (result.schemaVersion != 1) throw new FormatException("未知剧情配置版本。");
        var external = !ReferenceEquals(result, baseline);
        if (external)
        {
            ExactKeys(result.texts, baseline.texts.Keys);
            ExactKeys(result.parameters, baseline.parameters.Keys);
            ExactKeys(result.smallGraph, baseline.smallGraph.Keys);
        }
        foreach (var entry in result.texts)
        {
            if (string.IsNullOrWhiteSpace(entry.Value) || entry.Value.Length > 8192 || entry.Value.Contains('\0') || entry.Value.Contains('\uFFFD'))
                throw new FormatException("剧情文本或模板参数无效：" + entry.Key);
            var arguments = TextTemplate.Arguments(entry.Value);
            if (external && !arguments.SetEquals(TextTemplate.Arguments(baseline.texts[entry.Key])))
                throw new FormatException("剧情文本或模板参数无效：" + entry.Key);
        }
        foreach (var entry in result.parameters)
        {
            var maximum = entry.Key.EndsWith("delayDays", StringComparison.Ordinal) ? 365 : 100000000;
            if (entry.Value < 1 || entry.Value > maximum) throw new FormatException("剧情触发参数越界：" + entry.Key);
        }
        foreach (var entry in result.smallGraph)
        {
            var line = entry.Value; var original = baseline.smallGraph[entry.Key];
            // Command locations and completion semantics are part of the persisted transaction contract.
            if (line == null || line.Id != entry.Key || line.Player != original.Player || line.Complete != original.Complete ||
                line.Command != original.Command || line.Choices == null || line.Choices.Length > 8 ||
                line.Choices.Distinct(StringComparer.Ordinal).Count() != line.Choices.Length ||
                line.Next != null && line.Choices.Length != 0 || line.Player && line.Choices.Length != 0)
                throw new FormatException("剧情节点身份、命令或完成标记无效：" + entry.Key);
            foreach (var target in line.Choices.Concat(line.Next == null ? Array.Empty<string>() : new[] { line.Next }))
            {
                if (!result.smallGraph.ContainsKey(target) || target.Substring(0, 2) != entry.Key.Substring(0, 2))
                    throw new FormatException("剧情引用越界：" + entry.Key);
            }
            foreach (var choice in line.Choices)
                if (!result.smallGraph[choice].Player) throw new FormatException("剧情选项不是玩家台词：" + choice);
            if (!result.texts.ContainsKey("smallstory." + entry.Key)) throw new FormatException("剧情节点缺少正文。");
        }
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            if (!visiting.Add(id)) throw new FormatException("剧情图含循环：" + id);
            var line = result.smallGraph[id];
            if (line.Next != null) Visit(line.Next);
            foreach (var choice in line.Choices) Visit(choice);
            visiting.Remove(id); visited.Add(id);
        }
        foreach (var id in result.smallGraph.Keys) Visit(id);
        return result;
    }

    private static void ExactKeys<T>(Dictionary<string, T>? values, IEnumerable<string> keys)
    {
        if (values == null || !new HashSet<string>(values.Keys, StringComparer.Ordinal).SetEquals(keys))
            throw new FormatException("剧情配置缺少必要键或含未知键。");
    }
    private static Content ParseShape(string json)
    {
        var root = ContentJson.ParseObject(json);
        ContentJson.Fields(root, "schemaVersion", "texts", "parameters", "smallGraph");
        var content = new Content
        {
            schemaVersion = ContentJson.Integer(root["schemaVersion"]),
            texts = ContentJson.StringMap(ContentJson.Object(root["texts"])),
            parameters = new Dictionary<string, int>(StringComparer.Ordinal),
            smallGraph = new Dictionary<string, Line>(StringComparer.Ordinal)
        };
        foreach (var property in ContentJson.Object(root["parameters"]).Properties())
            content.parameters.Add(property.Name, ContentJson.Integer(property.Value));
        foreach (var property in ContentJson.Object(root["smallGraph"]).Properties())
        {
            var value = ContentJson.Object(property.Value);
            ContentJson.Fields(value, "Id", "Next", "Choices", "Command", "Player", "Complete");
            if (value["Choices"] is not JArray choices || choices.Any(choice => choice.Type != JTokenType.String))
                throw new FormatException("剧情选项必须为字符串数组。");
            content.smallGraph.Add(property.Name, new Line
            {
                Id = ContentJson.String(value["Id"]),
                Next = ContentJson.NullableString(value["Next"]),
                Choices = choices.Select(choice => choice.Value<string>()!).ToArray(),
                Command = ContentJson.NullableString(value["Command"]),
                Player = ContentJson.Boolean(value["Player"]),
                Complete = ContentJson.Boolean(value["Complete"])
            });
        }
        return content;
    }
}
