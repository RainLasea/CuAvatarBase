using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CuAvatarBase;

/// <summary>Loads character JSON files through the same registry used by C# character plugins.</summary>
public static class CharacterFiles
{
    static readonly Dictionary<string, RegisteredCharacter> loaded = new(StringComparer.OrdinalIgnoreCase);
    static readonly List<Object> assets = new();
    static readonly Dictionary<string, Sprite> sprites = new(StringComparer.OrdinalIgnoreCase);
    static bool scanned;

    /// <summary>A convenient location for loose character JSON files. Content packs may also use their own cuavatarbase folder.</summary>
    public static string DefaultDirectory => Path.Combine(Paths.PluginPath, "CuAvatarBase", "characters");

    internal static void LoadInstalled(ManualLogSource logger)
    {
        if (scanned) return;
        scanned = true;
        Directory.CreateDirectory(DefaultDirectory);
        var files = Directory.EnumerateDirectories(Paths.PluginPath, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(path).Equals("cuavatarbase", StringComparison.OrdinalIgnoreCase))
            .SelectMany(root => Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories)
                .Where(file => !Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(part => part.Equals("text", StringComparison.OrdinalIgnoreCase))))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            try
            {
                var character = LoadFile(file);
                logger.LogInfo("Loaded character '" + character.Id + "' from " + file);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException || e is ArgumentException)
            {
                logger.LogWarning("Could not load character file '" + file + "': " + e.Message);
            }
        }
    }

    /// <summary>
    /// Loads one file on Unity's main thread after the main menu exists. Repeated calls for the same path return its registration.
    /// File changes take effect on the next game launch.
    /// </summary>
    public static RegisteredCharacter LoadFile(string path)
    {
        path = Path.GetFullPath(path);
        if (loaded.TryGetValue(path, out var existing)) return existing;
        if (!PreRunScript.instance) throw new InvalidOperationException("Character JSON must be loaded after the main menu exists.");
        var json = JObject.Parse(File.ReadAllText(path));
        CheckKeys(json, "$schema", "id", "name", "description", "quirks", "asset_folder", "features");
        string id = ReadString(json, "id") ?? throw new JsonSerializationException("id: a string is required.");
        string name = ReadString(json, "name") ?? throw new JsonSerializationException("name: a string is required.");
        string description = ReadString(json, "description") ?? "";
        string quirks = ReadString(json, "quirks") ?? "";
        string directory = Path.GetDirectoryName(path)!;
        var translate = ReadTranslations(directory, name);
        string? assetFolder = ReadString(json, "asset_folder");
        if (assetFolder != null && Path.IsPathRooted(assetFolder))
            throw new JsonSerializationException("asset_folder: expected a relative resource directory.");
        string assetDirectory = Path.GetFullPath(Path.Combine(directory, assetFolder ?? "."));
        if (CharacterRegistry.TryGet(id, out _)) throw new ArgumentException("Character already registered: " + id);
        var features = json["features"] == null ? new JObject() : json["features"] as JObject
            ?? throw new JsonSerializationException("features: expected an object.");
        var featureSet = FeatureSet.Parse(features);
        string baseName = ReadString(features, "base_character") ?? "Experiment";
        if (!Enum.TryParse(baseName, true, out VanillaCharacter baseCharacter) || !Enum.IsDefined(typeof(VanillaCharacter), baseCharacter))
            throw new JsonSerializationException("features.base_character: expected Experiment, Milky or Dune.");
        string? portraitName = ReadString(features, "portrait"), outlineName = ReadString(features, "outline");
        int[]? skills = ReadTriple<int>(features, "skills", false);
        float[]? gains = ReadTriple<float>(features, "skill_gain", true);
        CharacterStats? stats = null;
        if (skills != null || gains != null)
        {
            skills ??= Skills.BaseSkills((int)baseCharacter);
            gains ??= Skills.BaseMultipliers((int)baseCharacter);
            stats = new CharacterStats(skills[0], skills[1], skills[2], gains[0], gains[1], gains[2]);
        }
        bool unlocked = true;
        if (features.TryGetValue("unlocked", out var unlockToken))
            unlocked = ReadBoolean(unlockToken);

        var fileAssets = new List<Object>();
        var fileSprites = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        bool committed = false;
        try
        {
            Sprite? portrait = null, outline = null;
            if (portraitName == "silhouette")
                portrait = outline = PreRunScript.instance.charImages[(int)baseCharacter].sprite;
            else if (portraitName != null)
                portrait = ReadSprite(assetDirectory, portraitName, fileAssets, fileSprites);
            if (outlineName != null)
            {
                outline = ReadSprite(assetDirectory, outlineName, fileAssets, fileSprites);
                portrait ??= PreRunScript.instance.charInnerImages[(int)baseCharacter].sprite;
            }
            var definition = new CharacterDefinition(id, name, baseCharacter, description, quirks, stats,
                portrait: portrait, outline: outline, isUnlocked: () => unlocked, features: featureSet, translate: translate);
            var character = CharacterRegistry.Register(definition);
            character.SourceFile = path;
            loaded.Add(path, character);
            assets.AddRange(fileAssets);
            foreach (var pair in fileSprites) sprites.Add(pair.Key, pair.Value);
            committed = true;
            return character;
        }
        finally
        {
            if (!committed) foreach (var asset in fileAssets) Object.Destroy(asset);
        }
    }

    static Func<string, string>? ReadTranslations(string directory, string nameKey)
    {
        string textDirectory = Path.Combine(directory, "text");
        if (!Directory.Exists(textDirectory)) return null;
        var translations = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(textDirectory, "*.json").OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var json = JObject.Parse(File.ReadAllText(file));
                var entries = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in json.Properties())
                {
                    if (string.IsNullOrWhiteSpace(property.Name) || property.Value.Type != JTokenType.String)
                        throw new JsonSerializationException(property.Path + ": expected a non-empty translation key and a string value.");
                    string value = property.Value.Value<string>()!;
                    if (property.Name == nameKey && string.IsNullOrWhiteSpace(value))
                        throw new JsonSerializationException(property.Path + ": a translated name must not be empty.");
                    entries.Add(property.Name, value);
                }
                translations.Add(Path.GetFileNameWithoutExtension(file), entries);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException || e is ArgumentException)
            {
                Debug.LogWarning("Could not load character translation '" + file + "': " + e.Message);
            }
        }
        if (translations.Count == 0) return null;
        return key => Translate(key, translations);
    }

    internal static string Translate(string key, Dictionary<string, Dictionary<string, string>> translations)
    {
        string language = Locale.currentLangName ?? "EN";
        if (translations.TryGetValue(language, out var current) && current.TryGetValue(key, out string value)) return value;
        int separator = language.IndexOf('-');
        if (separator > 0 && translations.TryGetValue(language.Substring(0, separator), out var neutral) && neutral.TryGetValue(key, out value)) return value;
        if (translations.TryGetValue("EN", out var english) && english.TryGetValue(key, out value)) return value;
        return key;
    }

    internal static void CheckKeys(JObject json, params string[] names)
    {
        foreach (var property in json.Properties())
            if (!names.Contains(property.Name, StringComparer.Ordinal))
                throw new JsonSerializationException(property.Path + ": unknown field.");
    }

    internal static float ReadNumber(JToken token)
    {
        if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
            throw new JsonSerializationException(token.Path + ": expected a number.");
        return token.Value<float>();
    }

    internal static bool ReadBoolean(JToken token)
    {
        if (token.Type != JTokenType.Boolean) throw new JsonSerializationException(token.Path + ": expected true or false.");
        return token.Value<bool>();
    }

    internal static string? ReadString(JObject json, string name)
    {
        if (!json.TryGetValue(name, out var token)) return null;
        if (token.Type != JTokenType.String) throw new JsonSerializationException(token.Path + ": expected a string.");
        return token.Value<string>();
    }

    static T[]? ReadTriple<T>(JObject json, string name, bool allowFloat)
    {
        if (!json.TryGetValue(name, out var token)) return null;
        if (!(token is JArray array) || array.Count != 3)
            throw new JsonSerializationException(token.Path + ": expected three values in STR, RES, INT order.");
        foreach (var element in array)
            if (element.Type != JTokenType.Integer && !(allowFloat && element.Type == JTokenType.Float))
                throw new JsonSerializationException(element.Path + (allowFloat ? ": expected a number." : ": expected an integer."));
        return array.ToObject<T[]>();
    }

    static Sprite ReadSprite(string directory, string file, List<Object> fileAssets, Dictionary<string, Sprite> fileSprites)
    {
        if (Path.IsPathRooted(file) || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new JsonSerializationException("Portrait and outline must be relative PNG paths, or portrait may be 'silhouette'.");
        string path = Path.GetFullPath(Path.Combine(directory, file));
        if (sprites.TryGetValue(path, out var cached) || fileSprites.TryGetValue(path, out cached)) return cached;
        byte[] bytes = File.ReadAllBytes(path);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = path, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        fileAssets.Add(texture);
        if (!texture.LoadImage(bytes, true)) throw new InvalidDataException("Could not decode PNG: " + path);
        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
        sprite.name = path;
        fileAssets.Add(sprite);
        fileSprites.Add(path, sprite);
        return sprite;
    }

    internal static void DisposeAssets()
    {
        foreach (var asset in assets) Object.Destroy(asset);
        assets.Clear();
        sprites.Clear();
    }
}
