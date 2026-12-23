using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;

/// <summary>
/// Cria UI simples por código, para não precisar editar prefabs nem cenas.
/// </summary>
public static class RuntimeUI
{
    public static GameObject CreateCanvas(string name, int sortingOrder, Transform parent)
    {
        var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(parent, false);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(800, 600); // Mesma do Canvas.prefab
        scaler.matchWidthOrHeight = 0.5f;

        return go;
    }

    public static Button CreateButton(Transform parent, string label, Vector2 anchor, Vector2 position, Vector2 size, UnityAction onClick)
    {
        var go = new GameObject(label, typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = new Color(0.12f, 0.12f, 0.16f, 0.9f);
        Place(go.GetComponent<RectTransform>(), anchor, position, size);

        var button = go.GetComponent<Button>();
        button.onClick.AddListener(onClick);
        // Sem navegação: Espaço/Enter/WASD não acionam o botão que ficou selecionado
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        CreateText(go.transform, label, new Vector2(0.5f, 0.5f), Vector2.zero, size);
        return button;
    }

    public static Text CreateText(Transform parent, string content, Vector2 anchor, Vector2 position, Vector2 size)
    {
        var go = new GameObject("Text", typeof(Text));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), anchor, position, size);

        var text = go.GetComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        text.fontSize = 20;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.raycastTarget = false;
        text.text = content;
        return text;
    }

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
