using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuAvatarBase;

/// <summary>A character registration. SelectionIndex is session-local; persist Id instead.</summary>
public sealed class RegisteredCharacter
{
    public CharacterDefinition Definition { get; }
    public string Id => Definition.Id;
    public int SelectionIndex { get; }
    /// <summary>The absolute JSON source path, or null for characters registered directly by code.</summary>
    public string? SourceFile { get; internal set; }
    public bool IsUnlocked => Definition.IsUnlocked?.Invoke() ?? true;
    public CharacterText AuthoredText => Definition.TextProvider?.Invoke() ?? Definition.Text;
    public CharacterText Text
    {
        get
        {
            var text = AuthoredText;
            return new CharacterText(text.Name, text.Description, CharacterQuirks.Compose(this, text.Quirks));
        }
    }
    /// <summary>Resolve a key from the character's translation table, using the same locale fallback as its name.</summary>
    public string Translate(string key, string? fallback = null)
    {
        string value = Definition.TranslateText?.Invoke(key) ?? key;
        return value == key ? fallback ?? key : value;
    }
    internal RegisteredCharacter(CharacterDefinition definition, int index)
    { Definition = definition; SelectionIndex = index; }
}

/// <summary>Character registration and identity APIs. Call from Unity's main thread.</summary>
public static class CharacterRegistry
{
    readonly static List<RegisteredCharacter> registrations = new();
    readonly static Dictionary<string, RegisteredCharacter> byId = new(StringComparer.Ordinal);
    readonly static Dictionary<int, RegisteredCharacter> byIndex = new();
    readonly static ReadOnlyCollection<RegisteredCharacter> view = registrations.AsReadOnly();
    public static IReadOnlyList<RegisteredCharacter> Characters => view;
    public static event Action<RegisteredCharacter>? Registered;
    public static RegisteredCharacter? Selected => Find(PreRunScript.characterSelected);

    public static RegisteredCharacter Register(CharacterDefinition definition)
    {
        if (definition == null) throw new ArgumentNullException(nameof(definition));
        if (byId.ContainsKey(definition.Id)) throw new ArgumentException("Character already registered: " + definition.Id, nameof(definition));
        var character = new RegisteredCharacter(definition, 1000 + registrations.Count);
        registrations.Add(character); byId.Add(character.Id, character); byIndex.Add(character.SelectionIndex, character);
        Registered?.Invoke(character);
        return character;
    }

    public static bool TryGet(string id, out RegisteredCharacter character) => byId.TryGetValue(id, out character);
    internal static RegisteredCharacter? Find(int index) => byIndex.TryGetValue(index, out var c) ? c : null;

    /// <summary>Returns a spawned body's custom identity, or null for an original character.</summary>
    public static RegisteredCharacter? ForBody(Body body)
    {
        if (!body) throw new ArgumentNullException(nameof(body));
        return body.GetComponent<CharacterIdentity>()?.Character;
    }

    /// <summary>Selects an unlocked registration while the main menu exists.</summary>
    public static bool Select(string id)
    {
        if (!TryGet(id, out var c) || !c.IsUnlocked || !PreRunScript.instance) return false;
        PreRunScript.instance.SelectCharacter(c.SelectionIndex);
        return true;
    }

    public static GameObject GetVanillaPrefab(VanillaCharacter character)
    {
        if (character < VanillaCharacter.Experiment || character > VanillaCharacter.Dune)
            throw new ArgumentOutOfRangeException(nameof(character));
        return Resources.Load<GameObject>("Special/Characters/" + character);
    }
}

/// <summary>Attached to custom bodies without changing the original Body.charType.</summary>
public sealed class CharacterIdentity : MonoBehaviour
{
    public RegisteredCharacter Character { get; internal set; } = null!;
    public string Id => Character.Id;
    public Body Body { get; private set; } = null!;
    public FeatureSet Features => Character.Definition.Features;
    public CharacterEnvironment Environment => CharacterEnvironment.Read(Body);
    public bool LoadedFromSave { get; private set; }
    public bool IsReady { get; private set; }
    public static event Action<CharacterIdentity>? Spawned;
    /// <summary>Runs once after Body.Start, save restoration and world generation. Saved state is available here.</summary>
    public static event Action<CharacterIdentity>? Ready;
    /// <summary>Runs after built-in rules, in game seconds; suspended during generation, cutscenes, pause and death.</summary>
    public static event Action<CharacterIdentity, float>? Updated;
    readonly Dictionary<Type, object> state = new();
    internal JObject SavedData = new();
    bool[] activeEffects = Array.Empty<bool>();

    /// <summary>One temporary state object per type and body. It is not serialized.</summary>
    public T GetState<T>() where T : class, new()
    {
        if (!state.TryGetValue(typeof(T), out var value)) state.Add(typeof(T), value = new T());
        return (T)value;
    }
    public bool TryGetSaved<T>(string key, out T value)
    {
        CheckDataKey(key);
        if (SavedData.TryGetValue(key, out var token)) { value = token.ToObject<T>()!; return true; }
        value = default!; return false;
    }
    public void SetSaved<T>(string key, T value)
    {
        CheckDataKey(key);
        SavedData[key] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
    }
    public bool RemoveSaved(string key) { CheckDataKey(key); return SavedData.Remove(key); }
    static void CheckDataKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key != key.Trim() || key.IndexOf(':') <= 0 || key.EndsWith(":"))
            throw new ArgumentException("Use a namespaced save key, for example my.mod:cooldown.", nameof(key));
    }
    internal void Initialize(Body body, RegisteredCharacter character)
    {
        Body = body; Character = character; LoadedFromSave = SaveSystem.loadedRun;
        if (CharacterFeatures.Fur.TryGet(Features, out bool fur)) body.hasFur = fur;
        if (CharacterFeatures.Gills.TryGet(Features, out bool gills)) body.hasGills = gills;
        if (CharacterFeatures.Sweating.TryGet(Features, out bool sweating)) body.canSweat = sweating;
        if (CharacterFeatures.StatusEffects.TryGet(Features, out var effects)) activeEffects = new bool[effects.Count];
        character.Definition.OnSpawn?.Invoke(body);
        Spawned?.Invoke(this);
    }
    IEnumerator Start()
    {
        // WorldGeneration.Start restores saves; let scene Start callbacks finish before announcing readiness.
        yield return null;
        while (!Body.bodyAffect || WorldGeneration.world.generatingWorld) yield return null;
        IsReady = true;
        Ready?.Invoke(this);
    }
    internal bool EffectsActive => IsReady && Body.alive && !WorldGeneration.world.generatingWorld && !WorldGeneration.world.cutsceneActive;
    public float GetMultiplier(CharacterModifier modifier)
    {
        float result = CharacterFeatures.ForModifier(modifier).TryGet(Features, out float configured) ? configured : 1;
        if (EffectsActive && CharacterFeatures.StatusEffects.TryGet(Features, out var effects))
            foreach (var effect in effects) if (effect.Matches(Body))
                result *= effect.GetMultiplier(modifier);
        return result;
    }
    void LateUpdate()
    {
        if (!EffectsActive || Time.timeScale <= 0 || Time.deltaTime <= 0) return;
        if (CharacterFeatures.StatusEffects.TryGet(Features, out var effects))
        {
            for (int i = 0; i < effects.Count; i++) activeEffects[i] = effects[i].Matches(Body);
            for (int i = 0; i < effects.Count; i++) if (activeEffects[i])
                foreach (var rate in effects[i].Rates) StatusEffect.Apply(Body, rate.Key, rate.Value * Time.deltaTime);
        }
        Updated?.Invoke(this, Time.deltaTime);
    }
}
