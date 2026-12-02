using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CuAvatarBase;

/// <summary>Behavior switches independent of the body's original appearance and array index.</summary>
public enum VanillaTrait
{
    WaterShaking, Growling,
    MeatFoodIntolerance, GoodSleep, NightVision, FineColorVision, GunHandling, LeafFoodTolerance, HugAversion,
    PlantFoodIntolerance, SicknessImmunity, Illiteracy, EmotionDamping, WaterRest, FastFatLoss,
    LowInsulation, GoreTolerance, HaggleRestriction, HugRestriction, Intimidation, UnpalatableFoodTolerance,
    LightBulbEating, KeepWaterInDryLayers
}

/// <summary>Individual behavior switches. Omitted switches retain the original body's behavior.</summary>
public sealed class VanillaTraits
{
    internal static readonly VanillaTraits defaults = new();
    internal readonly Dictionary<VanillaTrait, bool> Overrides;
    public VanillaTraits(IReadOnlyDictionary<VanillaTrait, bool>? overrides = null)
    {
        Overrides = new Dictionary<VanillaTrait, bool>();
        if (overrides != null) foreach (var pair in overrides)
        {
            if (!Enum.IsDefined(typeof(VanillaTrait), pair.Key)) throw new ArgumentOutOfRangeException(nameof(overrides));
            Overrides.Add(pair.Key, pair.Value);
        }
    }
    public bool IsEnabled(VanillaTrait trait, VanillaCharacter bodyType)
    {
        if (Overrides.TryGetValue(trait, out bool enabled)) return enabled;
        int group = trait <= VanillaTrait.Growling ? 0 : trait <= VanillaTrait.HugAversion ? 1 : 2;
        return group == 0 ? bodyType != VanillaCharacter.Dune : (int)bodyType == group;
    }
    public static bool IsEnabled(Body body, VanillaTrait trait)
    {
        return (CharacterFeatures.VanillaTraits.TryGet(body, out var traits) ? traits : defaults)
            .IsEnabled(trait, (VanillaCharacter)body.charType);
    }
    internal static VanillaTraits Parse(JToken token)
    {
        if (!(token is JObject json)) throw new JsonSerializationException("expected an object.");
        var overrides = new Dictionary<VanillaTrait, bool>();
        foreach (var p in json.Properties())
        {
            bool value = CharacterFiles.ReadBoolean(p.Value);
            if (!Names.TryGetValue(p.Name, out var trait)) throw new JsonSerializationException(p.Path + ": unknown vanilla trait; use an individual ability name.");
            overrides.Add(trait, value);
        }
        return new VanillaTraits(overrides);
    }
    internal static readonly Dictionary<string, VanillaTrait> Names = new(StringComparer.Ordinal) {
        ["water_shaking"] = VanillaTrait.WaterShaking, ["growling"] = VanillaTrait.Growling,
        ["meat_food_intolerance"] = VanillaTrait.MeatFoodIntolerance, ["good_sleep"] = VanillaTrait.GoodSleep,
        ["night_vision"] = VanillaTrait.NightVision, ["gun_handling"] = VanillaTrait.GunHandling,
        ["fine_color_vision"] = VanillaTrait.FineColorVision,
        ["leaf_food_tolerance"] = VanillaTrait.LeafFoodTolerance, ["hug_aversion"] = VanillaTrait.HugAversion,
        ["plant_food_intolerance"] = VanillaTrait.PlantFoodIntolerance, ["sickness_immunity"] = VanillaTrait.SicknessImmunity,
        ["illiteracy"] = VanillaTrait.Illiteracy, ["emotion_damping"] = VanillaTrait.EmotionDamping,
        ["water_rest"] = VanillaTrait.WaterRest, ["fast_fat_loss"] = VanillaTrait.FastFatLoss,
        ["low_insulation"] = VanillaTrait.LowInsulation, ["gore_tolerance"] = VanillaTrait.GoreTolerance,
        ["haggle_restriction"] = VanillaTrait.HaggleRestriction, ["hug_restriction"] = VanillaTrait.HugRestriction,
        ["intimidation"] = VanillaTrait.Intimidation,
        ["unpalatable_food_tolerance"] = VanillaTrait.UnpalatableFoodTolerance,
        ["light_bulb_eating"] = VanillaTrait.LightBulbEating, ["keep_water_in_dry_layers"] = VanillaTrait.KeepWaterInDryLayers
    };
}
