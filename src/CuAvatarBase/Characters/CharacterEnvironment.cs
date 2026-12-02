using System;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CuAvatarBase;

/// <summary>World fluid IDs reported by FluidManager. Scalding liquid retains its original damage behavior.</summary>
public enum WorldLiquid { None = 0, Groundwater = 1, Lumalgae = 2, Oil = 3, Sap = 4, DirtyWater = 5, Scalding = 6, RedSludge = 7 }

/// <summary>Live environmental measurements. The game exposes regional ambient temperature, not a separate water temperature.</summary>
public readonly struct CharacterEnvironment
{
    public float AmbientTemperature { get; }
    public WorldLiquid BodyLiquid { get; }
    public WorldLiquid HeadLiquid { get; }
    public bool InLiquid => BodyLiquid != WorldLiquid.None;
    public bool HeadSubmerged => HeadLiquid != WorldLiquid.None;
    CharacterEnvironment(float ambient, WorldLiquid bodyLiquid, WorldLiquid headLiquid)
    { AmbientTemperature = ambient; BodyLiquid = bodyLiquid; HeadLiquid = headLiquid; }

    /// <summary>Read after the body's Ready event, on Unity's main thread.</summary>
    public static CharacterEnvironment Read(Body body)
    {
        var world = WorldGeneration.world;
        return new CharacterEnvironment(world.ambientTemperature,
            (WorldLiquid)FluidManager.main.WaterInfo(world.WorldToBlockPos(body.transform.position)).type,
            (WorldLiquid)FluidManager.main.WaterInfo(world.WorldToBlockPos(body.limbs[0].transform.position)).type);
    }
    internal static ReadOnlyCollection<WorldLiquid> ParseLiquids(JToken token)
    {
        if (!(token is JArray array)) throw new JsonSerializationException(token.Path + ": expected an array of fluid IDs 1 through 7.");
        var liquids = new WorldLiquid[array.Count];
        for (int i = 0; i < array.Count; i++)
        {
            if (array[i].Type != JTokenType.Integer)
                throw new JsonSerializationException(array[i].Path + ": expected an integer fluid ID.");
            liquids[i] = (WorldLiquid)array[i].Value<int>();
        }
        return Array.AsReadOnly(liquids.Distinct().ToArray());
    }
}

/// <summary>Temperature adaptation in selected body-contact liquids; independent of breathing with gills.</summary>
public sealed class WaterTemperatureAdaptation
{
    /// <summary>Null follows regional ambient temperature; a number supplies a fixed target in degrees Celsius.</summary>
    public float? Target { get; }
    /// <summary>Interpolation fraction per original temperature check, before the adaptation multiplier.</summary>
    public float Strength { get; }
    public ReadOnlyCollection<WorldLiquid> Liquids { get; }
    public WaterTemperatureAdaptation(float? target = 37, float strength = .15f, params WorldLiquid[] liquids)
    {
        if (target.HasValue && !float.IsFinite(target.Value)) throw new ArgumentOutOfRangeException(nameof(target), "Temperature target must be finite.");
        if (!float.IsFinite(strength) || strength < 0 || strength > 1) throw new ArgumentOutOfRangeException(nameof(strength), "Adaptation strength must be in [0, 1].");
        var chosen = liquids.Length == 0 ? new[] { WorldLiquid.Groundwater, WorldLiquid.Lumalgae, WorldLiquid.DirtyWater } : liquids;
        if (chosen.Any(value => value < WorldLiquid.Groundwater || value > WorldLiquid.RedSludge))
            throw new ArgumentOutOfRangeException(nameof(liquids), "Adaptation requires fluid IDs 1 through 7.");
        Target = target; Strength = strength; Liquids = Array.AsReadOnly(chosen.Distinct().ToArray());
    }
    internal static WaterTemperatureAdaptation Parse(JToken token)
    {
        if (!(token is JObject json)) throw new JsonSerializationException(token.Path + ": expected a temperature adaptation object.");
        CharacterFiles.CheckKeys(json, "target", "strength", "liquids");
        float? target = 37;
        if (json["target"] is JToken value)
            target = value.Type == JTokenType.String && value.Value<string>() == "ambient" ? null : CharacterFiles.ReadNumber(value);
        var liquids = json["liquids"] is JToken allowed ? CharacterEnvironment.ParseLiquids(allowed).ToArray() : Array.Empty<WorldLiquid>();
        if (json["liquids"] != null && liquids.Length == 0)
            throw new JsonSerializationException(json["liquids"]!.Path + ": choose at least one liquid; strength 0 disables adaptation.");
        return new WaterTemperatureAdaptation(target,
            json["strength"] is JToken strength ? CharacterFiles.ReadNumber(strength) : .15f, liquids);
    }
}
