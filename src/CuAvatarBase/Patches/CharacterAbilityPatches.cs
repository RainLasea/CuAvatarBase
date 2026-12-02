using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace CuAvatarBase;

// Replace only known behavior comparisons. Appearance, dialogue and save indices keep using Body.charType.
[HarmonyPatch]
static class VanillaBehaviorPatch
{
    static readonly FieldInfo TypeField = AccessTools.Field(typeof(Body), nameof(Body.charType));
    static readonly Dictionary<MethodBase, VanillaTrait[]> Routes = BuildRoutes();
    static readonly MethodBase WetTalk = AccessTools.Method(typeof(Talker), "Update");
    static readonly MethodBase Mood = AccessTools.PropertyGetter(typeof(Body), nameof(Body.totalHappiness));

    static Dictionary<MethodBase, VanillaTrait[]> BuildRoutes()
    {
        var result = new Dictionary<MethodBase, VanillaTrait[]>();
        void Add(Type type, string method, params VanillaTrait[] traits) => result.Add(AccessTools.Method(type, method,
            method == "Eat" ? new[] { typeof(float), typeof(float), typeof(int) } : null), traits);
        Add(typeof(Body), "get_totalHappiness", VanillaTrait.EmotionDamping);
        Add(typeof(Body), "get_canRead", VanillaTrait.Illiteracy);
        Add(typeof(Body), "Eat", VanillaTrait.MeatFoodIntolerance, VanillaTrait.PlantFoodIntolerance);
        Add(typeof(Body), "HandleGroundedState", VanillaTrait.WaterRest);
        Add(typeof(Body), "HandleBody", VanillaTrait.SicknessImmunity, VanillaTrait.FastFatLoss, VanillaTrait.EmotionDamping, VanillaTrait.SicknessImmunity);
        Add(typeof(Body), "WakeUp", VanillaTrait.GoodSleep, VanillaTrait.GoodSleep, VanillaTrait.GoodSleep);
        Add(typeof(Body), "GetTotalInsulation", VanillaTrait.LowInsulation);
        Add(typeof(PlayerCamera), "HandleInput", VanillaTrait.GunHandling);
        Add(typeof(PlayerCamera), "HandleGunMenu", VanillaTrait.GunHandling);
        Add(typeof(PlayerCamera), "HandleScreenShaders", VanillaTrait.FineColorVision, VanillaTrait.NightVision);
        Add(typeof(PlayerCamera), "HandleTradeMenu", VanillaTrait.HaggleRestriction, VanillaTrait.HugRestriction);
        Add(typeof(TraderScript), "TryHug", VanillaTrait.HugAversion);
        Add(typeof(TraderScript), "Threaten", VanillaTrait.Intimidation);
        Add(typeof(TraderScript), "OnWillRenderObject", VanillaTrait.GoreTolerance);
        Add(typeof(CorpseScript), "Start", VanillaTrait.GoreTolerance);
        Add(typeof(CorpseScript), "OnDestroy", VanillaTrait.GoreTolerance);
        Add(typeof(CorpseScript), "OnWillRenderObject", VanillaTrait.GoreTolerance, VanillaTrait.GoreTolerance);
        Add(typeof(DryModifier), "Initialize", VanillaTrait.KeepWaterInDryLayers);
        Add(typeof(CustomItemBehaviour), "Update", VanillaTrait.LightBulbEating);
        Add(typeof(PantSound), "TryGrowl", VanillaTrait.Growling);

        // Item.SetupItems stores food behavior in compiler-generated delegates. Discover by the exact Body field comparison.
        foreach (var nested in typeof(Item).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
        foreach (var method in nested.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (method.GetMethodBody() == null) continue;
            var code = PatchProcessor.ReadMethodBody(method).ToList();
            var traits = new List<VanillaTrait>();
            for (int i = 0; i + 1 < code.Count; i++) if (code[i].Key == OpCodes.Ldfld && Equals(code[i].Value, TypeField))
            {
                if (code[i + 1].Key == OpCodes.Ldc_I4_1) traits.Add(VanillaTrait.LeafFoodTolerance);
                else if (code[i + 1].Key == OpCodes.Ldc_I4_2) traits.Add(VanillaTrait.UnpalatableFoodTolerance);
            }
            if (traits.Count > 0) result.Add(method, traits.ToArray());
        }
        return result;
    }
    static IEnumerable<MethodBase> TargetMethods() => Routes.Keys.Concat(new[] { WetTalk });

    static int BehaviorIndex(Body body, VanillaTrait trait, int expected)
    {
        bool enabled = VanillaTraits.IsEnabled(body, trait);
        if (trait == VanillaTrait.Growling) enabled = !enabled;
        return enabled ? expected : -1;
    }
    static int WetComplaintIndex(Body body) => CharacterFeatures.WetnessMood.Get(body, body.hasGills ? .05f : -.05f) >= 0 ? 2 : 0;

    // Preserve the original placement of wetness inside the happiness formula, including its clamp and downstream modifiers.
    static float MoodWetness(Body body)
    {
        if (!CharacterFeatures.WetnessMood.TryGet(body, out float coefficient)) return body.wetness;
        return body.wetness * -coefficient / (.05f * (body.hasGills ? -1 : 1));
    }

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        Routes.TryGetValue(__originalMethod, out var traits);
        int replaced = 0;
        bool wetMood = false;
        for (int i = 0; i < code.Count; i++)
        {
            var instruction = code[i];
            if (__originalMethod == Mood && instruction.LoadsField(AccessTools.Field(typeof(Body), nameof(Body.wetness))))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.Method(typeof(VanillaBehaviorPatch), nameof(MoodWetness));
                wetMood = true;
            }
            else if (instruction.LoadsField(TypeField))
            {
                // Talker.Update also switches on identity for voice lines; only its wetness comparison is a behavior switch.
                if (__originalMethod == WetTalk && (i + 1 >= code.Count || code[i + 1].opcode != OpCodes.Ldc_I4_2))
                {
                    yield return instruction;
                    continue;
                }
                if (i + 1 >= code.Count || (code[i + 1].opcode != OpCodes.Ldc_I4_1 && code[i + 1].opcode != OpCodes.Ldc_I4_2))
                    throw new InvalidOperationException("Unexpected character comparison in " + __originalMethod + "; CU Avatar Base needs an update.");
                if (__originalMethod == WetTalk)
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(VanillaBehaviorPatch), nameof(WetComplaintIndex));
                    replaced++;
                }
                else
                {
                    if (traits == null || replaced >= traits.Length) throw new InvalidOperationException("Unexpected trait count in " + __originalMethod);
                    var first = new CodeInstruction(OpCodes.Ldc_I4, (int)traits[replaced++]);
                    first.MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return first;
                    yield return new CodeInstruction(code[i + 1].opcode);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(VanillaBehaviorPatch), nameof(BehaviorIndex)));
                    continue;
                }
            }
            yield return instruction;
        }
        if (replaced != (traits?.Length ?? 1) || (__originalMethod == Mood && !wetMood))
            throw new InvalidOperationException("Character behavior changed in " + __originalMethod + "; CU Avatar Base needs an update.");
    }
}

[HarmonyPatch(typeof(Body), "HandleDogWaterShaking")]
static class WaterShakingPatch
{
    static bool Prefix(Body __instance) => VanillaTraits.IsEnabled(__instance, VanillaTrait.WaterShaking);
}

// Apply multipliers at the original calculation sites so saved values and other mods' field changes remain intact.
[HarmonyPatch]
static class CharacterMultiplierPatch
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.PropertyGetter(typeof(Body), nameof(Body.actualMaxSpeed));
        yield return AccessTools.PropertyGetter(typeof(Body), nameof(Body.actualMoveForce));
        yield return AccessTools.PropertyGetter(typeof(Body), nameof(Body.BaseHungerRate));
        yield return AccessTools.Method(typeof(Body), nameof(Body.BaseThirstRate));
        yield return AccessTools.PropertyGetter(typeof(Limb), nameof(Limb.SkinHealRate));
        yield return AccessTools.PropertyGetter(typeof(Body), nameof(Body.baseTemperatureLerpRate));
        yield return AccessTools.Method(typeof(Body), nameof(Body.GetTotalInsulation));
    }
    static void Postfix(object __instance, MethodBase __originalMethod, ref float __result)
    {
        var body = __instance is Limb limb ? limb.body : (Body)__instance;
        var modifier = __originalMethod.Name switch {
            "get_BaseHungerRate" => CharacterModifier.Hunger, "BaseThirstRate" => CharacterModifier.Thirst,
            "get_SkinHealRate" => CharacterModifier.SkinHealing, "get_baseTemperatureLerpRate" => CharacterModifier.AmbientExchange,
            "GetTotalInsulation" => CharacterModifier.Insulation, _ => CharacterModifier.Movement
        };
        __result *= CharacterFeatures.GetMultiplier(body, modifier);
        if (modifier == CharacterModifier.Insulation) __result = UnityEngine.Mathf.Max(.5f, __result);
    }
}

// Change individual environmental terms at their original calculation sites; keep thermal injuries and other body updates intact.
[HarmonyPatch]
static class EnvironmentAbilityPatch
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Body), "HandleBodyTemperature");
        yield return AccessTools.Method(typeof(Body), "HandleBody");
        yield return AccessTools.Method(typeof(Body), "HandlePhysics");
        yield return AccessTools.Method(typeof(PlayerCamera), "HandleScreenShaders");
        yield return AccessTools.Method(typeof(LiquidAffect), "FixedUpdate");
    }
    static float Scale(float value, Body body, CharacterModifier modifier) => value * CharacterFeatures.GetMultiplier(body, modifier);
    static float DryingAmount(float nativeAmount, Body body) =>
        (CharacterFeatures.DryingRate.TryGet(body, out float rate) ? rate * UnityEngine.Time.deltaTime : nativeAmount) *
        CharacterFeatures.GetMultiplier(body, CharacterModifier.Drying);
    static bool CanBreatheWithGills(Body body) => body.hasGills &&
        (!CharacterFeatures.GillLiquids.TryGet(body, out var liquids) || liquids.Contains(CharacterEnvironment.Read(body).HeadLiquid));
    static bool CanAdaptTemperature(Body body) => CharacterFeatures.WaterAdaptation.TryGet(body, out var adaptation)
        ? adaptation.Strength > 0 && adaptation.Liquids.Contains(CharacterEnvironment.Read(body).BodyLiquid) : body.hasGills;
    static float WaterTarget(Body body) => CharacterFeatures.WaterAdaptation.TryGet(body, out var adaptation)
        ? adaptation.Target ?? WorldGeneration.world.ambientTemperature : 37;
    static float WaterStrength(Body body) => (CharacterFeatures.WaterAdaptation.TryGet(body, out var adaptation) ? adaptation.Strength : .15f) *
        CharacterFeatures.GetMultiplier(body, CharacterModifier.WaterAdaptation);

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var code = instructions.ToList();
        var wetness = AccessTools.Field(typeof(Body), nameof(Body.wetness));
        var gills = AccessTools.Field(typeof(Body), nameof(Body.hasGills));
        var bodyTemperature = AccessTools.Field(typeof(Body), nameof(Body.temperature));
        var lerp = AccessTools.Method(typeof(UnityEngine.Mathf), nameof(UnityEngine.Mathf.Lerp), new[] { typeof(float), typeof(float), typeof(float) });
        int changes = 0;
        int dryingSub = -1;
        if (__originalMethod.DeclaringType == typeof(Body) && __originalMethod.Name == "HandleBody")
        {
            int store = code.FindIndex(instruction => instruction.StoresField(wetness));
            for (int i = store - 1; i >= 0 && i >= store - 12; i--) if (code[i].opcode == OpCodes.Sub) { dryingSub = i; break; }
            if (dryingSub < 0) throw new InvalidOperationException("Body drying calculation changed; CU Avatar Base needs an update.");
        }
        for (int i = 0; i < code.Count; i++)
        {
            var instruction = code[i];
            string? replacement = null;
            string? setting = null;
            CharacterModifier? scale = null;
            bool thermal = __originalMethod.Name == "HandleBodyTemperature";
            if (i == dryingSub)
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(EnvironmentAbilityPatch), nameof(DryingAmount)));
                changes++;
            }
            if (thermal && instruction.opcode == OpCodes.Ldc_R4)
            {
                float value = (float)instruction.operand;
                if (value == .001f) scale = CharacterModifier.WetnessCooling;
                else if (value == .04f) scale = CharacterModifier.MetabolicHeat;
                else if (value == .03f || value == .035f ||
                    (value == .01f && i > 0 && code[i - 1].LoadsField(bodyTemperature))) scale = CharacterModifier.ColdResponse;
                else if (value == 37.5f) setting = nameof(CharacterFeatures.SweatThreshold);
                else if (value == 37f) replacement = nameof(WaterTarget);
                else if (value == .15f && i + 1 < code.Count && code[i + 1].Calls(lerp)) replacement = nameof(WaterStrength);
                else if (value == 1f && i > 0 && code[i - 1].LoadsField(wetness)) setting = nameof(CharacterFeatures.SweatRate);
            }
            if (instruction.LoadsField(gills))
            {
                replacement = thermal ? nameof(CanAdaptTemperature) : nameof(CanBreatheWithGills);
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.Method(typeof(EnvironmentAbilityPatch), replacement);
                replacement = null;
                changes++;
            }
            if (replacement != null)
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(EnvironmentAbilityPatch), replacement));
                changes++;
                continue;
            }
            if (setting != null)
            {
                yield return new CodeInstruction(OpCodes.Ldsfld, AccessTools.Field(typeof(CharacterFeatures), setting))
                    .MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Callvirt, AccessTools.Method(typeof(CharacterFeature<float>), nameof(CharacterFeature<float>.Get), new[] { typeof(Body), typeof(float) }));
                changes++;
                continue;
            }
            if (__originalMethod.DeclaringType == typeof(LiquidAffect) && instruction.opcode == OpCodes.Ldc_R4 && (float)instruction.operand == 15 &&
                i > 0 && code[i - 1].LoadsField(wetness))
                scale = CharacterModifier.WaterWetting;
            yield return instruction;
            if (scale.HasValue)
            {
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                if (__originalMethod.DeclaringType == typeof(LiquidAffect))
                    yield return new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(LiquidAffect), "body"));
                yield return new CodeInstruction(OpCodes.Ldc_I4, (int)scale.Value);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(EnvironmentAbilityPatch), nameof(Scale)));
                changes++;
            }
        }
        int expected = __originalMethod.Name == "HandleBodyTemperature" ? 11 : 1;
        if (changes != expected) throw new InvalidOperationException("Environmental calculation changed in " + __originalMethod +
            ": expected " + expected + " terms, found " + changes + "; CU Avatar Base needs an update.");
    }
}
