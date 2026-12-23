// PlayerHUDUI.cs
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System.Collections.Generic;

public class PlayerHUDUI : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private Slider healthBar;
    [SerializeField] private TextMeshProUGUI coinCounterText;
    [SerializeField] private TextMeshProUGUI waveCounterText;
    [SerializeField] private TextMeshProUGUI healthText;

    [Header("Player References")]
    [SerializeField] private HealthSystem playerHealth;
    private PlayerWallet playerWallet; // <--- Referência de instância

    // This will hold the specific instance of WaveManager for this scene.
    private WaveManager currentWaveManager;

    private CanvasGroup healthGroup;
    private bool shopLayout;
    private RectTransform coinPlate;
    private int coinPlateIndex;

    private class BossBar
    {
        public Object owner;
        public string name;
        public System.Func<float> current;
        public System.Func<float> max;
        public RectTransform rect;
        public Image fill;
        public Text label;
    }

    private static readonly List<BossBar> bosses = new List<BossBar>();

    public const string WallBossName = "Wall of Flesh";

    /// <summary>Chefe na tela, para o Host repassar aos clientes.</summary>
    public struct BossState
    {
        public string name;
        public float current;
        public float max;
    }

    public static void CopyBosses(List<BossState> into)
    {
        into.Clear();
        foreach (BossBar boss in bosses)
        {
            if (boss.owner == null || boss.current() <= 0f) continue;
            into.Add(new BossState { name = boss.name, current = boss.current(), max = boss.max() });
        }
    }

    private RectTransform progressBar;
    private Image progressFill;
    private Text progressLabel;
    private float nextProgressUpdate;

    /// <summary>
    /// Mostra uma barra no topo enquanto o dono existir e tiver vida.
    /// </summary>
    public static void TrackBoss(Object owner, string name, System.Func<float> current, System.Func<float> max)
    {
        bosses.Add(new BossBar { owner = owner, name = name, current = current, max = max });
    }

    void Start()
    {
        if (healthText != null)
        {
            PlayerHealthUI healthUI = healthText.GetComponentInParent<PlayerHealthUI>();
            if (healthUI != null) healthGroup = healthUI.gameObject.AddComponent<CanvasGroup>();
        }

        if (waveCounterText != null)
        {
            RuntimeUI.AdaptCanvas(waveCounterText.canvas.rootCanvas.GetComponent<CanvasScaler>());
            RuntimeUI.FitText(waveCounterText, 16, 40, TextAlignmentOptions.Center);
            PlaceWaveCounter(false);

            progressBar = RuntimeUI.CreateBar(HudRoot, new Vector2(220, 18), new Color(0.2f, 0.45f, 0.85f),
                out progressFill, out progressLabel);
            PlaceInHud(progressBar, -30);
            progressBar.gameObject.SetActive(false);
        }

        if (coinCounterText != null)
        {
            RuntimeUI.FitText(coinCounterText, 12, 20, TextAlignmentOptions.Center);
            coinCounterText.color = new Color(1f, 0.9f, 0.35f);
            CreateCoinPlate();
            PlaceCoinCounter();
        }
    }

    void Update()
    {
        UpdateShopLayout();
        UpdateWaveProgress();
        UpdateBossBars();
    }

    private Transform HudRoot => waveCounterText.transform.parent;

    // Mesma camada do contador de onda: a loja e o fim de jogo desenham por cima
    private void PlaceInHud(RectTransform rect, float y)
    {
        rect.anchoredPosition = new Vector2(0, y);
        rect.SetSiblingIndex(waveCounterText.transform.GetSiblingIndex() + 1);
    }

    private void UpdateWaveProgress()
    {
        if (progressBar == null || Time.unscaledTime < nextProgressUpdate) return;
        nextProgressUpdate = Time.unscaledTime + 0.2f;

        int remaining = -1;
        int total = 0;
        float elapsed = 0f;
        bool show = false;
        if (!shopLayout && LanSync.IsRemoteClient)
        {
            show = LanSync.Instance != null && LanSync.Instance.TryGetWaveProgress(out remaining, out total, out elapsed);
        }
        else if (!shopLayout && currentWaveManager != null)
        {
            show = currentWaveManager.TryGetWaveProgress(out remaining, out total, out elapsed);
        }

        progressBar.gameObject.SetActive(show);
        if (!show) return;

        if (remaining >= 0 && total > 0)
        {
            progressLabel.text = $"Inimigos restantes: {remaining}";
            RuntimeUI.SetBar(progressFill, 1f - (float)remaining / total);
        }
        else // Chefe com lacaios infinitos ou em partes: sem contagem confiável
        {
            progressLabel.text = $"Derrote o chefe - {(int)elapsed / 60}:{(int)elapsed % 60:00}";
            RuntimeUI.SetBar(progressFill, 0f);
        }
    }

    private void UpdateBossBars()
    {
        if (waveCounterText == null) return;

        int row = 0;
        for (int i = 0; i < bosses.Count; i++)
        {
            BossBar boss = bosses[i];

            if (boss.owner == null || boss.current() <= 0f)
            {
                if (boss.rect != null) Destroy(boss.rect.gameObject);
                bosses.RemoveAt(i--);
                continue;
            }

            if (boss.rect == null)
            {
                boss.rect = RuntimeUI.CreateBar(HudRoot, new Vector2(360, 20), new Color(0.75f, 0.12f, 0.12f),
                    out boss.fill, out boss.label);
                PlaceInHud(boss.rect, 0);
            }

            boss.rect.gameObject.SetActive(!shopLayout);
            boss.rect.anchoredPosition = new Vector2(0, -52 - 24 * row++);
            boss.label.text = $"{boss.name}  {Mathf.CeilToInt(boss.current())} / {Mathf.CeilToInt(boss.max())}";
            RuntimeUI.SetBar(boss.fill, boss.current() / boss.max());
        }
    }

    private void UpdateShopLayout()
    {
        if (shopLayout == UpgradeManager.IsShopOpen) return;
        shopLayout = UpgradeManager.IsShopOpen;
        nextProgressUpdate = 0f;

        // Na loja o topo é dos quadros dos jogadores: HP e onda somem, moedas descem
        if (healthGroup != null) healthGroup.alpha = shopLayout ? 0f : 1f;
        if (waveCounterText != null) waveCounterText.enabled = !shopLayout;
        if (coinPlate != null) PlaceCoinCounter();
    }

    // Placa escura própria, para as moedas não se misturarem com o cenário
    private void CreateCoinPlate()
    {
        RectTransform textRect = coinCounterText.rectTransform;
        coinPlate = new GameObject("CoinPlate", typeof(Image)).GetComponent<RectTransform>();
        coinPlate.SetParent(textRect.parent, false);
        coinPlate.SetSiblingIndex(textRect.GetSiblingIndex());
        coinPlateIndex = coinPlate.GetSiblingIndex();

        Image image = coinPlate.GetComponent<Image>();
        image.color = new Color(0.08f, 0.08f, 0.11f, 0.95f);
        image.raycastTarget = false; // Não bloqueia o joystick

        textRect.SetParent(coinPlate, false);
        textRect.localScale = Vector3.one;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(8, 2);
        textRect.offsetMax = new Vector2(-8, -2);
    }

    private void PlaceCoinCounter()
    {
        Vector2 anchor = shopLayout ? Vector2.zero : Vector2.up;
        Vector2 position = shopLayout ? new Vector2(8, 8) : new Vector2(8, -40);
        RuntimeUI.Place(coinPlate, anchor, position, new Vector2(160, 32));

        // Na loja fica por cima do fundo escurecido
        if (shopLayout) coinPlate.SetAsLastSibling();
        else coinPlate.SetSiblingIndex(coinPlateIndex);
    }

    // Grande ao anunciar a onda; depois vira um contador discreto no topo
    private void PlaceWaveCounter(bool announcing)
    {
        var top = new Vector2(0.5f, 1f);
        // O anúncio fica abaixo da área das barras de chefe (até 4)
        RuntimeUI.Place(waveCounterText.rectTransform, top,
            new Vector2(0, announcing ? -150 : -4), new Vector2(360, announcing ? 56 : 24));
        waveCounterText.fontSizeMax = announcing ? 40 : 22;
    }

    private IEnumerator AnnounceWave()
    {
        PlaceWaveCounter(true);
        yield return new WaitForSeconds(2f);
        PlaceWaveCounter(false);
    }

    public void Initialize(WaveManager waveManager)
    {
        this.currentWaveManager = waveManager;
        if (this.currentWaveManager != null)
        {
            this.currentWaveManager.OnNewWaveStarted += UpdateWaveCounter;
        }
    }

    // NOVO MÉTODO PARA O AgentManager CHAMAR
    public void ConnectWallet(PlayerWallet wallet)
    {
        // Limpeza: Desinscreve-se da carteira antiga, se houver
        if (playerWallet != null)
        {
            playerWallet.OnMoneyChanged -= UpdateCoinCounter;
        }

        // Assina a nova carteira
        this.playerWallet = wallet;
        if (this.playerWallet != null)
        {
            this.playerWallet.OnMoneyChanged += UpdateCoinCounter;

            // Atualiza o contador imediatamente
            UpdateCoinCounter(this.playerWallet.CurrentMoney);
        }
    }

    
    void OnDestroy() // Usa OnDestroy para garantir a limpeza
    {
        bosses.Clear(); // A lista é estática e não pode passar para a próxima cena

        if (this.currentWaveManager != null)
        {
            this.currentWaveManager.OnNewWaveStarted -= UpdateWaveCounter;
        }
        if (playerHealth != null)
        {
            playerHealth.OnHealthChanged -= UpdateHealthBar;
        }
        // --- LIMPA A INSCRIÇÃO DA CARTEIRA ---
        if (playerWallet != null)
        {
            playerWallet.OnMoneyChanged -= UpdateCoinCounter;
        }
        // --- FIM DA LIMPEZA ---
    }    

    public void UpdateWaveCounter(string waveName)
    {
        if (waveCounterText != null)
        {
            // Os mapas nomeiam as ondas só com o número
            waveCounterText.text = int.TryParse(waveName, out _) ? $"Onda {waveName}" : waveName;
            StopAllCoroutines();
            StartCoroutine(AnnounceWave());
        }
    }

    // Conecta a vida (você pode mover a lógica de vida para um método de conexão também)
    public void ConnectHealth(HealthSystem health)
    {
        if (playerHealth != null)
        {
             playerHealth.OnHealthChanged -= UpdateHealthBar;
        }
        this.playerHealth = health;
        if (this.playerHealth != null)
        {
             this.playerHealth.OnHealthChanged += UpdateHealthBar;
        }
    }

    // --- No other changes are needed below this line ---

    private void UpdateHealthBar(float currentHealth, float maxHealth)
    {
        if (healthBar != null)
        {
            healthBar.value = currentHealth / maxHealth;
        }
        if (healthText != null)
        {
            healthText.text = Mathf.Ceil(currentHealth).ToString() + " / " + Mathf.Ceil(maxHealth).ToString();
        }
    }

    private void UpdateCoinCounter(int newTotal)
    {
        if (coinCounterText != null)
        {
            coinCounterText.text = "Moedas: " + newTotal.ToString();
        }
    }
}