using UnityEngine;

public class BotController : MonoBehaviour
{
    public enum BotPosture { Defensiva, Equilibrada, Agressiva }

    [Header("Stats de Movimento")]
    [SerializeField] private float baseMoveSpeed = 5f;
    private float currentMoveSpeed;

    [Header("Comportamento IA")]
    [Tooltip("Agressiva caça inimigos pelo mapa; Equilibrada vai menos longe; Defensiva só reage.")]
    [SerializeField] private BotPosture posture = BotPosture.Agressiva;
    [SerializeField] private float threatDetectionRadius = 8f;
    [Tooltip("Alcance usado se o bot ainda não tiver arma.")]
    [SerializeField] private float attackRange = 4f;
    [SerializeField] private LayerMask enemyLayer;
    [SerializeField] private float centerSeekingWeight = 0.4f;
    [SerializeField] private float botBoundsPadding = 0.5f;
    [SerializeField] private float decisionInterval = 0.1f;

    [Header("Sobrevivência")]
    [Tooltip("Distância mínima para manter dos inimigos")]
    [SerializeField] private float safeDistanceFromEnemies = 3f;
    [SerializeField] private float explosiveSafeDistance = 3.5f;
    [SerializeField] private float surroundRadius = 3.5f;
    [Tooltip("Quantos dos 8 setores ao redor precisam ter inimigo para contar como cerco.")]
    [SerializeField] private int surroundSectors = 4;
    [Range(0f, 1f)]
    [SerializeField] private float criticalHealth = 0.3f;

    [Header("Obstáculos e Travamento")]
    [SerializeField] private float wallProbeDistance = 1.5f;
    [SerializeField] private float bodyRadius = 0.25f;
    [SerializeField] private float stuckCheckInterval = 0.4f;
    [SerializeField] private float escapeDuration = 0.45f;

    [Header("Patrulha")]
    [Tooltip("Frequência de mudança de direção quando patrulhando")]
    [SerializeField] private float patrolDirectionChangeTime = 2f;

    // --- Estados da IA ---
    private enum BotState { Patrulha, Fugindo, Atacando, Cacando, Coletando, Desviando, Destravando }
    private BotState currentState = BotState.Patrulha;

    private const int DIRECTIONS = 16;
    private static readonly Vector2[] directions = BuildDirections();

    // --- Percepção (buffers reaproveitados) ---
    private struct Threat
    {
        public Vector2 offset;  // Do bot até o ponto mais próximo do inimigo
        public float distance;
        public float weight;
        public bool explosive;
        public Transform transform;
    }

    private readonly Collider2D[] hits = new Collider2D[96];
    private readonly Threat[] threats = new Threat[96];
    private readonly Collider2D[] hazards = new Collider2D[32];
    private int threatCount;
    private int hazardCount;
    private int wallMask;
    private int projectileMask;
    private int hazardMask;

    // --- Variáveis Internas ---
    private Rigidbody2D rb;
    private HealthSystem healthSystem;
    private PlayerWeaponManager weaponManager;
    private Vector2 moveInput;
    private bool boundsInitialized;
    private Vector2 minBounds;
    private Vector2 maxBounds;
    private Vector2 mapCenter;

    // --- Timers e Memória ---
    private float nextDecisionTime;
    private float nextSearchTime;
    private float patrolTimer;
    private Vector2 patrolDirection;
    private Transform huntTarget;
    private Transform pickupTarget;
    private int orbitSide = 1;
    private int wallSide = 1;
    private Vector2 stuckPosition;
    private float nextStuckCheck;
    private float escapeUntil;
    private Vector2 escapeDirection;

    private static Vector2[] BuildDirections()
    {
        var result = new Vector2[DIRECTIONS];
        for (int i = 0; i < DIRECTIONS; i++)
        {
            float angle = i * Mathf.PI * 2f / DIRECTIONS;
            result[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        return result;
    }

    void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        healthSystem = GetComponent<HealthSystem>();
        weaponManager = GetComponent<PlayerWeaponManager>();
        currentMoveSpeed = baseMoveSpeed;

        wallMask = LayerMask.GetMask("Scenary");
        projectileMask = LayerMask.GetMask("EnemyProjectile");
        hazardMask = ~LayerMask.GetMask("Scenary", "Enemy", "Player", "Projectile", "EnemyProjectile", "UI");
    }

    void OnEnable() => ResetState();

    /// <summary>Esquece alvo, fuga e direção: usado no revive e na troca de onda.</summary>
    public void ResetState()
    {
        // Reinicia a memória a cada revive: nada da onda anterior vale
        moveInput = Vector2.zero;
        huntTarget = pickupTarget = null;
        escapeUntil = 0f;
        nextDecisionTime = nextSearchTime = 0f;
        stuckPosition = transform.position;
        nextStuckCheck = Time.time + stuckCheckInterval;
        orbitSide = Random.value < 0.5f ? -1 : 1;
    }

    void Start()
    {
        InitializeBounds();
        ChooseNewPatrolDirection();
    }

    void InitializeBounds()
    {
        GameObject boundsGO = GameObject.Find("--- MAP BOUNDS ---");
        Transform bottomLeft = boundsGO != null ? boundsGO.transform.Find("BottomLeft_Marker") : null;
        Transform topRight = boundsGO != null ? boundsGO.transform.Find("TopRight_Marker") : null;

        if (bottomLeft == null || topRight == null)
        {
            Debug.LogWarning("[BotController] Limites do mapa não encontrados. O bot só desvia de paredes.", this);
            mapCenter = transform.position;
            return;
        }

        float padding = Mathf.Max(botBoundsPadding, 0.4f);
        minBounds = (Vector2)bottomLeft.position + Vector2.one * padding;
        maxBounds = (Vector2)topRight.position - Vector2.one * padding;
        mapCenter = (minBounds + maxBounds) / 2f;
        boundsInitialized = true;
    }

    void Update()
    {
        if (Time.timeScale == 0f) return;

        CheckStuck();

        if (Time.time < nextDecisionTime) return;
        nextDecisionTime = Time.time + decisionInterval;
        Decide();
    }

    void FixedUpdate()
    {
        if (moveInput != Vector2.zero)
        {
            rb.MovePosition(rb.position + moveInput * currentMoveSpeed * Time.fixedDeltaTime);
        }
    }

    // =================================================================
    // DECISÃO
    // =================================================================

    private void Decide()
    {
        Vector2 position = transform.position;
        Sense(position);

        if (Time.time < escapeUntil)
        {
            currentState = BotState.Destravando;
            moveInput = escapeDirection;
            return;
        }

        float healthPercent = healthSystem.CurrentHealth / healthSystem.MaxHealth;
        float range = GetWeaponRange();
        float contactSafe = Mathf.Min(safeDistanceFromEnemies, range * 0.6f);

        int nearest = -1;
        bool tooClose = false;
        for (int i = 0; i < threatCount; i++)
        {
            if (nearest < 0 || threats[i].distance < threats[nearest].distance) nearest = i;

            float limit = threats[i].explosive ? explosiveSafeDistance : contactSafe * 0.7f;
            if (threats[i].distance < limit) tooClose = true;
        }

        bool danger = tooClose || IsSurrounded()
            || (healthPercent < criticalHealth && nearest >= 0 && threats[nearest].distance < safeDistanceFromEnemies * 2f);

        Vector2 dodge = GetProjectileDodge(position);

        if (danger)
        {
            currentState = BotState.Fugindo;
            Vector2 away = Vector2.zero;
            for (int i = 0; i < threatCount; i++)
            {
                away -= threats[i].offset.normalized * (threats[i].weight / (1f + threats[i].distance * threats[i].distance));
            }
            // Sempre em movimento: a direção menos densa vence, mesmo sem saída perfeita
            moveInput = ChooseDirection(position, away.normalized * 0.5f + dodge, 1.5f);
            return;
        }

        if (dodge != Vector2.zero)
        {
            currentState = BotState.Desviando;
            moveInput = ChooseDirection(position, dodge, 0.5f);
            return;
        }

        // Sem perigo imediato: coletar, atacar, caçar
        SearchTargets(position, healthPercent);

        if (pickupTarget != null)
        {
            currentState = BotState.Coletando;
            moveInput = ChooseDirection(position, ((Vector2)pickupTarget.position - position).normalized, 0f);
            return;
        }

        if (nearest >= 0)
        {
            currentState = BotState.Atacando;
            moveInput = ChooseDirection(position, KeepWeaponRange(threats[nearest], range, contactSafe), 0f);
            return;
        }

        if (huntTarget != null)
        {
            currentState = BotState.Cacando;
            moveInput = ChooseDirection(position, ((Vector2)huntTarget.position - position).normalized, 0f);
            return;
        }

        currentState = BotState.Patrulha;
        patrolTimer -= decisionInterval;
        if (patrolTimer <= 0f) ChooseNewPatrolDirection();
        Vector2 toCenter = (mapCenter - position) / threatDetectionRadius;
        moveInput = ChooseDirection(position, (patrolDirection + toCenter * centerSeekingWeight).normalized, 0f);
    }

    /// <summary>
    /// Aproxima, recua ou orbita para ficar a uma distância útil para a arma.
    /// </summary>
    private Vector2 KeepWeaponRange(Threat target, float range, float contactSafe)
    {
        float preferred = Mathf.Max(range * 0.75f, contactSafe);
        Vector2 toTarget = target.offset.normalized;
        Vector2 tangent = new Vector2(-toTarget.y, toTarget.x) * orbitSide;

        if (target.distance > preferred + 0.5f) return (toTarget + tangent * 0.3f).normalized;
        if (target.distance < preferred - 0.5f) return (-toTarget + tangent * 0.5f).normalized;
        return tangent;
    }

    private float GetWeaponRange()
    {
        // O menor alcance garante que todas as armas acertem
        float range = float.MaxValue;
        for (int i = 0; weaponManager != null; i++)
        {
            GameObject weaponGO = weaponManager.GetEquippedWeapon(i);
            if (weaponGO == null) break;

            if (weaponGO.TryGetComponent(out WeaponController weapon) && weapon.weaponData != null)
            {
                range = Mathf.Min(range, weapon.weaponData.range * weaponManager.rangeMultiplier);
            }
        }
        return range < float.MaxValue ? range : attackRange;
    }

    // =================================================================
    // PERCEPÇÃO
    // =================================================================

    private void Sense(Vector2 position)
    {
        threatCount = 0;
        int count = Physics2D.OverlapCircleNonAlloc(position, threatDetectionRadius, hits, enemyLayer);

        for (int i = 0; i < count; i++)
        {
            EnemyController enemy = hits[i].GetComponentInParent<EnemyController>();
            if (enemy == null) continue;

            Vector2 offset = hits[i].ClosestPoint(position) - position;
            float distance = offset.magnitude;
            if (distance < 0.01f) offset = (Vector2)hits[i].bounds.center - position; // Já está em cima

            float weight = 1f;
            if (enemy.IsExplosive) weight = 2.5f;
            else if (enemy.isBoss || enemy.HasAura) weight = 2f;

            threats[threatCount++] = new Threat
            {
                offset = offset,
                distance = distance,
                weight = weight,
                explosive = enemy.IsExplosive,
                transform = enemy.transform
            };
        }

        // Nuvens, fogo, lasers e auras
        hazardCount = Physics2D.OverlapCircleNonAlloc(position, 5f, hits, hazardMask);
        int kept = 0;
        for (int i = 0; i < hazardCount && kept < hazards.Length; i++)
        {
            if (hits[i].GetComponent<AreaEffectZone>() != null) hazards[kept++] = hits[i];
        }
        hazardCount = kept;
    }

    private bool IsSurrounded()
    {
        int sectors = 0;
        for (int i = 0; i < threatCount; i++)
        {
            if (threats[i].distance > surroundRadius) continue;

            float angle = Mathf.Atan2(threats[i].offset.y, threats[i].offset.x) + Mathf.PI;
            sectors |= 1 << (Mathf.FloorToInt(angle / (Mathf.PI / 4f)) % 8);
        }

        int occupied = 0;
        for (; sectors != 0; sectors >>= 1) occupied += sectors & 1;
        return occupied >= surroundSectors;
    }

    // Projétil que vai passar perto em menos de 0,6 s: sai de lado
    private Vector2 GetProjectileDodge(Vector2 position)
    {
        Vector2 dodge = Vector2.zero;
        int count = Physics2D.OverlapCircleNonAlloc(position, 5f, hits, projectileMask);

        for (int i = 0; i < count; i++)
        {
            Rigidbody2D body = hits[i].attachedRigidbody;
            if (body == null || body.velocity.sqrMagnitude < 0.1f) continue;

            Vector2 relative = position - body.position;
            float time = Vector2.Dot(relative, body.velocity) / body.velocity.sqrMagnitude;
            if (time < 0f || time > 0.6f) continue;

            Vector2 miss = relative - body.velocity * time;
            if (miss.magnitude > 0.8f) continue;

            Vector2 side = new Vector2(-body.velocity.y, body.velocity.x).normalized;
            dodge += Vector2.Dot(side, miss) >= 0f ? side : -side;
        }

        return dodge.normalized;
    }

    // Moeda/medkit por rota segura e, se não houver, o inimigo mais próximo do mapa
    private void SearchTargets(Vector2 position, float healthPercent)
    {
        if (Time.time < nextSearchTime && (pickupTarget != null || huntTarget != null)) return;
        nextSearchTime = Time.time + 0.4f;

        float pickupRadius = posture == BotPosture.Agressiva ? 12f : posture == BotPosture.Equilibrada ? 7f : 4f;
        pickupTarget = null;
        float best = pickupRadius;

        if (healthPercent < 0.8f)
        {
            foreach (HealthPickup medkit in FindObjectsOfType<HealthPickup>())
            {
                ConsiderPickup(position, medkit.transform, ref best);
            }
        }

        if (pickupTarget == null)
        {
            foreach (Coin coin in FindObjectsOfType<Coin>())
            {
                ConsiderPickup(position, coin.transform, ref best);
            }
        }

        huntTarget = null;
        if (posture == BotPosture.Defensiva || healthPercent < criticalHealth) return;

        float closest = posture == BotPosture.Agressiva ? float.MaxValue : threatDetectionRadius * 1.5f;
        foreach (EnemyController enemy in FindObjectsOfType<EnemyController>())
        {
            float distance = Vector2.Distance(position, enemy.transform.position);
            if (distance < closest)
            {
                closest = distance;
                huntTarget = enemy.transform;
            }
        }
    }

    private void ConsiderPickup(Vector2 position, Transform pickup, ref float best)
    {
        Vector2 target = pickup.position;
        float distance = Vector2.Distance(position, target);
        if (distance >= best || IsOutOfBounds(target) || !IsRouteSafe(position, target)) return;

        best = distance;
        pickupTarget = pickup;
    }

    // Rejeita rotas que cruzam inimigos, explosivos ou áreas de dano
    private bool IsRouteSafe(Vector2 from, Vector2 to)
    {
        Vector2 route = to - from;

        for (int i = 0; i < threatCount; i++)
        {
            Vector2 offset = threats[i].offset;
            float t = route.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(offset, route) / route.sqrMagnitude) : 0f;
            float clearance = threats[i].explosive ? explosiveSafeDistance : 1.5f;
            if ((offset - route * t).magnitude < clearance) return false;
        }

        return !IsHazardous(to) && !IsHazardous(from + route * 0.5f);
    }

    private bool IsHazardous(Vector2 point)
    {
        for (int i = 0; i < hazardCount; i++)
        {
            if (hazards[i] != null && Vector2.Distance(hazards[i].ClosestPoint(point), point) < 0.4f) return true;
        }
        return false;
    }

    // =================================================================
    // DIREÇÃO, OBSTÁCULOS E TRAVAMENTO
    // =================================================================

    /// <summary>
    /// Pontua 16 direções pelo desejo, densidade de inimigos, paredes, limites e áreas de dano.
    /// </summary>
    private Vector2 ChooseDirection(Vector2 position, Vector2 desired, float densityWeight)
    {
        // Parede no caminho: passa a desejar a tangente, mantendo o mesmo lado para não tremer
        RaycastHit2D wall = CastWall(position, desired.normalized, wallProbeDistance);
        if (desired != Vector2.zero && wall.collider != null)
        {
            Vector2 tangent = new Vector2(-wall.normal.y, wall.normal.x);
            float alignment = Vector2.Dot(tangent, desired);
            if (Mathf.Abs(alignment) > 0.3f) wallSide = alignment > 0f ? 1 : -1;
            desired = (tangent * wallSide + wall.normal * 0.3f).normalized;
        }

        Vector2 best = desired;
        float bestScore = float.NegativeInfinity;

        foreach (Vector2 direction in directions)
        {
            float score = Vector2.Dot(direction, desired) + Vector2.Dot(direction, moveInput) * 0.2f;
            Vector2 probe = position + direction * 1.2f;

            for (int i = 0; i < threatCount; i++)
            {
                Threat threat = threats[i];
                float radius = threat.explosive ? explosiveSafeDistance : 1.8f;
                float near = 1f - (threat.offset - direction * 1.2f).magnitude / radius;
                if (near > 0f) score -= near * threat.weight * 1.5f;

                float facing = Vector2.Dot(direction, threat.offset.normalized);
                if (facing > 0f) score -= densityWeight * threat.weight * facing * facing / (1f + threat.distance);
            }

            RaycastHit2D hit = CastWall(position, direction, wallProbeDistance);
            if (hit.collider != null)
            {
                score -= hit.distance < 0.15f ? 4f : (1f - hit.distance / wallProbeDistance) * 1.5f;
            }

            if (IsOutOfBounds(probe)) score -= 3f;
            if (IsHazardous(probe)) score -= 2f;

            // Fugindo, evita se encurralar nos cantos
            if (densityWeight > 1f) score += Vector2.Dot(direction, (mapCenter - position).normalized) * 0.25f;

            if (score > bestScore)
            {
                bestScore = score;
                best = direction;
            }
        }

        return best;
    }

    private RaycastHit2D CastWall(Vector2 position, Vector2 direction, float distance)
    {
        return Physics2D.CircleCast(position, bodyRadius, direction, distance, wallMask);
    }

    private bool IsOutOfBounds(Vector2 point)
    {
        return boundsInitialized &&
               (point.x < minBounds.x || point.x > maxBounds.x || point.y < minBounds.y || point.y > maxBounds.y);
    }

    // Quer andar mas quase não saiu do lugar: impulso lateral com recuo
    private void CheckStuck()
    {
        if (Time.time < nextStuckCheck) return;

        float moved = Vector2.Distance(transform.position, stuckPosition);
        float expected = currentMoveSpeed * stuckCheckInterval;
        stuckPosition = transform.position;
        nextStuckCheck = Time.time + stuckCheckInterval;

        if (moveInput == Vector2.zero || moved > expected * 0.25f) return;

        wallSide = -wallSide;
        orbitSide = -orbitSide;
        Vector2 forward = moveInput.normalized;
        Vector2 lateral = new Vector2(-forward.y, forward.x) * wallSide;

        escapeDirection = -forward;
        foreach (Vector2 option in new[] { lateral - forward * 0.5f, -lateral - forward * 0.5f })
        {
            if (CastWall(transform.position, option.normalized, 1f).collider == null)
            {
                escapeDirection = option.normalized;
                break;
            }
        }

        escapeUntil = Time.time + escapeDuration;
        nextDecisionTime = 0f;
    }

    private void ChooseNewPatrolDirection()
    {
        patrolDirection = Random.insideUnitCircle.normalized;
        patrolTimer = patrolDirectionChangeTime;
    }

    // --- DEBUG VISUAL ---
    void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying) return;

        switch (currentState)
        {
            case BotState.Fugindo: Gizmos.color = Color.red; break;
            case BotState.Atacando: Gizmos.color = Color.yellow; break;
            case BotState.Cacando: Gizmos.color = Color.magenta; break;
            case BotState.Coletando: Gizmos.color = Color.green; break;
            case BotState.Destravando: Gizmos.color = Color.black; break;
            default: Gizmos.color = Color.blue; break;
        }

        Gizmos.DrawWireSphere(transform.position, 0.5f);
        Gizmos.DrawRay(transform.position, moveInput * 2f);
        if (pickupTarget != null) Gizmos.DrawLine(transform.position, pickupTarget.position);
        else if (huntTarget != null) Gizmos.DrawLine(transform.position, huntTarget.position);

        Gizmos.color = Color.gray;
        Gizmos.DrawWireSphere(transform.position, threatDetectionRadius);
        Gizmos.DrawWireSphere(transform.position, surroundRadius);
    }
}
