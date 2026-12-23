using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using TMPro;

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
        scaler.referenceResolution = new Vector2(800, 600); // Mesma do Canvas.prefab
        AdaptCanvas(scaler);

        return go;
    }

    /// <summary>
    /// Escala por largura e altura (16:9 e 20:9) e respeita a área segura do aparelho.
    /// </summary>
    public static void AdaptCanvas(CanvasScaler scaler)
    {
        if (scaler == null) return;
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        if (!scaler.TryGetComponent(out SafeAreaFitter _)) scaler.gameObject.AddComponent<SafeAreaFitter>();
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    // O jogo é desenhado deitado; e um Host que apaga a tela derruba a partida
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void SetupMobileScreen()
    {
        Screen.autorotateToPortrait = false;
        Screen.autorotateToPortraitUpsideDown = false;
        Screen.autorotateToLandscapeLeft = true;
        Screen.autorotateToLandscapeRight = true;
        Screen.orientation = ScreenOrientation.AutoRotation;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
    }
#endif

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

        CreateText(go.transform, label, new Vector2(0.5f, 0.5f), Vector2.zero, size - new Vector2(12, 8)); // Padding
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
        // Encolhe em vez de cortar, e o contorno mantém a leitura sobre o cenário
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 12;
        text.resizeTextMaxSize = text.fontSize;
        go.AddComponent<Outline>().effectColor = Color.black;
        return text;
    }

    public static InputField CreateInputField(Transform parent, string placeholder, Vector2 anchor, Vector2 position, Vector2 size)
    {
        var go = new GameObject(placeholder, typeof(Image), typeof(InputField));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = new Color(0.12f, 0.12f, 0.16f, 0.95f);
        Place(go.GetComponent<RectTransform>(), anchor, position, size);

        var center = new Vector2(0.5f, 0.5f);
        Text value = CreateText(go.transform, "", center, Vector2.zero, size - new Vector2(12, 8));
        value.resizeTextForBestFit = false; // O InputField calcula o cursor pelo tamanho fixo
        value.supportRichText = false;

        var field = go.GetComponent<InputField>();
        field.textComponent = value;
        field.characterLimit = 15; // Um IPv4
        return field;
    }

    private static Material readableMaterial;

    /// <summary>
    /// Cópia do material da fonte com contorno preto, para textos da loja e do HUD.
    /// </summary>
    public static void MakeReadable(TMP_Text text)
    {
        if (readableMaterial == null)
        {
            readableMaterial = new Material(text.font.material);
            readableMaterial.EnableKeyword(ShaderUtilities.Keyword_Outline); // Exigido pelo shader mobile
            readableMaterial.SetColor(ShaderUtilities.ID_FaceColor, Color.white);
            readableMaterial.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
            readableMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.15f);
            readableMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, 0.15f); // Engrossa a letra por dentro do contorno
        }
        text.fontSharedMaterial = readableMaterial;
    }

    /// <summary>
    /// Ajusta um TMP para uma linha que encolhe até caber, com reticências no limite.
    /// </summary>
    public static void FitText(TMP_Text text, float minSize, float maxSize, TextAlignmentOptions alignment)
    {
        text.enableAutoSizing = true;
        text.fontSizeMin = minSize;
        text.fontSizeMax = maxSize;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.alignment = alignment;
        text.color = Color.white;
        text.raycastTarget = false;
        MakeReadable(text);
    }

    /// <summary>
    /// Verde acima de 60% da vida, amarelo acima de 30%, vermelho abaixo.
    /// </summary>
    public static Color HealthColor(float fraction)
    {
        if (fraction > 0.6f) return new Color(0.2f, 0.75f, 0.2f);
        if (fraction > 0.3f) return new Color(0.85f, 0.65f, 0.1f);
        return new Color(0.85f, 0.2f, 0.2f);
    }

    /// <summary>
    /// Barra com texto no topo central. O preenchimento é ajustado com SetBar.
    /// </summary>
    public static RectTransform CreateBar(Transform parent, Vector2 size, Color fillColor, out Image fill, out Text label)
    {
        var bar = new GameObject("Bar", typeof(Image)).GetComponent<RectTransform>();
        bar.SetParent(parent, false);
        Place(bar, new Vector2(0.5f, 1f), Vector2.zero, size);

        var track = bar.GetComponent<Image>();
        track.color = new Color(0.08f, 0.08f, 0.11f, 0.9f);
        track.raycastTarget = false;

        fill = new GameObject("Fill", typeof(Image)).GetComponent<Image>();
        fill.transform.SetParent(bar, false);
        fill.color = fillColor;
        fill.raycastTarget = false;
        fill.rectTransform.anchorMin = Vector2.zero;
        fill.rectTransform.offsetMin = fill.rectTransform.offsetMax = Vector2.zero;
        SetBar(fill, 1f);

        label = CreateText(bar, "", new Vector2(0.5f, 0.5f), Vector2.zero, size);
        label.fontSize = label.resizeTextMaxSize = 13;
        label.resizeTextMinSize = 9;
        label.fontStyle = FontStyle.Bold;
        return bar;
    }

    public static void SetBar(Image fill, float fraction)
    {
        fill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
    }

    /// <summary>
    /// Desativa o botão sem deixá-lo translúcido, para o texto continuar legível.
    /// </summary>
    public static void SetAffordable(Button button, bool canAfford)
    {
        ColorBlock colors = button.colors;
        colors.disabledColor = new Color(0.7f, 0.7f, 0.7f, 1f);
        button.colors = colors;
        button.interactable = canAfford;
    }

    /// <summary>
    /// Posiciona com âncora e pivô no mesmo ponto.
    /// </summary>
    public static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
