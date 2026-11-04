using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using PCExpansion.Logic.Workroom;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Local UI preferences only; not part of player saves. Written only on explicit preview.
internal sealed class PlacementPreferences
{
    private readonly Dictionary<string, AutoFillSolver.Options> values = new(StringComparer.Ordinal);
    private readonly JsonSerializerSettings json = WorkroomJson.Settings;
    private IModPreferenceGroup? category;
    private IModPreference<string>? entry;
    private bool loaded;
    private void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            category = ModRuntime.Preferences.CreateCategory("PCExpansionAutoFill", AutoFillPlanner.Text("title"));
            entry = category.CreateEntry("Selections", "{}", AutoFillPlanner.Text("title"));
            if (entry.Value.Length > 65536) return;
            var saved = WorkroomJson.Deserialize<Dictionary<string, AutoFillSolver.Options>>(entry.Value, json);
            if (saved == null) return;
            foreach (var pair in saved)
            {
                var machine = pair.Key.StartsWith("machine.", StringComparison.Ordinal);
                var family = pair.Key.Substring(pair.Key.IndexOf('.') + 1);
                if (machine ? family != "motherboard" && family != "case" :
                    !pair.Key.StartsWith("component.", StringComparison.Ordinal) || !WorkroomComponentTemplates.All.Any(t => t.Key == family)) continue;
                var o = pair.Value;
                if (o == null || o.Minimum < 1 || o.Maximum > 5 || o.Minimum > o.Maximum || o.Source is < 0 or > 2 ||
                    o.Quantity is < 0 or > 2 || o.Vram is < 0 or > 96 || o.Ram is < 0 or > 384 || o.Disk is < 0 or > 8192 ||
                    o.Counts == null || o.Counts.Count > 5 || o.Counts.Any(c =>
                        !AutoFillPlanner.Kinds(family, machine).Contains(c.Key) || c.Value < 0 || c.Value > AutoFillPlanner.Maximum(family, machine, c.Key))) continue;
                values[pair.Key] = o.Copy();
            }
        }
        catch (Exception ex) { Core.Log?.Warning("[装配筛选] 偏好读取失败，使用默认设置：" + ex.Message); }
    }
    internal AutoFillSolver.Options Get(string key)
    { Load(); return values.TryGetValue(key, out var o) ? o.Copy() : new(); }
    internal void Remember(string key, AutoFillSolver.Options options, bool persist)
    {
        Load(); values[key] = options.Copy();
        if (!persist) return;
        try
        {
            if (entry == null) return;
            entry.Value = WorkroomJson.Serialize(values, json); category!.Save();
        }
        catch (Exception ex) { Core.Log?.Warning("[装配筛选] 偏好暂仅保留在内存：" + ex.Message); }
    }
}
