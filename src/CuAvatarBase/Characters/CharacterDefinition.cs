using System;
using UnityEngine;

namespace CuAvatarBase;

/// <summary>The original body type used by clothing, wounds, dialogue and cutscenes.</summary>
public enum VanillaCharacter { Experiment = 0, Milky = 1, Dune = 2 }

/// <summary>Initial strength, resilience and intelligence, followed by their experience multipliers.</summary>
public readonly struct CharacterStats
{
    public int Strength { get; }
    public int Resilience { get; }
    public int Intelligence { get; }
    public float StrengthGain { get; }
    public float ResilienceGain { get; }
    public float IntelligenceGain { get; }

    public CharacterStats(int strength, int resilience, int intelligence,
        float strengthGain = 1, float resilienceGain = 1, float intelligenceGain = 1)
    {
        if (strength < 0 || resilience < 0 || intelligence < 0)
            throw new ArgumentOutOfRangeException(nameof(strength), "Initial skills must be non-negative.");
        if (!ValidGain(strengthGain) || !ValidGain(resilienceGain) || !ValidGain(intelligenceGain))
            throw new ArgumentOutOfRangeException(nameof(strengthGain), "Experience multipliers must be finite and non-negative.");
        Strength = strength; Resilience = resilience; Intelligence = intelligence;
        StrengthGain = strengthGain; ResilienceGain = resilienceGain; IntelligenceGain = intelligenceGain;
    }

    static bool ValidGain(float value) => value >= 0 && !float.IsInfinity(value) && !float.IsNaN(value);
    internal int[] Skills() => new[] { Strength, Resilience, Intelligence };
    internal float[] Multipliers() => new[] { StrengthGain, ResilienceGain, IntelligenceGain };
}

/// <summary>Text resolved whenever the selection changes. Providers can use the game's current locale.</summary>
public readonly struct CharacterText
{
    public string Name { get; }
    public string Description { get; }
    public string Quirks { get; }
    public CharacterText(string name, string description = "", string quirks = "")
    { Name = name; Description = description; Quirks = quirks; }
}

/// <summary>
/// Describes a playable character. Register on Unity's main thread, normally in a dependent plugin's Awake.
/// Assets and delegates must remain available for the game's lifetime.
/// </summary>
public sealed class CharacterDefinition
{
    public string Id { get; }
    public VanillaCharacter BaseCharacter { get; }
    public CharacterText Text { get; }
    public CharacterStats? Stats { get; }
    public Sprite? Portrait { get; }
    public Sprite? Outline { get; }
    public GameObject? Prefab { get; }
    public Func<bool>? IsUnlocked { get; }
    public Func<CharacterText>? TextProvider { get; }
    public Action<Body>? OnSpawn { get; }
    public FeatureSet Features { get; }
    internal Func<string, string>? TranslateText { get; }

    // Preserve the 0.2.x constructor signature for already compiled character plugins.
    public CharacterDefinition(string id, string name, VanillaCharacter baseCharacter,
        string description, string quirks, CharacterStats? stats, Sprite? portrait, Sprite? outline, GameObject? prefab,
        Func<bool>? isUnlocked, Func<CharacterText>? textProvider, Action<Body>? onSpawn)
        : this(id, name, baseCharacter, description, quirks, stats, portrait, outline, prefab, isUnlocked, textProvider, onSpawn, null) { }

    // Preserve the feature-aware constructor used by 0.3.x and 0.4.x plugins.
    public CharacterDefinition(string id, string name, VanillaCharacter baseCharacter, string description, string quirks,
        CharacterStats? stats, Sprite? portrait, Sprite? outline, GameObject? prefab, Func<bool>? isUnlocked,
        Func<CharacterText>? textProvider, Action<Body>? onSpawn, FeatureSet? features)
        : this(id, name, baseCharacter, description, quirks, stats, portrait, outline, prefab, isUnlocked, textProvider, onSpawn, features, null) { }

    public CharacterDefinition(string id, string name, VanillaCharacter baseCharacter = VanillaCharacter.Experiment,
        string description = "", string quirks = "", CharacterStats? stats = null,
        Sprite? portrait = null, Sprite? outline = null, GameObject? prefab = null,
        Func<bool>? isUnlocked = null, Func<CharacterText>? textProvider = null, Action<Body>? onSpawn = null,
        FeatureSet? features = null, Func<string, string>? translate = null)
    {
        if (string.IsNullOrWhiteSpace(id) || id != id.Trim() || id.IndexOf(':') <= 0 || id.EndsWith(":"))
            throw new ArgumentException("Use a stable namespaced ID, for example my.mod:scout.", nameof(id));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A display name is required.", nameof(name));
        if (baseCharacter < VanillaCharacter.Experiment || baseCharacter > VanillaCharacter.Dune)
            throw new ArgumentOutOfRangeException(nameof(baseCharacter));
        if (prefab)
        {
            var body = prefab!.GetComponentInChildren<Body>(true);
            if (!body || body.charType != (int)baseCharacter)
                throw new ArgumentException("The prefab must contain a Body whose charType matches BaseCharacter.", nameof(prefab));
        }
        Id = id; BaseCharacter = baseCharacter; Text = new CharacterText(name, description, quirks);
        Stats = stats; Portrait = portrait; Outline = outline; Prefab = prefab;
        IsUnlocked = isUnlocked; OnSpawn = onSpawn; TranslateText = translate;
        TextProvider = textProvider ?? (translate == null ? null : () => new CharacterText(translate(name), translate(description), translate(quirks)));
        Features = features ?? FeatureSet.Empty;
    }
}
