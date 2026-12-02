using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CuAvatarBase.UI;
public sealed class CharacterScrollButton : Button { }

public sealed class CharacterStrip : ScrollRect
{
    internal CharacterCarousel Owner = null!;
    internal bool Dragging;
    public override void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        Dragging = true;
        base.OnBeginDrag(eventData);
    }
    public override void OnEndDrag(PointerEventData eventData)
    {
        base.OnEndDrag(eventData);
        if (eventData.button != PointerEventData.InputButton.Left) return;
        Dragging = false;
        Owner.FocusNearest();
    }
    public override void OnScroll(PointerEventData data)
    {
        float delta = Mathf.Abs(data.scrollDelta.x) > Mathf.Abs(data.scrollDelta.y) ? -data.scrollDelta.x : data.scrollDelta.y;
        if (delta != 0) Owner.Browse(delta > 0 ? -1 : 1);
    }
    protected override void OnDisable()
    {
        Dragging = false;
        base.OnDisable();
    }
}
