using HarmonyLib;
using UnityEngine;

namespace CuAvatarBase;

[HarmonyPatch(typeof(PreRunScript), "Start")]
static class MenuStartPatch
{
    static void Postfix(PreRunScript __instance)
    {
        Plugin.Instance.LoadCharacterFiles();
        UI.CharacterCarousel.Attach(__instance);
    }
}

[HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.SelectCharacter))]
static class SelectCharacterPatch
{
    static bool Prefix(int chr) => UI.CharacterCarousel.IsUnlocked(chr);
    static void Postfix(PreRunScript __instance)
    {
        var carousel = __instance.GetComponent<UI.CharacterCarousel>();
        if (carousel) carousel.FocusSelection();
    }
}

[HarmonyPatch(typeof(PreRunScript), "UpdateCharacterText")]
static class CharacterTextPatch
{
    static bool Prefix(PreRunScript __instance)
    {
        var c = CharacterRegistry.Selected;
        if (c == null) return true;
        UI.CharacterCarousel.SetText(__instance, c.SelectionIndex);
        return false;
    }
}

[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.SpawnCharacter))]
static class SpawnCharacterPatch
{
    static bool Prefix(int chr, ref GameObject __result)
    {
        var c = CharacterRegistry.Find(chr);
        if (c == null) return true;
        var d = c.Definition;
        __result = Object.Instantiate(d.Prefab ? d.Prefab! : CharacterRegistry.GetVanillaPrefab(d.BaseCharacter), Vector3.zero, Quaternion.identity);
        var body = __result.GetComponentInChildren<Body>(true);
        var identity = body.GetComponent<CharacterIdentity>() ?? body.gameObject.AddComponent<CharacterIdentity>();
        // Body.Awake has initialized Skills; apply custom values before Body.Start.
        body.skills.Setup(c.SelectionIndex);
        identity.Initialize(body, c);
        return false;
    }
}

[HarmonyPatch(typeof(PlayerCamera), "Awake")]
static class LastCharacterPatch
{
    static void Postfix(PlayerCamera __instance)
    {
        if (CharacterRegistry.ForBody(__instance.body) != null)
            PlayerPrefs.SetInt("lastchar", __instance.body.charType);
    }
}

[HarmonyPatch(typeof(Skills), nameof(Skills.BaseSkills))]
static class BaseSkillsPatch
{
    static bool Prefix(int chr, ref int[] __result)
    {
        var c = CharacterRegistry.Find(chr);
        if (c == null) return true;
        __result = c.Definition.Stats?.Skills() ?? Skills.BaseSkills((int)c.Definition.BaseCharacter);
        return false;
    }
}

[HarmonyPatch(typeof(Skills), nameof(Skills.BaseMultipliers))]
static class BaseMultipliersPatch
{
    static bool Prefix(int chr, ref float[] __result)
    {
        var c = CharacterRegistry.Find(chr);
        if (c == null) return true;
        __result = c.Definition.Stats?.Multipliers() ?? Skills.BaseMultipliers((int)c.Definition.BaseCharacter);
        return false;
    }
}

[HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.StartRun))]
static class StartRunPatch
{
    static bool Prefix(PreRunScript __instance)
    {
        var carousel = __instance.GetComponent<UI.CharacterCarousel>();
        return carousel ? carousel.CanStart : UI.CharacterCarousel.IsUnlocked(PreRunScript.characterSelected);
    }
}

[HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.StartTutorial))]
static class TutorialPatch
{
    static void Prefix()
    {
        if (CharacterRegistry.Selected != null) PreRunScript.characterSelected = 0;
    }
}
