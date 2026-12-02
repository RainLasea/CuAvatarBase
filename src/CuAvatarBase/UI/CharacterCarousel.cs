using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CuAvatarBase.UI;
public sealed class CharacterCarousel : MonoBehaviour
{
    const float Spacing = 640;
    readonly List<Slot> slots = new();
    PreRunScript menu = null!;
    RectTransform originalParent = null!, viewport = null!, content = null!;
    CharacterStrip strip = null!;
    CharacterScrollButton previous = null!, next = null!;
    Button start = null!;
    ButtonLabelState startLabelState = null!;
    int focus;
    float velocity, lastWidth;
    bool lastUnlocked, originalStartInteractable;
    public int FocusedSelectionIndex => slots[focus].Index;
    public bool CanStart => IsUnlocked(FocusedSelectionIndex) && PreRunScript.characterSelected == FocusedSelectionIndex;

    sealed class Slot
    {
        internal int Index;
        internal Image Outer = null!, Inner = null!, Podium = null!;
        internal Vector2 OriginalPosition, OriginalAnchorMin, OriginalAnchorMax;
        internal int OriginalSibling;
        internal bool Custom;
        internal CanvasGroup Fade = null!;
        internal Button Button = null!;
        internal Button.ButtonClickedEvent OriginalClick = null!;
        internal bool OriginalInteractable;
    }

    internal static void Attach(PreRunScript menu)
    {
        if (menu.GetComponent<CharacterCarousel>()) return;
        var carousel = menu.gameObject.AddComponent<CharacterCarousel>();
        carousel.Initialize(menu);
    }

    void Initialize(PreRunScript source)
    {
        menu = source;
        originalParent = (RectTransform)menu.charImages[0].transform.parent;
        start = originalParent.parent.GetComponentsInChildren<Button>(true).First(b =>
            Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i => b.onClick.GetPersistentMethodName(i) == nameof(PreRunScript.StartRun)));
        originalStartInteractable = start.interactable;
        viewport = Area("CUAvatar.Viewport", originalParent);
        viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
        viewport.offsetMin = viewport.offsetMax = Vector2.zero;
        var hit = viewport.gameObject.AddComponent<Image>(); hit.color = Color.clear;
        content = Area("CUAvatar.Characters", viewport);
        content.anchorMin = Vector2.zero; content.anchorMax = new Vector2(0, 1); content.pivot = new Vector2(0, .5f);
        strip = viewport.gameObject.AddComponent<CharacterStrip>();
        strip.Owner = this; strip.content = content; strip.viewport = viewport;
        strip.horizontal = true; strip.vertical = false; strip.inertia = false;
        strip.movementType = ScrollRect.MovementType.Clamped;
        for (int i = 0; i < menu.charImages.Count; i++)
        {
            var rect = menu.charImages[i].rectTransform;
            var button = rect.GetComponent<Button>();
            slots.Add(new Slot { Index = i, Outer = menu.charImages[i], Inner = menu.charInnerImages[i], Podium = menu.charPodiums[i],
                OriginalPosition = rect.anchoredPosition, OriginalAnchorMin = rect.anchorMin, OriginalAnchorMax = rect.anchorMax,
                OriginalSibling = rect.GetSiblingIndex(), Fade = rect.gameObject.AddComponent<CanvasGroup>(), Button = button,
                OriginalClick = button.onClick, OriginalInteractable = button.interactable });
        }
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            int index = i;
            slot.Outer.transform.SetParent(content, false);
            slot.Button.interactable = true;
            slot.Button.onClick = new Button.ButtonClickedEvent();
            slot.Button.onClick.AddListener(() => BrowseTo(index));
        }
        previous = CreateArrow(-1); next = CreateArrow(1);
        startLabelState = ButtonLabelState.Attach(start);
        foreach (var character in CharacterRegistry.Characters) AddCharacter(character);
        CharacterRegistry.Registered += AddCharacter;
        Layout(); FocusSelection();
    }

    CharacterScrollButton CreateArrow(int direction)
    {
        // Clone the native start button so sprite, font, material and transition match this page.
        var clone = Instantiate(start.gameObject, originalParent, false);
        clone.name = direction < 0 ? "CUAvatar.Previous" : "CUAvatar.Next";
        foreach (var tooltip in clone.GetComponentsInChildren<UITooltip>(true)) DestroyImmediate(tooltip);
        foreach (var localizer in clone.GetComponentsInChildren<UILocalizer>(true)) DestroyImmediate(localizer);
        var native = clone.GetComponent<Button>();
        var target = native.targetGraphic; var colors = native.colors; var sprites = native.spriteState;
        var transition = native.transition; var animationTriggers = native.animationTriggers;
        DestroyImmediate(native);
        var arrow = clone.AddComponent<CharacterScrollButton>();
        arrow.targetGraphic = target; arrow.colors = colors; arrow.spriteState = sprites;
        arrow.transition = transition; arrow.animationTriggers = animationTriggers;
        arrow.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        arrow.onClick = new Button.ButtonClickedEvent();
        arrow.onClick.AddListener(() => Browse(direction));
        var rect = (RectTransform)clone.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.pivot = new Vector2(.5f, .5f); rect.sizeDelta = new Vector2(64, 80);
        rect.anchoredPosition = new Vector2(direction * Spacing * .5f, 0);
        var label = clone.GetComponentInChildren<TMP_Text>(true);
        label.text = direction < 0 ? "<" : ">";
        label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; label.raycastTarget = false;
        label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
        ButtonLabelState.Attach(arrow);
        return arrow;
    }

    void AddCharacter(RegisteredCharacter character)
    {
        int type = (int)character.Definition.BaseCharacter;
        var template = slots[type];
        var image = Instantiate(template.Outer, content, false);
        image.name = "CUAvatar.Character." + character.Id;
        // Locate the matching children by their original sibling positions before changing their sprites.
        var inner = image.transform.GetChild(template.Inner.transform.GetSiblingIndex()).GetComponent<Image>();
        var podium = image.transform.GetChild(template.Podium.transform.GetSiblingIndex()).GetComponent<Image>();
        foreach (var tooltip in image.GetComponentsInChildren<UITooltip>(true)) DestroyImmediate(tooltip);
        var button = image.GetComponent<Button>(); button.interactable = true;
        button.onClick = new Button.ButtonClickedEvent();
        int index = slots.Count;
        button.onClick.AddListener(() => BrowseTo(index));
        if (character.Definition.Portrait)
        {
            image.sprite = character.Definition.Outline ? character.Definition.Outline : character.Definition.Portrait;
            inner.sprite = character.Definition.Portrait;
            image.preserveAspect = inner.preserveAspect = true;
            inner.rectTransform.anchorMin = Vector2.zero; inner.rectTransform.anchorMax = Vector2.one;
            inner.rectTransform.offsetMin = inner.rectTransform.offsetMax = Vector2.zero;
        }
        slots.Add(new Slot { Index = character.SelectionIndex, Outer = image, Inner = inner, Podium = podium,
            OriginalPosition = template.OriginalPosition, Custom = true, Fade = image.GetComponent<CanvasGroup>(), Button = button });
        Layout();
        next.interactable = focus < slots.Count - 1;
    }

    static RectTransform Area(string name, Transform parent)
    {
        var area = new GameObject(name, typeof(RectTransform)); area.layer = parent.gameObject.layer;
        var rect = (RectTransform)area.transform; rect.SetParent(parent, false); return rect;
    }

    void Layout()
    {
        lastWidth = viewport.rect.width;
        content.sizeDelta = new Vector2(lastWidth + (slots.Count - 1) * Spacing, 0);
        for (int i = 0; i < slots.Count; i++)
        {
            var rect = slots[i].Outer.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0, 0);
            rect.anchoredPosition = new Vector2(lastWidth * .5f + i * Spacing, slots[i].OriginalPosition.y);
        }
    }

    public void Browse(int direction)
    {
        if (direction != 0) BrowseTo(focus + Math.Sign(direction));
    }

    void BrowseTo(int index)
    {
        if (!viewport.gameObject.activeInHierarchy || menu.contentWarning.activeSelf ||
            menu.tutorialWarning.activeSelf || ScrollableText.textExists || SettingsMenu.instance) return;
        int target = Mathf.Clamp(index, 0, slots.Count - 1);
        if (target == focus) return;
        Focus(target);
    }

    internal void FocusNearest() => BrowseTo(Mathf.RoundToInt(-content.anchoredPosition.x / Spacing));
    internal void FocusSelection()
    {
        int index = slots.FindIndex(s => s.Index == PreRunScript.characterSelected);
        if (index >= 0) Focus(index, false);
    }

    void Focus(int index, bool select = true)
    {
        focus = index; strip.StopMovement();
        lastUnlocked = IsUnlocked(FocusedSelectionIndex);
        if (select && lastUnlocked) menu.SelectCharacter(FocusedSelectionIndex);
        else if (select) PlayerCamera.PlayUISound("click");
        SetText(menu, FocusedSelectionIndex);
        previous.interactable = focus > 0; next.interactable = focus < slots.Count - 1;
        start.interactable = CanStart;
        startLabelState.Refresh();
    }

    internal static bool IsUnlocked(int index)
    {
        var c = CharacterRegistry.Find(index);
        return c != null ? c.IsUnlocked : index == 0 || index > 0 && index < 3 && PlayerPrefs.GetInt("wonchar" + (index - 1)) > 0;
    }

    internal static void SetText(PreRunScript menu, int index)
    {
        var c = CharacterRegistry.Find(index);
        var text = c?.Text ?? new CharacterText(Locale.GetOther($"char{index}name"), Locale.GetOther($"char{index}desc"), Locale.GetOther($"char{index}quirks"));
        menu.charSelectName.text = text.Name; menu.charSelectNotes.text = text.Description; menu.charSelectQuirks.text = text.Quirks;
        var stats = Skills.BaseSkills(index);
        menu.charSelectStats.text = $"[STR] {stats[0]}\n[RES] {stats[1]}\n[INT] {stats[2]}\n";
    }

    void LateUpdate()
    {
        if (!viewport || !viewport.gameObject.activeInHierarchy) return;
        if (Mathf.Abs(lastWidth - viewport.rect.width) > .1f) Layout();
        bool unlocked = IsUnlocked(FocusedSelectionIndex);
        if (unlocked != lastUnlocked) Focus(focus);
        if (!strip.Dragging)
        {
            float target = -focus * Spacing;
            float x = Plugin.AnimateSelection.Value ? Mathf.SmoothDamp(content.anchoredPosition.x, target, ref velocity, .16f, Mathf.Infinity, Time.unscaledDeltaTime) : target;
            if (Mathf.Abs(x - target) < .1f) x = target;
            content.anchoredPosition = new Vector2(x, 0);
        }
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            float center = content.anchoredPosition.x + i * Spacing;
            float edge = lastWidth * .5f - slot.Outer.rectTransform.rect.width * .5f - 12;
            // Fade the complete portrait before it reaches the screen edge; no hard crop.
            slot.Fade.alpha = Mathf.Clamp01((edge - Mathf.Abs(center)) / 120);
            slot.Fade.blocksRaycasts = slot.Fade.alpha > .01f;
        }
        foreach (var slot in slots.Where(s => s.Custom))
        {
            bool available = IsUnlocked(slot.Index), selected = slot.Index == PreRunScript.characterSelected;
            slot.Outer.color = Color.Lerp(slot.Outer.color, available ? (selected ? Color.white : Color.gray) : new Color(.3f, .3f, .3f), Time.unscaledDeltaTime * 5);
            slot.Inner.color = Color.Lerp(slot.Inner.color, available ? (selected ? Color.white : new Color(.3f, .3f, .3f)) : Color.black, Time.unscaledDeltaTime * 5);
            slot.Podium.color = Color.Lerp(slot.Podium.color, new Color(1, 1, 1, available && selected ? Mathf.PingPong(Time.unscaledTime * .5f, .5f) : 0), Time.unscaledDeltaTime * 5);
        }
    }

    void OnDestroy()
    {
        CharacterRegistry.Registered -= AddCharacter;
        if (!originalParent) return;
        foreach (var slot in slots.Where(s => !s.Custom).OrderBy(s => s.OriginalSibling))
        {
            if (!slot.Outer) continue;
            var rect = slot.Outer.rectTransform;
            rect.SetParent(originalParent, false); rect.SetSiblingIndex(slot.OriginalSibling);
            rect.anchorMin = slot.OriginalAnchorMin; rect.anchorMax = slot.OriginalAnchorMax; rect.anchoredPosition = slot.OriginalPosition;
            slot.Button.onClick = slot.OriginalClick;
            slot.Button.interactable = slot.OriginalInteractable;
            Destroy(slot.Fade);
        }
        if (start) start.interactable = originalStartInteractable;
        if (startLabelState) DestroyImmediate(startLabelState);
        if (previous) Destroy(previous.gameObject);
        if (next) Destroy(next.gameObject);
        if (viewport) Destroy(viewport.gameObject);
    }
}
