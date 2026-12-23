using UnityEngine;
using System.Linq; // <-- ADICIONAR ESTA LINHA

public enum DeathEffect
{
    None,            // Destrói normalmente
    InstantiatePrefab // Instancia um prefab (Área de Efeito, Partículas, etc.)
}

public class EnemyController : MonoBehaviour
{
    [Header("Stats")]
    [SerializeField] private float moveSpeed = 4f;
    [SerializeField] private float collisionDamage = 10f;

    [Tooltip("Distância mínima do jogador para que o inimigo pare de se mover.")]
    [SerializeField] private float stopDistance = 0f; // Distância de parada (o seu "enemydistance")

    [Header("Tipo de Dano")]
    [SerializeField] private DamageType damageType = DamageType.Standard;

    [Header("Configurações de Chefe")]
    [Tooltip("Marque se este inimigo for um chefe.")]
    public bool isBoss = false;

    [Tooltip("O prefab da barra de vida que será instanciado.")]
    public GameObject worldHealthBarPrefab;

    [Tooltip("O ponto de ancoragem para a barra de vida (um objeto filho vazio).")]
    public Transform healthBarMountPoint;

    [Header("Efeito de Morte")]
    [Tooltip("O que o inimigo deve fazer ao ser destruído.")]
    [SerializeField] private DeathEffect deathEffect = DeathEffect.None;

    [Tooltip("O Prefab a ser instanciado (Ex: PoisonCloudZone, FireZone).")]
    [SerializeField] private GameObject deathPayloadPrefab;

    [Tooltip("A duração que o Prefab de Efeito deve persistir (Passado via Setup).")]
    [SerializeField] private float areaEffectDuration = 5f; // Duração para AreaEffectZone.cs
    [Tooltip("A escala que o Prefab de Efeito de Morte deve ter quando instanciado.")]
    [SerializeField] private float deathPayloadScale = 1.0f; // <-- NOVO CAMPO AQUI!
    
    private Transform playerTarget;

    [Header("Efeito de Status ATIVO (Aura)")] 
    [Tooltip("O Prefab que contém o componente AreaEffectZone para ser carregado pelo inimigo.")]
    [SerializeField] private GameObject activePayloadPrefab; // Prefab da Aura/Nuvem (ex: FireCloud)
    
    [Tooltip("A escala que o Prefab de Efeito deve ter quando instanciado.")]
    [SerializeField] private float payloadScale = 1.0f; // Novo campo para escala
    private GameObject currentActivePayloadInstance;

    private SpriteRenderer enemyRenderer;

    [Tooltip("Marque se esta é uma parte do chefe principal que compartilha vida.")]
    public bool isGreaterBoss = false; // <--- NOVA FLAG AQUI!
    
    // --- VARIÁVEIS DE ALVO MODIFICADAS ---
    private EnemyShooter enemyShooter; // Referência para o script de tiro
    
    [Header("Configuração de Alvo (IA)")]
    [Tooltip("Com que frequência (em segundos) o inimigo reavalia qual jogador está mais próximo.")]
    [SerializeField] private float targetCheckInterval = 1.0f; // <-- NOVO
    private float nextTargetCheckTime;
    [Tooltip("Tempo mínimo entre duas trocas de alvo.")]
    [SerializeField] private float targetSwitchCooldown = 2.5f;
    [Tooltip("Só troca se o novo alvo estiver a menos desta fração da distância atual (histerese).")]
    [Range(0.1f, 1f)]
    [SerializeField] private float targetSwitchRatio = 0.75f;
    private float nextSwitchTime;
    private HealthSystem targetHealth;

    [Header("Movimento em Grupo")]
    [Tooltip("Força que afasta inimigos uns dos outros.")]
    [SerializeField] private float separationStrength = 0.8f;
    [Tooltip("Ângulo máximo, em graus, do arco de aproximação.")]
    [SerializeField] private float flankAngle = 30f;
    [Tooltip("Ângulo dos flanqueadores quando há uma horda.")]
    [SerializeField] private float hordeFlankAngle = 65f;
    [Tooltip("Quantos inimigos vivos contam como horda.")]
    [SerializeField] private int hordeSize = 10;
    [Range(0f, 1f)]
    [SerializeField] private float flankerChance = 0.4f;
    [Tooltip("Amplitude do vaivém lateral (finta).")]
    [SerializeField] private float strafeStrength = 0.25f;
    [Range(0f, 0.5f)]
    [SerializeField] private float speedVariation = 0.12f;

    private static int aliveCount;
    private static readonly Collider2D[] neighbours = new Collider2D[24];
    private Vector2 separation;
    private float nextSeparationTime;
    private float separationRadius = 0.8f;
    private float speedFactor = 1f;
    private float flankFactor;
    private float phase;
    private bool isFlanker;
    private Vector2 minBounds;
    private Vector2 maxBounds;
    private bool hasBounds;

    // Usados pelos bots para avaliar o perigo
    public bool IsExplosive => deathEffect == DeathEffect.InstantiatePrefab && deathPayloadPrefab != null;
    public bool HasAura => activePayloadPrefab != null;

    void OnEnable() => aliveCount++;
    void OnDisable() => aliveCount--;

    void Awake() // <-- NOVO MÉTODO AWAKE
    {
        // Pega as referências internas
        enemyRenderer = GetComponent<SpriteRenderer>();
        enemyShooter = GetComponent<EnemyShooter>();
    }    

    void Start()
    {
        ActivateActivePayload();
        // --- NOVO: Inicializa o timer ---
        // Força uma verificação de alvo no primeiro frame
        nextTargetCheckTime = Time.time;
        InitializeMovement();
    }

    // Cada inimigo sorteia o próprio jeito de se aproximar, para a horda não andar em fila
    private void InitializeMovement()
    {
        speedFactor = 1f + Random.Range(-speedVariation, speedVariation);
        flankFactor = Random.Range(0.3f, 1f) * (Random.value < 0.5f ? -1f : 1f);
        isFlanker = Random.value < flankerChance;
        phase = Random.Range(0f, 100f);

        if (TryGetComponent(out Collider2D body))
        {
            separationRadius = Mathf.Max(body.bounds.extents.x, body.bounds.extents.y) * 2f;
        }

        GameObject bounds = GameObject.Find("--- MAP BOUNDS ---");
        Transform bottomLeft = bounds != null ? bounds.transform.Find("BottomLeft_Marker") : null;
        Transform topRight = bounds != null ? bounds.transform.Find("TopRight_Marker") : null;
        hasBounds = bottomLeft != null && topRight != null;
        if (hasBounds)
        {
            minBounds = bottomLeft.position;
            maxBounds = topRight.position;
        }
    }

    // Função de Morte Chamada pelo HealthSystem
    public void Die()
    {
        // 1. Checa se o efeito de morte está ativo
        if (deathEffect == DeathEffect.InstantiatePrefab)
        {
            LanSync.SendDeathZone(this);
            SpawnDeathPayload(transform.position);
        }
        
        // Finalmente, remove o objeto do inimigo
        Destroy(gameObject);
    }

    public void SpawnDeathPayload(Vector3 position)
    {
        if (deathPayloadPrefab == null)
        {
            Debug.LogWarning($"[EC] {gameObject.name} FALHA: Death Payload Prefab esta nulo.");
            return;
        }

        // 1. Instancia o Prefab
        GameObject payloadGO = Instantiate(deathPayloadPrefab, position, Quaternion.identity);
        payloadGO.transform.localScale = Vector3.one * deathPayloadScale;
        
        // 2. Tenta configurar o Prefab como uma Zona de Efeito
        AreaEffectZone effectZone = payloadGO.GetComponent<AreaEffectZone>();

        if (effectZone != null)
        {
            effectZone.Setup(areaEffectDuration);
            // NOVO LOG: Confirma o Setup
        }
        else
        {
            Debug.LogWarning($"[EC] Payload instanciado, mas nao contem AreaEffectZone. Setup ignorado.");
        }
    }
    private void ActivateActivePayload()
    {
        if (activePayloadPrefab == null) return;
        if (currentActivePayloadInstance != null) return;

        // 1. Instancia o prefab de efeito (que contém AreaEffectZone e Collider) como FILHO
        // Isso garante que ele se mova com o inimigo.
        GameObject payloadGO = Instantiate(activePayloadPrefab, transform.position, Quaternion.identity, transform);
        currentActivePayloadInstance = payloadGO;

        // 2. Ajusta a escala do prefab
        payloadGO.transform.localScale = Vector3.one * payloadScale;

        // === GARANTIA DE ORDEM DE RENDERIZAÇÃO (FRENTE) ===
        // 1. Obtém todos os Renderers no payload (pode ser Sprite ou ParticleSystem)
        Renderer[] payloadRenderers = payloadGO.GetComponentsInChildren<Renderer>();

        // 2. Garante que o inimigo tem um renderer para comparação
        if (enemyRenderer == null)
        {
            enemyRenderer = GetComponent<SpriteRenderer>();
        }

        if (enemyRenderer != null)
        {
            foreach (Renderer payloadRenderer in payloadRenderers)
            {
                // Copia a Sorting Layer
                payloadRenderer.sortingLayerID = enemyRenderer.sortingLayerID;

                // Define uma ordem maior para garantir que seja desenhado na frente (ex: +10)
                payloadRenderer.sortingOrder = enemyRenderer.sortingOrder + 10;
            }
        }
        else
        {
            // Fallback (Se não for sprite, ajuste o Z local)
            payloadGO.transform.localPosition = new Vector3(0, 0, -0.1f);
        }
        // ==================================================

        // 3. Garante que o AreaEffectZone não se autodestrua
        // O AreaEffectZone deve ser modificado para IGNORAR a autodestruição se for filho.
        // Ou, você pode forçar o cloudDuration no AreaEffectZone a um valor muito alto/negativo via Setup:

        AreaEffectZone effectZone = payloadGO.GetComponent<AreaEffectZone>();
        if (effectZone != null)
        {
            // Chamando Setup para definir a duração para um valor alto (ex: 9999) 
            // ou usando uma sobrecarga que diz 'nao destruir'.
            // Vamos usar Setup(9999f) para simular uma duracao "infinita" enquanto o inimigo vive.
            effectZone.Setup(9999f);
        }
    }
    
    void Update()
    {
        // No cliente o NetworkTransform manda na posição
        if (GamePause.IsPaused || LanSync.IsRemoteClient) return;

        // Alvo morto ou sumido é trocado na hora; o resto respeita o intervalo
        bool lostTarget = playerTarget != null && !IsValidTarget();
        if (Time.time >= nextTargetCheckTime || lostTarget)
        {
            FindClosestTarget();
            nextTargetCheckTime = Time.time + targetCheckInterval;
        }

        // Sem alvo, ou inimigo/chefe fixo, fica parado
        if (playerTarget == null || moveSpeed <= 0f) return;

        Move();
    }

    private void Move()
    {
        Vector2 position = transform.position;
        Vector2 toTarget = (Vector2)playerTarget.position - position;
        float distance = toTarget.magnitude;
        if (distance < 0.01f) return;

        Vector2 forward = toTarget / distance;
        bool simple = isBoss || isGreaterBoss; // Chefes seguem previsíveis
        Vector2 side = new Vector2(-forward.y, forward.x);
        float wave = Mathf.Sin(Time.time * 2.2f + phase);
        Vector2 velocity;

        if (distance > stopDistance)
        {
            velocity = forward;
            if (!simple)
            {
                // Arco que se fecha perto do alvo, para o ataque ainda acertar
                bool horde = aliveCount >= hordeSize;
                float maxAngle = horde && isFlanker ? hordeFlankAngle : flankAngle;
                float arc = Mathf.InverseLerp(1.2f, 3f, distance);
                // Numa horda, quem não flanqueia pressiona quase em linha reta
                if (horde && !isFlanker) arc *= 0.35f;

                velocity = Quaternion.Euler(0f, 0f, maxAngle * flankFactor * arc) * forward;
                velocity += side * (wave * strafeStrength * arc);
            }
        }
        else if (!simple && stopDistance > 0f)
        {
            // Atirador no alcance: anda de lado e recua se o jogador encostar
            velocity = side * (wave * 0.5f);
            if (distance < stopDistance * 0.6f) velocity -= forward * 0.5f;
        }
        else
        {
            return;
        }

        if (!simple) velocity += GetSeparation(position) * separationStrength;

        float speed = moveSpeed * (simple ? 1f : speedFactor) * Time.deltaTime;
        Vector2 next = position + Vector2.ClampMagnitude(velocity, 1f) * speed;

        // O arco e o recuo não podem tirar do mapa quem está dentro dele
        if (hasBounds && IsInside(position))
        {
            next = Vector2.Max(minBounds, Vector2.Min(maxBounds, next));
        }

        transform.position = new Vector3(next.x, next.y, transform.position.z);
    }

    private bool IsInside(Vector2 point) =>
        point.x >= minBounds.x && point.x <= maxBounds.x && point.y >= minBounds.y && point.y <= maxBounds.y;

    private Vector2 GetSeparation(Vector2 position)
    {
        if (Time.time < nextSeparationTime) return separation;
        nextSeparationTime = Time.time + 0.1f;

        separation = Vector2.zero;
        int count = Physics2D.OverlapCircleNonAlloc(position, separationRadius, neighbours, 1 << gameObject.layer);
        for (int i = 0; i < count; i++)
        {
            if (neighbours[i].transform == transform) continue;

            Vector2 away = position - (Vector2)neighbours[i].transform.position;
            float distance = away.magnitude;
            if (distance < 0.01f) away = Random.insideUnitCircle; // Empilhados: sorteia um lado

            separation += away.normalized * Mathf.Clamp01(1f - distance / separationRadius);
        }

        separation = Vector2.ClampMagnitude(separation, 1f);
        return separation;
    }

    // Esta é a única função de dano necessária para colisões.
    private void OnTriggerStay2D(Collider2D other)
    {
        if (other.CompareTag("Player"))
        {
            HealthSystem playerHealth = other.GetComponent<HealthSystem>();
            if (playerHealth != null)
            {
                // Cria o pacote de dano de colisão.
                DamageInfo damagePacket = new DamageInfo(collisionDamage, damageType);

                // Tenta causar dano, passando a identidade do inimigo (gameObject) como fonte.
                playerHealth.TakeDamage(damagePacket, gameObject);
            }
        }
    }

    void ChooseRandomTarget()
    {
        GameObject[] possibleTargets = GameObject.FindGameObjectsWithTag("Player");
        
        if (possibleTargets.Length > 0)
        {
            // Escolhe um alvo aleatório
            int randomIndex = Random.Range(0, possibleTargets.Length);
            playerTarget = possibleTargets[randomIndex].transform;
            
            // Ou se quiser o MAIS PRÓXIMO:
            playerTarget = possibleTargets.OrderBy(t => Vector3.Distance(t.transform.position, transform.position)).First().transform;
        }
    }

    private bool IsValidTarget()
    {
        return playerTarget != null && playerTarget.gameObject.activeInHierarchy
            && (targetHealth == null || targetHealth.CurrentHealth > 0f);
    }

    /// <summary>
    /// Usa o PlayerManager para escolher o alvo, sem ficar pulando entre jogadores próximos.
    /// </summary>
    private void FindClosestTarget()
    {
        if (PlayerManager.Instance == null)
        {
            // PlayerManager ainda não acordou ou não existe na cena
            return;
        }

        Transform closest = PlayerManager.Instance.GetClosestPlayer(transform.position);

        bool keepCurrent = IsValidTarget() && closest != null && closest != playerTarget &&
            (Time.time < nextSwitchTime ||
             Vector2.Distance(transform.position, closest.position) >
             Vector2.Distance(transform.position, playerTarget.position) * targetSwitchRatio);

        if (!keepCurrent && closest != playerTarget)
        {
            playerTarget = closest;
            targetHealth = closest != null ? closest.GetComponent<HealthSystem>() : null;
            nextSwitchTime = Time.time + targetSwitchCooldown;
        }

        // Informa o script de tiro (se houver) sobre o alvo
        if (enemyShooter != null)
        {
            enemyShooter.playerTarget = playerTarget;
        }
    }

    private void OnDrawGizmosSelected()
    {
        // Desenha um círculo na posição do inimigo
        Gizmos.color = Color.yellow; // Cor para a distância de parada (ex: Amarelo)

        // O círculo representa o alcance de parada. 
        // O inimigo para quando o Player entra DENTRO deste círculo.
        Gizmos.DrawWireSphere(transform.position, stopDistance);

        // Opcional: Desenhar a direção para onde o inimigo está olhando (para debug)
        Gizmos.color = Color.red;
        Gizmos.DrawRay(transform.position, transform.right * (stopDistance + 0.5f));
    }
}