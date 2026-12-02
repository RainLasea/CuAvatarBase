using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CuAvatarBase;

/// <summary>Native calculation factors that can also be modified by conditional effects.</summary>
public enum CharacterModifier
{
    Movement, SkinHealing, Hunger, Thirst, WetnessCooling, AmbientExchange,
    MetabolicHeat, ColdResponse, Drying, WaterWetting, Insulation, WaterAdaptation
}

/// <summary>A typed character setting. Construct extensions in plugin Awake before character files load.</summary>
public abstract class CharacterFeature
{
    internal static readonly Dictionary<string, CharacterFeature> Registry = new(StringComparer.Ordinal);
    internal static readonly string[] DefinitionKeys = { "base_character", "portrait", "outline", "skills", "skill_gain", "unlocked" };
    public string Id { get; }
    protected CharacterFeature(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id != id.Trim() || DefinitionKeys.Contains(id))
            throw new ArgumentException("Use a non-empty feature ID that is not a reserved definition field.", nameof(id));
        if (Registry.ContainsKey(id)) throw new ArgumentException("Feature already registered: " + id, nameof(id));
        Id = id;
    }
    internal abstract object Parse(JToken token);
    internal abstract string? DescribeValue(RegisteredCharacter character, object value);
}

/// <summary>Parses once at the JSON boundary and provides typed access from definitions or bodies.</summary>
public sealed class CharacterFeature<T> : CharacterFeature
{
    readonly Func<JToken, T> parser;
    readonly Action<T>? validate;
    readonly Func<RegisteredCharacter, T, string?>? describe;
    public CharacterFeature(string id, Func<JToken, T> parser, Action<T>? validate) : this(id, parser, validate, null) { }
    public CharacterFeature(string id, Func<JToken, T> parser, Action<T>? validate = null,
        Func<RegisteredCharacter, T, string?>? describe = null) : base(id)
    {
        this.parser = parser ?? throw new ArgumentNullException(nameof(parser));
        this.validate = validate;
        this.describe = describe;
        Registry.Add(id, this);
    }
    internal override object Parse(JToken token) => With(parser(token)).Value;
    internal override string? DescribeValue(RegisteredCharacter character, object value) => describe?.Invoke(character, (T)value);
    public FeatureValue With(T value)
    {
        if (value is null) throw new ArgumentNullException(nameof(value));
        validate?.Invoke(value);
        return new FeatureValue(this, value!);
    }
    public bool TryGet(Body body, out T value) => TryGet(CharacterRegistry.ForBody(body)?.Definition.Features, out value);
    public bool TryGet(FeatureSet? features, out T value)
    {
        if (features != null && features.Values.TryGetValue(this, out object stored)) { value = (T)stored; return true; }
        value = default!;
        return false;
    }
    public T Get(Body body, T fallback) => TryGet(body, out var value) ? value : fallback;
    public T Get(FeatureSet features, T fallback) => TryGet(features, out var value) ? value : fallback;
}

/// <summary>A typed setting created by CharacterFeature.With; used by C# definitions.</summary>
public readonly struct FeatureValue
{
    internal CharacterFeature Feature { get; }
    internal object Value { get; }
    internal FeatureValue(CharacterFeature feature, object value) { Feature = feature; Value = value; }
}

/// <summary>Settings shared by JSON and C# registrations. The collection cannot change after construction.</summary>
public sealed class FeatureSet
{
    internal readonly Dictionary<CharacterFeature, object> Values = new();
    public static FeatureSet Empty { get; } = new();
    public FeatureSet(params FeatureValue[] values)
    {
        foreach (var value in values)
        {
            if (value.Feature == null) throw new ArgumentException("Use CharacterFeature.With to create a feature value.", nameof(values));
            Values.Add(value.Feature, value.Value);
        }
    }
    internal static FeatureSet Parse(JObject json)
    {
        CharacterFeatures.Initialize();
        var result = new FeatureSet();
        foreach (var property in json.Properties())
        {
            if (CharacterFeature.DefinitionKeys.Contains(property.Name)) continue;
            if (!CharacterFeature.Registry.TryGetValue(property.Name, out var feature))
                throw new JsonSerializationException(property.Path + ": unknown feature. Custom features must be registered by their provider plugin before loading characters.");
            try { result.Values.Add(feature, feature.Parse(property.Value)); }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is OverflowException)
            { throw new JsonSerializationException(property.Path + ": " + e.Message, e); }
        }
        return result;
    }
}

/// <summary>Built-in settings; custom providers may register additional namespaced features.</summary>
public static class CharacterFeatures
{
    static readonly Dictionary<CharacterModifier, CharacterFeature<float>> modifiers = new();
    internal static readonly Dictionary<string, CharacterModifier> ModifierNames = new(StringComparer.Ordinal) {
        ["movement"] = CharacterModifier.Movement, ["skin_healing"] = CharacterModifier.SkinHealing,
        ["hunger"] = CharacterModifier.Hunger, ["thirst"] = CharacterModifier.Thirst,
        ["wetness_cooling"] = CharacterModifier.WetnessCooling, ["ambient_exchange"] = CharacterModifier.AmbientExchange,
        ["metabolic_heat"] = CharacterModifier.MetabolicHeat, ["cold_response"] = CharacterModifier.ColdResponse,
        ["drying"] = CharacterModifier.Drying, ["water_wetting"] = CharacterModifier.WaterWetting,
        ["insulation"] = CharacterModifier.Insulation, ["water_adaptation"] = CharacterModifier.WaterAdaptation
    };
    public static readonly CharacterFeature<VanillaTraits> VanillaTraits = new("vanilla_traits", token => CuAvatarBase.VanillaTraits.Parse(token),
        describe: CharacterQuirks.DescribeTraits);
    public static readonly CharacterFeature<bool> Fur = Boolean("fur");
    public static readonly CharacterFeature<bool> Gills = Boolean("gills", CharacterQuirks.DescribeGills);
    public static readonly CharacterFeature<bool> Sweating = Boolean("sweating");
    public static readonly CharacterFeature<ReadOnlyCollection<WorldLiquid>> GillLiquids = new("gill_liquids", CharacterEnvironment.ParseLiquids,
        liquids => {
            if (liquids.Any(value => value < WorldLiquid.Groundwater || value > WorldLiquid.RedSludge))
                throw new ArgumentOutOfRangeException(nameof(liquids), "Gill liquids require fluid IDs 1 through 7.");
        }, describe: (character, liquids) => CharacterFeatures.Gills.TryGet(character.Definition.Features, out _) ? null :
            CharacterQuirks.DescribeGills(character, CharacterQuirks.HasGills(character)));
    /// <summary>Happiness per wetness point, before emotion damping and the original happiness clamp.</summary>
    public static readonly CharacterFeature<float> WetnessMood = Number("wetness_mood", describe: (_, value) => value > 0 ? CharacterQuirks.Message("wet_affinity") :
        value == 0 ? CharacterQuirks.Message("wet_neutral") : null);
    public static readonly CharacterFeature<float> MoveSpeed = Modifier("move_speed_multiplier", CharacterModifier.Movement);
    public static readonly CharacterFeature<float> SkinHealing = Modifier("skin_healing_multiplier", CharacterModifier.SkinHealing);
    public static readonly CharacterFeature<float> HungerRate = Modifier("hunger_rate_multiplier", CharacterModifier.Hunger);
    public static readonly CharacterFeature<float> ThirstRate = Modifier("thirst_rate_multiplier", CharacterModifier.Thirst);
    public static readonly CharacterFeature<float> WetnessCooling = Modifier("wetness_cooling_multiplier", CharacterModifier.WetnessCooling);
    public static readonly CharacterFeature<float> AmbientExchange = Modifier("ambient_temperature_exchange_multiplier", CharacterModifier.AmbientExchange);
    public static readonly CharacterFeature<float> MetabolicHeat = Modifier("metabolic_heat_multiplier", CharacterModifier.MetabolicHeat);
    public static readonly CharacterFeature<float> ColdResponse = Modifier("cold_response_multiplier", CharacterModifier.ColdResponse);
    public static readonly CharacterFeature<float> DryingMultiplier = Modifier("drying_rate_multiplier", CharacterModifier.Drying);
    public static readonly CharacterFeature<float> WaterWetting = Modifier("water_wetting_multiplier", CharacterModifier.WaterWetting);
    public static readonly CharacterFeature<float> Insulation = Modifier("insulation_multiplier", CharacterModifier.Insulation);
    public static readonly CharacterFeature<float> WaterAdaptationMultiplier = Modifier("water_temperature_adaptation_multiplier", CharacterModifier.WaterAdaptation);
    public static readonly CharacterFeature<float> DryingRate = Number("drying_rate", 0);
    public static readonly CharacterFeature<float> SweatThreshold = Number("sweat_temperature_threshold");
    public static readonly CharacterFeature<float> SweatRate = Number("sweat_rate", 0);
    public static readonly CharacterFeature<WaterTemperatureAdaptation> WaterAdaptation = new("water_temperature_adaptation", WaterTemperatureAdaptation.Parse);
    public static readonly CharacterFeature<ReadOnlyCollection<StatusEffect>> StatusEffects = new("status_effects", token => {
        if (!(token is JArray array)) throw new JsonSerializationException("expected an array.");
        return Array.AsReadOnly(array.Select(StatusEffect.Parse).ToArray());
    }, describe: (character, effects) => string.Join("\n", effects.Select(effect => character.Translate(effect.Quirks))
        .Where(text => !string.IsNullOrWhiteSpace(text))));

    public static CharacterFeature<bool> Boolean(string id) => new(id, CharacterFiles.ReadBoolean);
    public static CharacterFeature<bool> Boolean(string id, Func<RegisteredCharacter, bool, string?>? describe) => new(id, CharacterFiles.ReadBoolean, describe: describe);
    static CharacterFeature<float> Modifier(string id, CharacterModifier modifier)
    {
        var feature = Number(id, 0, describe: modifier == CharacterModifier.SkinHealing
            ? (_, value) => value == 0 ? CharacterQuirks.Message("no_skin_healing") : null
            : modifier == CharacterModifier.WetnessCooling ? (_, value) => value == 0 ? CharacterQuirks.Message("no_wet_cooling") : null : null);
        modifiers.Add(modifier, feature);
        return feature;
    }
    public static CharacterFeature<float> ForModifier(CharacterModifier modifier) => modifiers[modifier];
    /// <summary>Configured factor multiplied by all active conditional factors; original bodies return 1.</summary>
    public static float GetMultiplier(Body body, CharacterModifier modifier) => body.GetComponent<CharacterIdentity>()?.GetMultiplier(modifier) ?? 1;
    public static CharacterFeature<float> Number(string id, float min, float max) => Number(id, min, max, null);
    public static CharacterFeature<float> Number(string id, float min = float.MinValue, float max = float.MaxValue,
        Func<RegisteredCharacter, float, string?>? describe = null) => new(id,
        CharacterFiles.ReadNumber, value => {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < min || value > max)
                throw new ArgumentOutOfRangeException(id, "expected a finite number in [" + min + ", " + max + "].");
        }, describe);
    static CharacterFeatures() { }
    internal static void Initialize() { }
}
