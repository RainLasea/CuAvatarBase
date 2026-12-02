using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Emit;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuAvatarBase;

static class CharacterSave
{
    internal const string IdField = "cuAvatarBase.character";
    internal const string DataField = "cuAvatarBase.data";

    // Called only at SaveGame's Zip call site; other callers of Zip retain their original behavior.
    internal static byte[] ZipGameSave(string json)
    {
        var character = CharacterRegistry.ForBody(PlayerCamera.main.body);
        if (character != null)
        {
            var save = JObject.Parse(json);
            save[IdField] = character.Id;
            save[DataField] = PlayerCamera.main.body.GetComponent<CharacterIdentity>().SavedData.DeepClone();
            json = save.ToString(Formatting.None);
        }
        return SaveSystem.Zip(json);
    }

    // Called at TryLoadGame's parse site, before the original loader consumes the save file.
    internal static JObject ParseGameSave(string json)
    {
        var save = JObject.Parse(json);
        var identity = PlayerCamera.main.body.GetComponent<CharacterIdentity>();
        if (identity && save[DataField] is JObject obj)
            identity.SavedData = (JObject)obj.DeepClone();
        return save;
    }

    internal static RegisteredCharacter? Resolve(JObject save)
    {
        string? id = (string?)save[IdField];
        if (id == null) return null;
        if (CharacterRegistry.TryGet(id, out var character))
        {
            if (save[DataField] is JToken data && !(data is JObject))
                throw new InvalidOperationException(DataField + ": expected an object. The save has not been loaded.");
            return character;
        }
        throw new InvalidOperationException("This save needs character '" + id + "'. Install its character mod before continuing.");
    }
}

[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.TryLoadGame))]
static class RestoreCharacterDataPatch
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var parse = AccessTools.Method(typeof(JObject), nameof(JObject.Parse), new[] { typeof(string) });
        bool found = false;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(parse))
            {
                instruction.operand = AccessTools.Method(typeof(CharacterSave), nameof(CharacterSave.ParseGameSave));
                found = true;
            }
            yield return instruction;
        }
        if (!found) throw new InvalidOperationException("TryLoadGame no longer calls JObject.Parse; CU Avatar Base needs an update.");
    }
}

[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.SaveGame))]
static class SaveCharacterPatch
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var zip = AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.Zip));
        var replacement = AccessTools.Method(typeof(CharacterSave), nameof(CharacterSave.ZipGameSave));
        bool found = false;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(zip)) { instruction.opcode = OpCodes.Call; instruction.operand = replacement; found = true; }
            yield return instruction;
        }
        if (!found) throw new InvalidOperationException("SaveGame no longer calls SaveSystem.Zip; CU Avatar Base needs an update.");
    }
}

[HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.LoadRun))]
static class LoadCharacterPatch
{
    static bool Prefix(bool ___startedLoading, out RegisteredCharacter? __state)
    {
        __state = null;
        if (___startedLoading || PlayerPrefs.GetInt("didbasiccourse") == 0) return true;
        if (!SaveSystem.HasSave()) return true;
        try
        {
            var save = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(Path.Combine(Application.persistentDataPath, "save.sv"))));
            __state = CharacterSave.Resolve(save);
            return true;
        }
        catch (InvalidOperationException e)
        {
            ConsoleScript.instance.Alert(e.Message);
            return false;
        }
        catch (IOException e)
        {
            ConsoleScript.instance.Alert("Could not read save: " + e.Message);
            return false;
        }
        catch (JsonException e)
        {
            ConsoleScript.instance.Alert("Could not read save: " + e.Message);
            return false;
        }
    }
    static void Postfix(RegisteredCharacter? __state)
    {
        // The original method checks the tutorial gate before it sets loadedRun.
        if (__state != null && SaveSystem.loadedRun) PreRunScript.characterSelected = __state.SelectionIndex;
    }
}
