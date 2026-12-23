using UnityEngine;
using UnityEngine.Events;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;

public class HealthSystem : MonoBehaviour
{
    [Header("Stats")]
    [SerializeField] private float maxHealth = 100f;
    private float currentHealth;
    public float CurrentHealth { get { return currentHealth; } }
    
    public float MaxHealth { get { return maxHealth; } set { maxHealth = value; } }

    [Header("Regeneração (Apenas Player)")]
    [SerializeField] private bool canRegen = false;
    public float regenRate = 1f;
    public float regenInterval = 1f;

    [Header("Audio")]
    [SerializeField] private string takeDamageSoundName;
    [SerializeField] private string deathSoundName;

    [Header("Cooldown de Dano por Fonte")]
    [Tooltip("Por quanto tempo uma fonte de dano não pode causar dano novamente. Este é o tempo de invulnerabilidade do Player.")]
    [SerializeField] public float damageCooldown = 1f;

    private List<GameObject> sourcesOnCooldown = new List<GameObject>();

    public UnityAction<float, float> OnHealthChanged;
    public UnityEvent OnDeath;

    private bool isPlayer = false;
    private PlayerStatusEffects playerStatusEffects; 

    [Header("Configuração de Boss")]
    [Tooltip("Se for True, a vida será vinculada ao BossHealthLinker.")]
    [SerializeField] private bool isGreaterBossPart = false;
    private BossHealthLinker healthLinker;
    [HideInInspector] public bool IsBotAgent = false; // Flag que sobrevive à desativação

    // --- NOVO: Variáveis para a lógica de morte do Jogador ---
    private bool isDead = false; // Flag para prevenir morte dupla
    private WaveManager waveManager; // Referência para saber se é wave de boss
    private Coroutine regenCoroutine;

    void Awake()
    {
        playerStatusEffects = GetComponent<PlayerStatusEffects>();

        if (!isGreaterBossPart)
        {
            currentHealth = MaxHealth;
        }
        else
        {
            healthLinker = FindObjectOfType<BossHealthLinker>();
            if (healthLinker == null)
            {
                Debug.LogError("Greater Boss Part precisa de um BossHealthLinker na cena!");
            }
            currentHealth = 100000f;
        }
    }
    
    void Start()
    {
        if (gameObject.CompareTag("Player"))
        {
            isPlayer = true;
            canRegen = true;
            
            // --- NOVO: Encontra o WaveManager ---
            waveManager = FindObjectOfType<WaveManager>();
            if (waveManager == null)
            {
                Debug.LogWarning("HealthSystem do Player não encontrou o WaveManager!");
            }
        }
        
        if (isGreaterBossPart && healthLinker != null)
        {
            maxHealth = healthLinker.initialTotalHealth; 
            currentHealth = healthLinker.CurrentHealth;
            healthLinker.OnBossHealthChanged += UpdateLocalHealthFromLinker;
        }

        OnHealthChanged?.Invoke(currentHealth, MaxHealth);

        StartRegen();
            
        if (UpgradeManager.Instance != null)
        {
            UpgradeManager.Instance.OnShopClosed += FullHealthRegen;
        }
        
        EnemyController controller = GetComponent<EnemyController>();
        if (controller != null && controller.isBoss)
        {
            SetupBossHealthBar();
        }
    }

    private void UpdateLocalHealthFromLinker(float newCurrentHealth, float newMaxHealth)
    {
        currentHealth = newCurrentHealth;
        OnHealthChanged?.Invoke(currentHealth, maxHealth); 

        // --- MUDANÇA: Adiciona checagem de isDead ---
        if (currentHealth <= 0 && !isDead)
        {
            Die();
        }
    }

    // Morrer desativa o objeto e interrompe as corrotinas; religa a regeneração no revive.
    private void OnEnable()
    {
        StartRegen();
    }

    private void OnDisable()
    {
        // Desabilitar só o componente não para a corrotina, então paramos aqui.
        if (regenCoroutine != null)
        {
            StopCoroutine(regenCoroutine);
            regenCoroutine = null;
        }
    }

    private void StartRegen()
    {
        // No cliente a vida vem do Host
        if (canRegen && regenCoroutine == null && !LanSync.IsRemoteClient)
        {
            regenCoroutine = StartCoroutine(RegenRoutine());
        }
    }

    private void OnDestroy()
    {
        // Todo HealthSystem se inscreve no Start, então todos precisam se desinscrever.
        if (UpgradeManager.Instance != null)
        {
            UpgradeManager.Instance.OnShopClosed -= FullHealthRegen;
        }
        
        if (isGreaterBossPart && healthLinker != null)
        {
            healthLinker.OnBossHealthChanged -= UpdateLocalHealthFromLinker;
        }
    }

    private IEnumerator RegenRoutine()
    {
        while (true)
        {
            yield return new WaitForSeconds(regenInterval);

            if (currentHealth < MaxHealth)
            {
                float before = currentHealth;
                currentHealth += regenRate;
                currentHealth = Mathf.Clamp(currentHealth, 0, MaxHealth);
                MatchStats.Healed(this, currentHealth - before);
                OnHealthChanged?.Invoke(currentHealth, MaxHealth);
            }
        }
    }
    
    public void FullHealthRegen()
    {
        currentHealth = MaxHealth;
        OnHealthChanged?.Invoke(currentHealth, MaxHealth);
        if (playerStatusEffects != null)
        {
            playerStatusEffects.CureAllStatusEffects();
        }
    }
    
    public void Heal(int amount)
    {
        Heal((float)amount); // Reutiliza a outra função Heal
    }

    private void SetupBossHealthBar()
    {
        // A vida não é sincronizada: no cliente a barra ficaria parada em 100%
        NetworkManager network = NetworkManager.Singleton;
        if (network != null && network.IsListening && !network.IsServer) return;

        PlayerHUDUI.TrackBoss(this, name.Replace("(Clone)", ""), () => currentHealth, () => MaxHealth);
    }

    public void TakeDamage(DamageInfo info, GameObject damageSource = null)
    {
        // 1. CHECAGEM DE COOLDOWN/INVULNERABILIDADE (i-frames)
        bool hasDamageSource = damageSource != null;
        bool isSourceOnCooldown = hasDamageSource && sourcesOnCooldown.Contains(damageSource);

        if (isSourceOnCooldown)
        {
            if (info.type != DamageType.Unblockable && info.type != DamageType.Poison && info.type != DamageType.Fire)
            {
                return;
            }
        }

        // --- MUDANÇA: Se o alvo já está morto, saia ---
        if (isDead || currentHealth <= 0) return;

        // 2. APLICAÇÃO DE DANO E FEEDBACK
        if (LanSync.IsRemoteClient)
        {
            // O Host decide a vida: daqui só sai o aviso do dano causado em inimigos
            if (GetComponent<PlayerTargetable>() == null && LanSync.Instance != null)
            {
                if (!string.IsNullOrEmpty(takeDamageSoundName)) AudioManager.Instance?.PlaySFX(takeDamageSoundName);
                LanSync.Instance.SendDamage(this, info.damageAmount);
            }
            return;
        }

        if (!string.IsNullOrEmpty(takeDamageSoundName))
        {
            AudioManager.Instance.PlaySFX(takeDamageSoundName); 
        }

        float damageToApply = info.damageAmount;

        // === LÓGICA DE DANO PARA GREATER BOSS ===
        if (isGreaterBossPart && healthLinker != null)
        {
            float sharedBefore = healthLinker.CurrentHealth;
            healthLinker.TakeDamage(damageToApply);
            MatchStats.Damage(this, sharedBefore - healthLinker.CurrentHealth,
                sharedBefore > 0f && healthLinker.CurrentHealth <= 0f, true);
            return; 
        } 
        // ==========================================
        
        // Dano normal (inimigos e Bosses não Greater)
        else
        {
            float before = currentHealth;
            if (info.type == DamageType.Poison && currentHealth - info.damageAmount < 1)
            {
                currentHealth = 1;
            }
            else
            {
                currentHealth -= info.damageAmount;
                currentHealth = Mathf.Clamp(currentHealth, 0, MaxHealth);
            }

            // Antes da morte: ela pode encerrar a partida e fechar o resumo
            bool boss = TryGetComponent(out EnemyController enemy) && (enemy.isBoss || enemy.isGreaterBoss);
            MatchStats.Damage(this, before - currentHealth, currentHealth <= 0f, boss);
        } 
        
        OnHealthChanged?.Invoke(currentHealth, MaxHealth);

        // 3. ATIVAÇÃO DO COOLDOWN DE INVULNERABILIDADE
        if (hasDamageSource && info.type != DamageType.Poison && info.type != DamageType.Fire)
        {
            StartCoroutine(AddSourceToCooldown(damageSource));
        }

        // 4. CHECAGEM DE MORTE
        if (currentHealth <= 0)
        {
            Die();
        }
    }

    private IEnumerator AddSourceToCooldown(GameObject source)
    {
        sourcesOnCooldown.Add(source);
        yield return new WaitForSeconds(damageCooldown);
        sourcesOnCooldown.Remove(source);
    }

    // No seu HealthSystem, ajuste o método ResetForRetry:

    // No HealthSystem, modifique o ResetForRetry:

    public void ResetForRetry()
    {
        // 1. Restaura a vida e a flag de morte
        currentHealth = maxHealth;
        isDead = false;

        // 2. Notifica a UI para atualizar
        OnHealthChanged?.Invoke(currentHealth, maxHealth);

        // 3. Reativa o GameObject se estiver desativado
        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        // 4. *** VERIFICA SE É BOT PELO AGENTMANAGER (MELHOR ABORDAGEM) ***
        AgentManager agent = GetComponent<AgentManager>();
        bool isBot = false;

        if (agent != null)
        {
            isBot = agent.IsPlayerBot();
            IsBotAgent = isBot; // Sincroniza com HealthSystem

        }
        else
        {
            isBot = IsBotAgent; // Usa o valor do HealthSystem como fallback
        }

        // 5. Reativa os componentes baseado se é bot ou humano
        PlayerController pc = GetComponent<PlayerController>();
        BotController bc = GetComponent<BotController>();
        PlayerWeaponManager pwm = GetComponent<PlayerWeaponManager>();

        // Em rede, só o dono controla o humano e só o Host roda a IA
        bool networked = agent != null && agent.IsSpawned;

        if (pc != null)
        {
            pc.enabled = !isBot && (!networked || agent.IsOwner);
        }

        if (bc != null)
        {
            bc.enabled = isBot && (!networked || agent.IsServer);
        }

        if (pwm != null) pwm.enabled = true;

        // 6. Limpa a lista de cooldowns
        sourcesOnCooldown.Clear();
    }

    private void Die()
    {
        if (isDead) return;
        isDead = true;

        // --- ESTA É A MUDANÇA PRINCIPAL ---
        // 1. DISPARA O EVENTO DE MORTE PRIMEIRO!
        // Isto avisa a barra de vida (FollowTargetUI) e outros sistemas
        // ANTES de o objeto ser desativado.
        OnDeath?.Invoke();
        // --- FIM DA MUDANÇA ---

        // Agora, o resto da lógica pode acontecer
        bool isPlayerOrBot = gameObject.CompareTag("Player") || GetComponent<BotController>() != null;

        if (isPlayerOrBot)
        {
            // --- É O JOGADOR OU BOT ---
            PlayerController pc = GetComponent<PlayerController>();
            BotController bc = GetComponent<BotController>();
            PlayerWeaponManager pwm = GetComponent<PlayerWeaponManager>();

            if (pc != null) pc.enabled = false;
            if (bc != null) bc.enabled = false;
            if (pwm != null) pwm.enabled = false;

            MatchStats.Died(this); // Antes do SetActive(false), que pode disparar o fim de jogo

            if (!string.IsNullOrEmpty(deathSoundName))
            {
                AudioManager.Instance?.PlaySFX(deathSoundName);
            }

            // 2. AGORA é seguro desativar o objeto.
            gameObject.SetActive(false);
        }
        else // É um Inimigo (Não Player nem Bot)
        {
            // --- É UM INIMIGO ---
            // (O Invoke já foi feito, removemo-lo daqui)
            // OnDeath?.Invoke(); // <-- APAGUE O DUPLICADO DAQUI

            if (!string.IsNullOrEmpty(deathSoundName))
            {
                AudioManager.Instance?.PlaySFX(deathSoundName);
            }

            EnemyController enemyController = GetComponent<EnemyController>();
            if (enemyController != null)
            {
                enemyController.Die();
            }
            else
            {
                Destroy(gameObject);
            }
        }
    }

    /// <summary>(Cliente) Aplica a vida ditada pelo Host, inclusive morte e revive.</summary>
    public void ApplyNetworkState(float health, float max, bool alive)
    {
        bool changed = !Mathf.Approximately(health, currentHealth) || !Mathf.Approximately(max, maxHealth);

        if (alive && !gameObject.activeSelf) ResetForRetry();

        maxHealth = max;
        currentHealth = alive ? Mathf.Min(health, max) : 0f;
        if (changed) OnHealthChanged?.Invoke(currentHealth, maxHealth);

        if (!alive && gameObject.activeSelf) Die();
    }

    /// <summary>(Host) Atributos que o cliente comprou na loja.</summary>
    public void ApplyRemoteStats(float max, float regen, float cooldown)
    {
        regenRate = regen;
        damageCooldown = cooldown;
        if (Mathf.Approximately(max, maxHealth)) return;

        float gained = Mathf.Max(0f, max - maxHealth);
        maxHealth = max;
        // Morto continua morto: o revive da próxima onda enche a vida
        if (currentHealth > 0f) currentHealth = Mathf.Min(currentHealth + gained, max);
        OnHealthChanged?.Invoke(currentHealth, maxHealth);
    }

    public void Heal(float amount)
    {
        float before = currentHealth;
        currentHealth += amount;
        currentHealth = Mathf.Clamp(currentHealth, 0, MaxHealth);
        MatchStats.Healed(this, currentHealth - before);
        OnHealthChanged?.Invoke(currentHealth, MaxHealth);
    }

    public void HealFull()
    {
        MatchStats.Healed(this, MaxHealth - currentHealth);
        currentHealth = MaxHealth;
        OnHealthChanged?.Invoke(currentHealth, MaxHealth);
    }
    
    // ========================================================
    // FUNÇÕES DE UPGRADE CHAMADAS PELO UPGRADEMANAGER
    // ========================================================

    public void IncreaseInvulnerabilityTime(float timeIncrease)
    {
        damageCooldown += timeIncrease;
    }

    public void IncreaseMaxHealth(float percentage)
    {
        // --- MUDANÇA: Cálculo de vida corrigido ---
        // 'percentage' deve ser um multiplicador (ex: 0.2 para 20%)
        // Se 'percentage' for um valor fixo (ex: 20), a lógica abaixo está errada.
        // Assumindo que 'percentage' é o valor bruto a ser somado:
        
        float healthIncreaseAmount = percentage; // Se o upgrade.value for 20, aumenta 20.
        
        // Se o seu 'percentage' for 0.2 (20%):
        // float healthIncreaseAmount = MaxHealth * percentage; 

        MaxHealth += healthIncreaseAmount;
        // Cura o jogador no mesmo montante (bônus de compra: não conta como vida curada)
        currentHealth = Mathf.Clamp(currentHealth + healthIncreaseAmount, 0, MaxHealth);
        
        OnHealthChanged?.Invoke(currentHealth, MaxHealth);
    }
    
    public void IncreaseRegenRate(float percentage)
    {
        // Mesma lógica de IncreaseMaxHealth:
        // 'percentage' é o valor bruto a ser somado (ex: 0.5)
        regenRate += percentage; 
    }
}