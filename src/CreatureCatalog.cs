using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MoreSlugcats;
using UnityEngine;
using Watcher;

namespace CreatureSpawner;

public enum CreatureSource
{
    Modded,
    Vanilla,
    Downpour,
    Watcher
}

public sealed class CreatureEntry
{
    public CreatureTemplate.Type Type { get; }
    public CreatureTemplate Template { get; }
    public string TypeId { get; }
    public string DisplayName { get; }
    public string SearchKey { get; }
    public string AncestorName { get; }
    public CreatureSource Source { get; }
    public string SpriteName { get; }
    public int SandboxIntData { get; }
    public string UniqueKey { get; }

    public CreatureEntry(
        CreatureTemplate.Type type,
        CreatureTemplate template,
        string displayName,
        CreatureSource source,
        string spriteName,
        int sandboxIntData = 0)
    {
        Type = type;
        Template = template;
        TypeId = type.value ?? template.name ?? "Unknown";
        DisplayName = displayName;
        AncestorName = template.ancestor?.type?.value ?? string.Empty;
        Source = source;
        SpriteName = spriteName;
        SandboxIntData = sandboxIntData;
        UniqueKey = sandboxIntData == 0 ? TypeId : $"{TypeId}#{sandboxIntData}";
        SearchKey = $"{DisplayName} {TypeId} {AncestorName} {source}".ToLowerInvariant();
    }
}

/// <summary>
/// Dynamically discovers all registered CreatureTemplates (Modded Fisobs/Critob/custom, Vanilla, Downpour, Watcher).
/// Automatically rebuilt whenever StaticWorld.InitStaticWorld runs.
/// </summary>
public static class CreatureCatalog
{
    private static readonly HashSet<string> VanillaTypeNames = CollectStaticTypeNames(typeof(CreatureTemplate.Type));
    private static readonly HashSet<string> DownpourTypeNames = CollectStaticTypeNames(
        typeof(DLCSharedEnums.CreatureTemplateType),
        typeof(MoreSlugcatsEnums.CreatureTemplateType));
    private static readonly HashSet<string> WatcherTypeNames = CollectStaticTypeNames(typeof(WatcherEnums.CreatureTemplateType));

    private static readonly List<CreatureEntry> Entries = new();
    private static readonly HashSet<string> Favorites = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<CreatureEntry> All => Entries;
    public static int ModdedCount { get; private set; }
    public static int VanillaCount { get; private set; }
    public static int DownpourCount { get; private set; }
    public static int WatcherCount { get; private set; }
    public static bool IsLoaded => Entries.Count > 0;

    public static void LoadFavoritesFromConfig(string? csv)
    {
        Favorites.Clear();
        if (string.IsNullOrWhiteSpace(csv)) return;

        foreach (string part in csv!.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = part.Trim();
            if (trimmed.Length > 0)
                Favorites.Add(trimmed);
        }
    }

    public static bool IsFavorite(CreatureEntry entry) => Favorites.Contains(entry.UniqueKey);

    public static void ToggleFavorite(CreatureEntry entry)
    {
        if (!Favorites.Remove(entry.UniqueKey))
            Favorites.Add(entry.UniqueKey);

        try
        {
            if (Plugin.Options != null)
            {
                Plugin.Options.FavoriteCreaturesCsv.Value = string.Join(",", Favorites.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
                Plugin.Options.config.Save();
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"Failed to persist favorites: {ex.Message}");
        }
    }

    public static void Rebuild()
    {
        Entries.Clear();
        ModdedCount = 0;
        VanillaCount = 0;
        DownpourCount = 0;
        WatcherCount = 0;

        if (StaticWorld.creatureTemplates == null || StaticWorld.creatureTemplates.Length == 0)
            return;

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var discoveredTypes = new List<CreatureTemplate.Type>();
        var seenTypeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Enumerate StaticWorld.creatureTemplates directly
        for (int i = 0; i < StaticWorld.creatureTemplates.Length; i++)
        {
            var tmpl = StaticWorld.creatureTemplates[i];
            if (tmpl?.type?.value == null) continue;
            if (seenTypeIds.Add(tmpl.type.value))
                discoveredTypes.Add(tmpl.type);
        }

        // 2. Also scan ExtEnum<CreatureTemplate.Type> names in case custom types were registered dynamically
        try
        {
            string[] names = ExtEnumBase.GetNames(typeof(CreatureTemplate.Type));
            foreach (string name in names)
            {
                if (string.IsNullOrEmpty(name) || !seenTypeIds.Add(name)) continue;
                var type = new CreatureTemplate.Type(name);
                if (type.Index >= 0)
                    discoveredTypes.Add(type);
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"CreatureCatalog ExtEnum scan warning: {ex.Message}");
        }

        // 3. Build base entries
        foreach (var type in discoveredTypes)
        {
            CreatureTemplate? template = SafeGetTemplate(type);
            if (!IsSpawnableTemplate(template)) continue;

            CreatureSource source = ClassifySource(type);
            string displayName = MakeDisplayName(type, template!, 0);
            string spriteName = ResolveCreatureSpriteName(type, 0);

            var entry = new CreatureEntry(type, template!, displayName, source, spriteName, 0);
            if (seenKeys.Add(entry.UniqueKey))
            {
                AddEntry(entry);
            }
        }

        // 4. Discover Sandbox sub-variants (e.g. Fisobs Critob unlocks with intData != 0)
        try
        {
            if (MultiplayerUnlocks.CreatureUnlockList != null)
            {
                foreach (var unlockId in MultiplayerUnlocks.CreatureUnlockList)
                {
                    if (unlockId == null) continue;
                    IconSymbol.IconSymbolData symData;
                    try
                    {
                        symData = MultiplayerUnlocks.SymbolDataForSandboxUnlock(unlockId);
                    }
                    catch
                    {
                        continue;
                    }

                    if (symData.critType == null || symData.intData == 0) continue;

                    CreatureTemplate? template = SafeGetTemplate(symData.critType);
                    if (!IsSpawnableTemplate(template)) continue;

                    CreatureSource source = ClassifySource(symData.critType);
                    string unlockName = unlockId.value ?? $"{symData.critType.value} #{symData.intData}";
                    string displayName = $"{PrettifyIdentifier(unlockName)} [{symData.intData}]";
                    string spriteName = ResolveCreatureSpriteName(symData.critType, symData.intData);

                    var variant = new CreatureEntry(symData.critType, template!, displayName, source, spriteName, symData.intData);
                    if (seenKeys.Add(variant.UniqueKey))
                    {
                        AddEntry(variant);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"CreatureCatalog Sandbox sub-variant scan warning: {ex.Message}");
        }

        // Sort: Modded first, then alphabetical by DisplayName
        Entries.Sort((a, b) =>
        {
            int srcCmp = a.Source.CompareTo(b.Source);
            if (srcCmp != 0) return srcCmp;
            int nameCmp = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            if (nameCmp != 0) return nameCmp;
            return a.SandboxIntData.CompareTo(b.SandboxIntData);
        });

        Plugin.Logger.LogInfo(
            $"CreatureCatalog rebuilt: {Entries.Count} total ({ModdedCount} Modded, {VanillaCount} Vanilla, {DownpourCount} Downpour, {WatcherCount} Watcher).");
    }

    private static void AddEntry(CreatureEntry entry)
    {
        Entries.Add(entry);
        switch (entry.Source)
        {
            case CreatureSource.Modded: ModdedCount++; break;
            case CreatureSource.Vanilla: VanillaCount++; break;
            case CreatureSource.Downpour: DownpourCount++; break;
            case CreatureSource.Watcher: WatcherCount++; break;
        }
    }

    private static CreatureTemplate? SafeGetTemplate(CreatureTemplate.Type type)
    {
        try
        {
            if (type.Index < 0 || StaticWorld.creatureTemplates == null || type.Index >= StaticWorld.creatureTemplates.Length)
                return null;
            return StaticWorld.GetCreatureTemplate(type);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSpawnableTemplate(CreatureTemplate? template)
    {
        if (template == null || template.type == null) return false;
        if (template.virtualCreature) return false;

        // Player-controlled Slugcat requires PlayerState/player slot; keep SlugNPC (Slugpup) spawnable.
        if (template.type == CreatureTemplate.Type.Slugcat) return false;

        return true;
    }

    private static CreatureSource ClassifySource(CreatureTemplate.Type type)
    {
        string name = type.value ?? string.Empty;
        if (VanillaTypeNames.Contains(name)) return CreatureSource.Vanilla;
        if (DownpourTypeNames.Contains(name)) return CreatureSource.Downpour;
        if (WatcherTypeNames.Contains(name)) return CreatureSource.Watcher;
        return CreatureSource.Modded;
    }

    private static string MakeDisplayName(CreatureTemplate.Type type, CreatureTemplate template, int intData)
    {
        string raw = !string.IsNullOrWhiteSpace(template.name)
            ? template.name
            : (type.value ?? "Unknown");

        string pretty = PrettifyIdentifier(raw);
        return intData == 0 ? pretty : $"{pretty} [data:{intData}]";
    }

    private static string PrettifyIdentifier(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Unknown";
        // If it already contains spaces, preserve the author's display name
        if (raw.IndexOf(' ') >= 0) return raw.Trim();

        string cleaned = raw.Replace('_', ' ').Replace('-', ' ');
        var chars = new List<char>(cleaned.Length + 8);
        for (int i = 0; i < cleaned.Length; i++)
        {
            char c = cleaned[i];
            if (i > 0 && char.IsUpper(c) && char.IsLower(cleaned[i - 1]))
            {
                chars.Add(' ');
            }
            chars.Add(c);
        }
        return new string(chars.ToArray()).Trim();
    }

    public static string ResolveCreatureSpriteName(CreatureTemplate.Type type, int intData)
    {
        try
        {
            var data = new IconSymbol.IconSymbolData(type, AbstractPhysicalObject.AbstractObjectType.Creature, intData);
            string? name = CreatureSymbol.SpriteNameOfCreature(data);
            if (!string.IsNullOrEmpty(name)
                && Futile.atlasManager != null
                && Futile.atlasManager.DoesContainElementWithName(name))
            {
                return name!;
            }
        }
        catch
        {
            // Fallback below
        }

        return "Circle20";
    }

    private static HashSet<string> CollectStaticTypeNames(params Type[] containerTypes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Type container in containerTypes)
        {
            foreach (FieldInfo field in container.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType != typeof(CreatureTemplate.Type)) continue;
                set.Add(field.Name);
                try
                {
                    if (field.GetValue(null) is CreatureTemplate.Type val && !string.IsNullOrEmpty(val.value))
                        set.Add(val.value);
                }
                catch
                {
                    // Static field may not be initialized when DLC is disabled; field.Name already captured.
                }
            }
        }
        return set;
    }
}
