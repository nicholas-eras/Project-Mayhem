using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Mantém a UI de um Canvas dentro da área segura (notch e bordas arredondadas) sem mover nada
/// de lugar na hierarquia: reposiciona as âncoras. Fundos de tela cheia continuam cobrindo tudo.
/// Em telas sem recorte (PC) não faz nada.
/// </summary>
public class SafeAreaFitter : MonoBehaviour
{
    private struct Anchors
    {
        public Vector2 baseMin, baseMax, appliedMin, appliedMax;
    }

    private readonly Dictionary<RectTransform, Anchors> fitted = new Dictionary<RectTransform, Anchors>();
    private Vector2 safeMin;
    private Vector2 safeSize;

    private void LateUpdate() // Depois de quem posiciona a UI no Update
    {
        if (Screen.width <= 0 || Screen.height <= 0) return;

        Rect area = Screen.safeArea;
        safeMin = new Vector2(area.x / Screen.width, area.y / Screen.height);
        safeSize = new Vector2(area.width / Screen.width, area.height / Screen.height);
        if (fitted.Count == 0 && safeMin == Vector2.zero && safeSize == Vector2.one) return;

        Fit(transform);
    }

    private void Fit(Transform parent)
    {
        foreach (Transform child in parent)
        {
            var rect = child as RectTransform;
            if (rect == null || child.GetComponent<FollowTargetUI>() != null) continue; // Segue o mundo

            // Se outro script mudou as âncoras, elas passam a ser a nova base
            if (!fitted.TryGetValue(rect, out Anchors a) || rect.anchorMin != a.appliedMin || rect.anchorMax != a.appliedMax)
            {
                a.baseMin = rect.anchorMin;
                a.baseMax = rect.anchorMax;
            }

            if (a.baseMin == Vector2.zero && a.baseMax == Vector2.one)
            {
                // Fundo ou painel de tela cheia: ajusta o conteúdo (o que um layout posiciona fica)
                if (child.GetComponent<LayoutGroup>() == null) Fit(child);
                continue;
            }

            rect.anchorMin = a.appliedMin = safeMin + Vector2.Scale(a.baseMin, safeSize);
            rect.anchorMax = a.appliedMax = safeMin + Vector2.Scale(a.baseMax, safeSize);
            fitted[rect] = a;
        }
    }
}
