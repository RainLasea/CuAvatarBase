using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CuAvatarBase.UI;
sealed class ButtonLabelState : MonoBehaviour
{
    Button button = null!;
    TMP_Text[] labels = null!;
    Color[] colors = null!;
    bool? lastInteractable;

    internal static ButtonLabelState Attach(Button button)
    {
        var state = button.gameObject.AddComponent<ButtonLabelState>();
        state.button = button;
        state.labels = button.GetComponentsInChildren<TMP_Text>(true);
        state.colors = new Color[state.labels.Length];
        for (int i = 0; i < state.labels.Length; i++) state.colors[i] = state.labels[i].color;
        state.Refresh();
        return state;
    }

    internal void Refresh()
    {
        bool interactable = button.IsInteractable();
        if (lastInteractable == interactable) return;
        lastInteractable = interactable;
        for (int i = 0; i < labels.Length; i++)
            labels[i].color = colors[i] * (interactable ? Color.white : button.colors.disabledColor);
    }

    void LateUpdate() => Refresh();
    void OnDestroy()
    {
        for (int i = 0; i < labels.Length; i++)
            if (labels[i]) labels[i].color = colors[i];
    }
}
