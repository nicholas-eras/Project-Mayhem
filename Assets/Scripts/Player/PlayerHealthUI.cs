using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class PlayerHealthUI : MonoBehaviour
{
    [Header("Componentes da UI")]
    [SerializeField] private Slider healthSlider;
    [SerializeField] private TextMeshProUGUI healthText;

    private HealthSystem targetHealthSystem;

    private void Awake()
    {
        if (healthSlider == null)
        {
            healthSlider = GetComponent<Slider>();
        }
        ApplyLayout();
    }

    // Canto superior esquerdo, sem a escala distorcida do prefab que esmagava o número
    private void ApplyLayout()
    {
        var rect = (RectTransform)transform;
        rect.localScale = Vector3.one;
        RuntimeUI.Place(rect, Vector2.up, new Vector2(8, -8), new Vector2(180, 24));

        // Trilho e preenchimento ocupam a altura toda, atrás do número
        foreach (RectTransform child in rect)
        {
            if (healthText != null && child == healthText.transform) continue;
            child.anchorMin = new Vector2(child.anchorMin.x, 0f);
            child.anchorMax = new Vector2(child.anchorMax.x, 1f);
            if (child.TryGetComponent(out Image track)) track.color = new Color(0.08f, 0.08f, 0.11f, 0.9f);
        }

        if (healthText == null) return;

        RectTransform textRect = healthText.rectTransform;
        textRect.localScale = Vector3.one;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(6, 1);
        textRect.offsetMax = new Vector2(-6, -1);
        RuntimeUI.FitText(healthText, 10, 16, TextAlignmentOptions.Center);
        healthText.fontStyle = FontStyles.Bold;
    }

    public void Setup(HealthSystem target)
    {
        targetHealthSystem = target;

        if (healthSlider != null)
        {
            // MODIFICADO: Usa a propriedade 'MaxHealth'
            healthSlider.maxValue = target.MaxHealth;
        }

        // A inscrição no evento está correta
        // (O 'UnityAction' funciona igual ao 'Action' para isso)
        target.OnHealthChanged += UpdateUI;

        // MODIFICADO: Usa as propriedades 'CurrentHealth' e 'MaxHealth'
        UpdateUI(target.CurrentHealth, target.MaxHealth);
    }

    // Esta função já é compatível e não precisa de mudança
    private void UpdateUI(float currentHealth, float maxHealth)
    {
        if (healthSlider != null)
        {
            // O máximo muda com upgrades: sem isso, 20/30 continuava com a barra cheia
            healthSlider.maxValue = maxHealth;
            healthSlider.value = currentHealth;

            if (healthSlider.fillRect != null && healthSlider.fillRect.TryGetComponent(out Image fill))
            {
                fill.color = RuntimeUI.HealthColor(currentHealth / maxHealth);
            }
        }

        if (healthText != null)
        {
            healthText.text = $"{Mathf.Ceil(currentHealth)} / {maxHealth}";
        }
    }

    private void OnDestroy()
    {
        if (targetHealthSystem != null)
        {
            targetHealthSystem.OnHealthChanged -= UpdateUI;
        }
    }
}