using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuAvatarBase;

/// <summary>Supported body measurements, limb resources and boolean conditions.</summary>
public enum CharacterValue
{
    Wetness, Hunger, Thirst, Temperature, Happiness, Energy, BloodOxygen,
    SkinHealth, MuscleHealth, Pain, InWater, Sleeping, Conscious,
    AmbientTemperature, TemperatureDifference, LiquidType, HeadLiquidType, HeadSubmerged
}

/// <summary>A lower-inclusive, upper-exclusive interval, optionally intersected with a set of values.</summary>
public readonly struct ValueRange
{
    public float? AtLeast { get; }
    public float? Below { get; }
    public ReadOnlyCollection<float>? OneOf { get; }
    public ValueRange(float? atLeast, float? below) : this(atLeast, below, null) { }
    public ValueRange(float? atLeast = null, float? below = null, IReadOnlyCollection<float>? oneOf = null)
    {
        if ((atLeast.HasValue && !float.IsFinite(atLeast.Value)) || (below.HasValue && !float.IsFinite(below.Value)) ||
            (atLeast.HasValue && below.HasValue && atLeast >= below))
            throw new ArgumentException("Condition bounds must be finite and at_least must be less than below.");
        if (oneOf != null && (oneOf.Count == 0 || oneOf.Any(value => !float.IsFinite(value))))
            throw new ArgumentException("one_of must contain at least one finite value.", nameof(oneOf));
        AtLeast = atLeast; Below = below;
        OneOf = oneOf == null ? null : Array.AsReadOnly(oneOf.Distinct().ToArray());
    }
    public bool Contains(float value) => (!AtLeast.HasValue || value >= AtLeast.Value) && (!Below.HasValue || value < Below.Value) &&
        (OneOf == null || OneOf.Contains(value));
}

/// <summary>Conditional rates per game second and multipliers. Rules stack in file order; all conditions use the same frame snapshot.</summary>
public sealed class StatusEffect
{
    public IReadOnlyDictionary<CharacterValue, ValueRange> When { get; }
    public IReadOnlyDictionary<CharacterValue, float> Rates { get; }
    public IReadOnlyDictionary<CharacterModifier, float> Multipliers { get; }
    public float SkinHealingMultiplier => GetMultiplier(CharacterModifier.SkinHealing);
    public float MovementMultiplier => GetMultiplier(CharacterModifier.Movement);
    /// <summary>Optional important quirk text or character translation key, shown before the character's own quirks.</summary>
    public string Quirks { get; }
    public StatusEffect(IReadOnlyDictionary<CharacterValue, ValueRange>? when,
        IReadOnlyDictionary<CharacterValue, float>? rates, float skinHealingMultiplier, float movementMultiplier)
        : this(when, rates, skinHealingMultiplier, movementMultiplier, null) { }
    public StatusEffect(IReadOnlyDictionary<CharacterValue, ValueRange>? when,
        IReadOnlyDictionary<CharacterValue, float>? rates, float skinHealingMultiplier, float movementMultiplier,
        IReadOnlyDictionary<CharacterModifier, float>? multipliers)
        : this(when, rates, skinHealingMultiplier, movementMultiplier, multipliers, null) { }
    public StatusEffect(IReadOnlyDictionary<CharacterValue, ValueRange>? when = null,
        IReadOnlyDictionary<CharacterValue, float>? rates = null, float skinHealingMultiplier = 1, float movementMultiplier = 1,
        IReadOnlyDictionary<CharacterModifier, float>? multipliers = null, string? quirks = null)
    {
        var conditions = new Dictionary<CharacterValue, ValueRange>();
        if (when != null) foreach (var pair in when)
        {
            if (!Enum.IsDefined(typeof(CharacterValue), pair.Key) || IsLimb(pair.Key))
                throw new ArgumentException("Conditions must read a body measurement or boolean state.", nameof(when));
            conditions.Add(pair.Key, pair.Value);
        }
        var changes = new Dictionary<CharacterValue, float>();
        if (rates != null) foreach (var pair in rates)
        {
            if (!Enum.IsDefined(typeof(CharacterValue), pair.Key) || pair.Key >= CharacterValue.InWater || !float.IsFinite(pair.Value))
                throw new ArgumentException("Rates require a numeric resource and finite units per game second.", nameof(rates));
            changes.Add(pair.Key, pair.Value);
        }
        var factors = new Dictionary<CharacterModifier, float>();
        // Legacy shorthand fields and the typed map are factors in the same calculation.
        var entries = (multipliers ?? Enumerable.Empty<KeyValuePair<CharacterModifier, float>>()).Concat(new[] {
            new KeyValuePair<CharacterModifier, float>(CharacterModifier.SkinHealing, skinHealingMultiplier),
            new KeyValuePair<CharacterModifier, float>(CharacterModifier.Movement, movementMultiplier)
        });
        foreach (var factor in entries)
        {
            if (!Enum.IsDefined(typeof(CharacterModifier), factor.Key) || !float.IsFinite(factor.Value) || factor.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(multipliers), "Multipliers must be finite and non-negative and use a supported modifier.");
            float combined = (factors.TryGetValue(factor.Key, out float existing) ? existing : 1) * factor.Value;
            if (!float.IsFinite(combined)) throw new ArgumentOutOfRangeException(nameof(multipliers), "Combined multipliers must be finite.");
            factors[factor.Key] = combined;
        }
        When = new ReadOnlyDictionary<CharacterValue, ValueRange>(conditions);
        Rates = new ReadOnlyDictionary<CharacterValue, float>(changes);
        Multipliers = new ReadOnlyDictionary<CharacterModifier, float>(factors);
        Quirks = quirks ?? "";
    }
    public float GetMultiplier(CharacterModifier modifier) => Multipliers.TryGetValue(modifier, out float factor) ? factor : 1;
    internal bool Matches(Body body)
    {
        foreach (var pair in When) if (!pair.Value.Contains(Read(body, pair.Key))) return false;
        return true;
    }
    internal static bool IsLimb(CharacterValue value) => value >= CharacterValue.SkinHealth && value <= CharacterValue.Pain;
    internal static bool IsBoolean(CharacterValue value) => value == CharacterValue.InWater || value == CharacterValue.Sleeping ||
        value == CharacterValue.Conscious || value == CharacterValue.HeadSubmerged;
    internal static float Read(Body body, CharacterValue value) => value switch {
        CharacterValue.Wetness => body.wetness, CharacterValue.Hunger => body.hunger, CharacterValue.Thirst => body.thirst,
        CharacterValue.Temperature => body.temperature, CharacterValue.Happiness => body.happiness,
        CharacterValue.Energy => body.energy, CharacterValue.BloodOxygen => body.bloodOxygen,
        CharacterValue.InWater => body.bodyAffect && body.bodyAffect.wasWater ? 1 : 0,
        CharacterValue.Sleeping => body.sleeping ? 1 : 0, CharacterValue.Conscious => body.conscious ? 1 : 0,
        CharacterValue.AmbientTemperature => WorldGeneration.world.ambientTemperature,
        CharacterValue.TemperatureDifference => body.temperature - WorldGeneration.world.ambientTemperature,
        CharacterValue.LiquidType => (int)CharacterEnvironment.Read(body).BodyLiquid,
        CharacterValue.HeadLiquidType => (int)CharacterEnvironment.Read(body).HeadLiquid,
        CharacterValue.HeadSubmerged => CharacterEnvironment.Read(body).HeadSubmerged ? 1 : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
    internal static void Apply(Body body, CharacterValue value, float change)
    {
        if (IsLimb(value))
        {
            foreach (var limb in body.limbs)
            {
                if (limb.dismembered || limb.prostheticInfo.hasProsthetic) continue;
                switch (value)
                {
                    case CharacterValue.SkinHealth: limb.skinHealth = Mathf.Clamp(limb.skinHealth + change, 0, 100); break;
                    case CharacterValue.MuscleHealth: limb.muscleHealth = Mathf.Clamp(limb.muscleHealth + change, 0, 100); break;
                    case CharacterValue.Pain: limb.pain = Mathf.Clamp(limb.pain + change, 0, 100); break;
                }
            }
            return;
        }
        float next = Read(body, value) + change;
        switch (value)
        {
            case CharacterValue.Wetness: body.wetness = Mathf.Clamp(next, 0, 100); break;
            case CharacterValue.Hunger: body.hunger = Mathf.Clamp(next, -50, 125); break;
            case CharacterValue.Thirst: body.thirst = Mathf.Clamp(next, -50, 250); break;
            case CharacterValue.Temperature: body.temperature = next; break;
            case CharacterValue.Happiness:
                float moodLimit = VanillaTraits.IsEnabled(body, VanillaTrait.EmotionDamping) ? 151.51515f : 100;
                body.happiness = Mathf.Clamp(next, -moodLimit, moodLimit); break;
            case CharacterValue.Energy: body.energy = Mathf.Clamp(next, 0, 100); break;
            case CharacterValue.BloodOxygen: body.bloodOxygen = Mathf.Clamp(next, 0, 100); break;
        }
    }
    internal static readonly Dictionary<string, CharacterValue> Names = new(StringComparer.Ordinal) {
        ["wetness"] = CharacterValue.Wetness, ["hunger"] = CharacterValue.Hunger, ["thirst"] = CharacterValue.Thirst,
        ["temperature"] = CharacterValue.Temperature, ["happiness"] = CharacterValue.Happiness,
        ["energy"] = CharacterValue.Energy, ["blood_oxygen"] = CharacterValue.BloodOxygen,
        ["skin_health"] = CharacterValue.SkinHealth, ["muscle_health"] = CharacterValue.MuscleHealth, ["pain"] = CharacterValue.Pain,
        ["in_water"] = CharacterValue.InWater, ["sleeping"] = CharacterValue.Sleeping, ["conscious"] = CharacterValue.Conscious,
        ["ambient_temperature"] = CharacterValue.AmbientTemperature, ["temperature_difference"] = CharacterValue.TemperatureDifference,
        ["liquid_type"] = CharacterValue.LiquidType, ["head_liquid_type"] = CharacterValue.HeadLiquidType, ["head_submerged"] = CharacterValue.HeadSubmerged
    };
    internal static StatusEffect Parse(JToken token)
    {
        if (!(token is JObject json)) throw new JsonSerializationException(token.Path + ": expected an effect object.");
        CharacterFiles.CheckKeys(json, "when", "rates", "skin_healing_multiplier", "movement_multiplier", "multipliers", "quirks");
        var conditions = new Dictionary<CharacterValue, ValueRange>();
        var rates = new Dictionary<CharacterValue, float>();
        foreach (string section in new[] { "when", "rates" })
        {
            if (!json.TryGetValue(section, out var entries)) continue;
            if (!(entries is JObject obj)) throw new JsonSerializationException(entries.Path + ": expected an object.");
            foreach (var p in obj.Properties())
            {
                if (!Names.TryGetValue(p.Name, out var value)) throw new JsonSerializationException(p.Path + ": unknown measurement.");
                if (section == "rates") { rates.Add(value, CharacterFiles.ReadNumber(p.Value)); continue; }
                if (IsBoolean(value))
                {
                    conditions.Add(value, CharacterFiles.ReadBoolean(p.Value) ? new ValueRange(atLeast: 1) : new ValueRange(below: 1));
                }
                else
                {
                    if (!(p.Value is JObject range)) throw new JsonSerializationException(p.Path + ": expected a condition object.");
                    CharacterFiles.CheckKeys(range, "at_least", "below", "one_of");
                    if (range.Count == 0) throw new JsonSerializationException(p.Path + ": supply at_least, below or one_of.");
                    float[]? choices = null;
                    if (range["one_of"] is JToken selection)
                    {
                        if (!(selection is JArray array)) throw new JsonSerializationException(selection.Path + ": expected an array.");
                        choices = array.Select(CharacterFiles.ReadNumber).ToArray();
                    }
                    conditions.Add(value, new ValueRange(range["at_least"] is JToken lower ? CharacterFiles.ReadNumber(lower) : null,
                        range["below"] is JToken upper ? CharacterFiles.ReadNumber(upper) : null, choices));
                }
            }
        }
        var multipliers = new Dictionary<CharacterModifier, float>();
        if (json["multipliers"] is JToken factors)
        {
            if (!(factors is JObject obj)) throw new JsonSerializationException(factors.Path + ": expected an object.");
            foreach (var p in obj.Properties())
            {
                if (!CharacterFeatures.ModifierNames.TryGetValue(p.Name, out var modifier)) throw new JsonSerializationException(p.Path + ": unknown modifier.");
                multipliers.Add(modifier, CharacterFiles.ReadNumber(p.Value));
            }
        }
        if (rates.Count == 0 && multipliers.Count == 0 && json["skin_healing_multiplier"] == null && json["movement_multiplier"] == null)
            throw new JsonSerializationException(token.Path + ": an effect must supply rates or multipliers.");
        return new StatusEffect(conditions, rates,
            json["skin_healing_multiplier"] is JToken healing ? CharacterFiles.ReadNumber(healing) : 1,
            json["movement_multiplier"] is JToken movement ? CharacterFiles.ReadNumber(movement) : 1, multipliers,
            CharacterFiles.ReadString(json, "quirks"));
    }
}
