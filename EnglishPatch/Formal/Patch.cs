using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: AssemblyCompany("阿铭")]

namespace PCExpansionEnglishPatch;

// This DLL has no reference to PCExpansion. Only the enabled native mod owner
// can receive the current translation and whole-manual contracts.
public sealed class Patch : IMod
{
    private ModLog log = null!;
    private Type? installed;
    private Type? observed;
    private EventInfo? ownerChanged;
    private bool enabled;
    public void Init(ModManifest manifest) { log = new ModLog(manifest); }
    public void OnEnable()
    {
        enabled = true;
        ModHook.OnModAssetsLoaded += AssetsLoaded;
        TryApply();
    }
    public void OnDisable()
    {
        enabled = false; ModHook.OnModAssetsLoaded -= AssetsLoaded;
        Clear(); Unobserve();
    }
    private void AssetsLoaded(LoadedMod mod) => TryApply();
    private void OwnerChanged() => TryApply();
    private void Unobserve()
    {
        ownerChanged?.RemoveEventHandler(null, (Action)OwnerChanged);
        ownerChanged = null; observed = null;
    }
    private void Clear()
    {
        if (installed == null) return;
        installed.Assembly.GetType("PCExpansion.ComputerManualPages")?.GetMethod("RemoveEnglishManualPages")?.Invoke(null, null);
        installed.GetMethod("RemoveEnglishTranslations")?.Invoke(null, null);
        installed = null;
    }
    private void TryApply()
    {
        if (!enabled) return;
        try
        {
            var loader = ModLoader.Instance;
            var owner = loader == null ? null : ModLoader.Mods.SingleOrDefault(mod => mod.Manifest.ID == "pcexpansion" &&
                mod.Instance != null && string.IsNullOrEmpty(mod.LoadError));
            var language = owner?.Assembly?.GetType("PCExpansion.LanguageText", false);
            if (observed != language)
            {
                Clear(); Unobserve(); observed = language;
                ownerChanged = language?.GetEvent("OwnerStateChanged", BindingFlags.Public | BindingFlags.Static);
                ownerChanged?.AddEventHandler(null, (Action)OwnerChanged);
            }
            // This is set by the admitted base IMod itself, including the short
            // interval before the loader publishes its IsEnabled flag.
            if (language?.GetProperty("OwnerEnabled", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not true)
            { Clear(); return; }
            if (language == installed) return;
            Clear();
            if (language == null) return; // The later asset event or enable postfix is the next bounded opportunity.
            var self = typeof(Patch).Assembly;
            var catalog = ReadObject(self, "PCExpansionEnglishPatch.Localization.en.json");
            var contract = ReadObject(self, "PCExpansionEnglishPatch.Localization.contract.json");
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in catalog.Properties())
            {
                if (property.Value.Type != JTokenType.String) throw new InvalidOperationException("English catalog value must be a string.");
                values.Add(property.Name, property.Value.Value<string>()!);
            }
            var fingerprint = (string?)contract["BaseCatalogSha256"];
            var accept = language.GetMethod("InstallEnglishTranslations", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException("Base translation contract is unavailable.");
            if (accept.Invoke(null, new object?[] { (string?)contract["ContractVersion"], fingerprint, values }) is not true)
            { log.Warning("English catalog contract was rejected; Chinese remains available."); return; }
            installed = language;
            var pages = language.Assembly.GetType("PCExpansion.ComputerManualPages", true)!;
            var acceptPages = pages.GetMethod("InstallEnglishManualPages", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException("Base manual contract is unavailable.");
            if (acceptPages.Invoke(null, new object?[] { (string?)contract["ManualContractVersion"], fingerprint,
                ReadText(self, "PCExpansionEnglishPatch.Manual.en.json") }) is not true)
                log.Warning("English manual was rejected; the complete Chinese manual remains available.");
            log.Log("Independent English catalog and manual contracts applied.");
        }
        catch (Exception ex)
        {
            Clear(); log.Error("English patch could not initialize: " + ex.GetBaseException().Message);
        }
    }
    private static string ReadText(Assembly owner, string name)
    {
        using var stream = owner.GetManifestResourceStream(name) ?? throw new InvalidOperationException("Missing resource: " + name);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
        return reader.ReadToEnd();
    }
    private static JObject ReadObject(Assembly owner, string name)
    {
        using var text = new StringReader(ReadText(owner, name));
        using var reader = new JsonTextReader(text) { DateParseHandling = DateParseHandling.None };
        var result = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (reader.Read()) throw new InvalidOperationException("Trailing catalog content.");
        return result;
    }
}
