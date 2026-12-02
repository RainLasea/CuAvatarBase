using System;
using System.Collections.Generic;
using System.Linq;

namespace CuAvatarBase;

/// <summary>Selection-page quirk text. Existing abilities read the installed game's wording in the current language.</summary>
public static class CharacterQuirks
{
    static readonly Dictionary<string, Dictionary<string, string>> messages = new(StringComparer.OrdinalIgnoreCase) {
        ["EN"] = new(StringComparer.Ordinal) {
            ["line"] = "[{0}] - {1}",
            ["wet_affinity"] = "[WATER_AFFINITY] - You feel happier when your skin is wet.",
            ["wet_neutral"] = "[WETNESS_TOLERANCE] - Getting wet has no effect on your mood.",
            ["no_skin_healing"] = "[IMPAIRED_HEALING] - Your skin cannot heal on its own.",
            ["no_wet_cooling"] = "[HEAT_RETENTION] - Wet skin doesn't cause you to lose extra body heat."
        },
        ["zh"] = new(StringComparer.Ordinal) {
            ["line"] = "[{0}] —— {1}",
            ["wet_affinity"] = "[喜湿体质] —— 皮肤湿润会让你心情更好。",
            ["wet_neutral"] = "[湿润耐受] —— 皮肤湿润不会影响你的心情。",
            ["no_skin_healing"] = "[愈合障碍] —— 你的皮肤无法自行愈合。",
            ["no_wet_cooling"] = "[湿冷耐受] —— 皮肤湿润不会让你额外流失体热。"
        }
    };

    internal static string Message(string key) => CharacterFiles.Translate(key, messages);

    /// <summary>Format a developer-supplied title and body using the current language's quirk style.</summary>
    public static string Line(string title, string description) => string.Format(Message("line"), title, description);

    /// <summary>Returns generated description fragments in stable feature-ID order. Author-written character quirks are excluded.</summary>
    public static IReadOnlyList<string> GetDescriptions(RegisteredCharacter character)
    {
        if (character == null) throw new ArgumentNullException(nameof(character));
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in character.Definition.Features.Values.OrderBy(pair => pair.Key.Id, StringComparer.Ordinal))
        {
            string? description = pair.Key.DescribeValue(character, pair.Value);
            if (string.IsNullOrWhiteSpace(description)) continue;
            description = description!.Trim();
            if (seen.Add(description)) result.Add(description);
        }
        return result.AsReadOnly();
    }
    internal static string Compose(RegisteredCharacter character, string authored)
    {
        string generated = string.Join("\n", GetDescriptions(character));
        if (generated.Length == 0) return authored;
        return string.IsNullOrWhiteSpace(authored) ? generated : generated + "\n" + authored;
    }

    /// <summary>Read one original line without translating, rewording or bundling it with other character abilities.</summary>
    public static string VanillaLine(VanillaCharacter character, int lineIndex)
    {
        if (character < VanillaCharacter.Experiment || character > VanillaCharacter.Dune) throw new ArgumentOutOfRangeException(nameof(character));
        if (lineIndex < 0) throw new ArgumentOutOfRangeException(nameof(lineIndex));
        string key = "char" + (int)character + "quirks";
        string text = Locale.GetOther(key);
        if (text == key) return "";
        string[] lines = text.Split('\n');
        return lineIndex < lines.Length ? lines[lineIndex].TrimEnd('\r') : "";
    }

    // A native line can contain several abilities. Keep its original clauses without promising unrelated effects.
    static string Part(string line, string englishConnector, string chineseConnector, bool first)
    {
        if (line.Length == 0) return "";
        int start = line.IndexOf(englishConnector, StringComparison.Ordinal);
        int length = englishConnector.Length;
        if (start < 0) { start = line.IndexOf(chineseConnector, StringComparison.Ordinal); length = chineseConnector.Length; }
        if (start < 0) return "";
        if (first) return line.Substring(0, start).TrimEnd() + (line.EndsWith("。", StringComparison.Ordinal) ? "。" : ".");
        int body = line.IndexOf(']') + 1;
        while (body < line.Length && (char.IsWhiteSpace(line[body]) || line[body] == '-' || line[body] == '—')) body++;
        return line.Substring(0, body) + line.Substring(start + length).TrimStart();
    }
    static string FirstSentence(string line)
    {
        int end = line.IndexOfAny(new[] { '.', '。' });
        return end < 0 ? line : line.Substring(0, end + 1);
    }
    internal static bool HasGills(RegisteredCharacter character)
    {
        if (CharacterFeatures.Gills.TryGet(character.Definition.Features, out bool enabled)) return enabled;
        var prefab = character.Definition.Prefab ? character.Definition.Prefab! : CharacterRegistry.GetVanillaPrefab(character.Definition.BaseCharacter);
        return prefab.GetComponentInChildren<Body>(true).hasGills;
    }
    internal static string? DescribeGills(RegisteredCharacter character, bool enabled)
    {
        if (!enabled) return null;
        var features = character.Definition.Features;
        if (CharacterFeatures.GillLiquids.TryGet(features, out var liquids) &&
            !liquids.Any(kind => kind == WorldLiquid.Groundwater || kind == WorldLiquid.Lumalgae || kind == WorldLiquid.DirtyWater)) return null;
        string line = VanillaLine(VanillaCharacter.Dune, 0);
        bool rest = CharacterFeatures.VanillaTraits.Get(features, VanillaTraits.defaults)
            .IsEnabled(VanillaTrait.WaterRest, character.Definition.BaseCharacter);
        return rest ? line : Part(line, " and ", "，", true);
    }
    internal static string DescribeTraits(RegisteredCharacter character, VanillaTraits configured)
    {
        var lines = new List<string>();
        var definition = character.Definition;
        bool Enabled(VanillaTrait trait) => configured.IsEnabled(trait, definition.BaseCharacter);
        bool cannibal = Enabled(VanillaTrait.GoreTolerance) && Enabled(VanillaTrait.UnpalatableFoodTolerance) &&
            Enabled(VanillaTrait.SicknessImmunity) && !Enabled(VanillaTrait.MeatFoodIntolerance);
        bool unfeeling = Enabled(VanillaTrait.EmotionDamping) && Enabled(VanillaTrait.GoreTolerance) &&
            Enabled(VanillaTrait.HaggleRestriction) && Enabled(VanillaTrait.HugRestriction);
        foreach (var pair in configured.Overrides.OrderBy(pair => pair.Key))
        {
            if (!pair.Value) continue;
            string? line = pair.Key switch {
                VanillaTrait.MeatFoodIntolerance => VanillaLine(VanillaCharacter.Milky, 3),
                VanillaTrait.PlantFoodIntolerance => VanillaLine(VanillaCharacter.Dune, 3),
                VanillaTrait.NightVision => VanillaLine(VanillaCharacter.Milky, 2),
                VanillaTrait.GunHandling => VanillaLine(VanillaCharacter.Milky, 5),
                VanillaTrait.GoodSleep => Part(VanillaLine(VanillaCharacter.Milky, 0), "but ", "但", false),
                VanillaTrait.Illiteracy => FirstSentence(VanillaLine(VanillaCharacter.Dune, 4)),
                VanillaTrait.EmotionDamping => unfeeling ? VanillaLine(VanillaCharacter.Dune, 5) : FirstSentence(VanillaLine(VanillaCharacter.Dune, 5)),
                VanillaTrait.WaterRest when !CharacterFeatures.Gills.TryGet(definition.Features, out _) &&
                    !CharacterFeatures.GillLiquids.TryGet(definition.Features, out _) => DescribeGills(character, HasGills(character)),
                VanillaTrait.SicknessImmunity or VanillaTrait.GoreTolerance or VanillaTrait.UnpalatableFoodTolerance when cannibal => VanillaLine(VanillaCharacter.Dune, 2),
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(line) && !lines.Contains(line!)) lines.Add(line!);
        }
        return string.Join("\n", lines);
    }
}
