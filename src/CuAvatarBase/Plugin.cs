using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace CuAvatarBase;

[BepInPlugin(Id, "CU Avatar Base", "0.5.0")]
[BepInProcess("CasualtiesUnknown.exe")]
public sealed class Plugin : BaseUnityPlugin
{
    public const string Id = "xy117.cuavatarbase";
    Harmony harmony = null!;
    internal static Plugin Instance = null!;
    internal static ConfigEntry<bool> AnimateSelection = null!;
    void Awake()
    {
        Instance = this;
        CharacterFeatures.Initialize();
        AnimateSelection = Config.Bind("Selection", "Animate", true, "Slide characters when browsing. Disable for instant transitions.");
        harmony = new Harmony(Id);
        harmony.PatchAll(typeof(Plugin).Assembly);
        // Also handles loading the library after the menu has already started.
        if (PreRunScript.instance && PreRunScript.instance.runSettingObjects != null)
        {
            LoadCharacterFiles();
            UI.CharacterCarousel.Attach(PreRunScript.instance);
        }
        Logger.LogInfo("CU Avatar Base loaded.");
    }
    internal void LoadCharacterFiles() => CharacterFiles.LoadInstalled(Logger);
    void OnDestroy()
    {
        foreach (var carousel in Resources.FindObjectsOfTypeAll<UI.CharacterCarousel>())
            DestroyImmediate(carousel);
        harmony?.UnpatchSelf();
        CharacterFiles.DisposeAssets();
    }
}
