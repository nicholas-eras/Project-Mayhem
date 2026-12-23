using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class UpgradeCardUI : MonoBehaviour
{
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI descriptionText;
    [SerializeField] private TextMeshProUGUI costText;
    [SerializeField] private Button purchaseButton;

    // Mude de [private UpgradeData currentUpgrade;] para:
    private UpgradeData _currentUpgrade;

    // TORNA A INFORMAÇÃO ACESSÍVEL PARA LEITURA EXTERNA
    public UpgradeData CurrentUpgrade => _currentUpgrade;
    private UpgradeManager manager;

    public void Setup(UpgradeData upgrade, UpgradeManager upgradeManager, int dynamicCost)    {
        _currentUpgrade = upgrade;
        manager = upgradeManager; 

        // Fundo escuro para o texto branco e o custo amarelo
        if (TryGetComponent(out Image background)) background.color = new Color(0.08f, 0.08f, 0.11f, 1f);

        ApplyLayout();
        iconImage.sprite = upgrade.icon;
        iconImage.preserveAspect = true;
        nameText.text = upgrade.upgradeName;
        descriptionText.text = upgrade.description;
        
        // NOVO: Usa o custo dinâmico passado pelo manager
        costText.text = "Custo: " + dynamicCost.ToString(); 

        // Adiciona o listener ao botão
        purchaseButton.onClick.AddListener(OnPurchase);
    }

    // Altura fixa por elemento: sem isso o ícone espremia os textos uns sobre os outros
    private void ApplyLayout()
    {
        if (TryGetComponent(out VerticalLayoutGroup layout))
        {
            layout.padding = new RectOffset(8, 8, 6, 6);
            layout.spacing = 2f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
        }

        SetHeight(iconImage, 44);
        SetHeight(nameText, 20);
        SetHeight(descriptionText, 48);
        SetHeight(costText, 18);
        SetHeight(purchaseButton, 24);

        RuntimeUI.FitText(nameText, 11, 17, TextAlignmentOptions.Center);
        nameText.fontStyle = FontStyles.Bold;

        RuntimeUI.FitText(descriptionText, 9, 13, TextAlignmentOptions.Center);
        descriptionText.enableWordWrapping = true;
        descriptionText.color = new Color(0.85f, 0.88f, 0.95f);

        RuntimeUI.FitText(costText, 11, 15, TextAlignmentOptions.Center);
        costText.fontStyle = FontStyles.Bold;
        costText.color = new Color(1f, 0.9f, 0.35f);
    }

    private static void SetHeight(Component target, float height)
    {
        var element = target.GetComponent<LayoutElement>();
        if (element == null) element = target.gameObject.AddComponent<LayoutElement>();
        element.minHeight = element.preferredHeight = height;
    }

    // Custo em vermelho e botão apagado quando faltam moedas
    public void SetAffordable(bool canAfford)
    {
        costText.color = canAfford ? new Color(1f, 0.9f, 0.35f) : new Color(1f, 0.4f, 0.4f);
        RuntimeUI.SetAffordable(purchaseButton, canAfford);
    }

    private void OnPurchase()
    {
        manager.PurchaseUpgrade(_currentUpgrade, this); // <--- CORRIGE o erro de referência na linha 37    }
    }
    public void UpdateCostDisplay(int newCost)
    {
        costText.text = "Custo: " + newCost.ToString();
    }
}
