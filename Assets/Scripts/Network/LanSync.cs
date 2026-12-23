using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Sincronização mínima da partida em LAN, por mensagens nomeadas do Netcode.
/// O Host é a autoridade de ondas, vida, chefes e moedas; cada cliente manda só a própria
/// posição, os atributos comprados na loja, quanto já gastou e o dano que causou.
/// Vive no objeto do NetworkManager (adicionado pelo ConnectionManager).
/// </summary>
public class LanSync : MonoBehaviour
{
    private const string MSG_SNAPSHOT = "pm.snap";
    private const string MSG_INPUT = "pm.input";
    private const string MSG_DAMAGE = "pm.dmg";
    private const string MSG_FX = "pm.fx";

    private const float SEND_INTERVAL = 0.05f;
    private const float SNAP_DISTANCE = 2f; // Acima disso é teleporte, não interpola

    private enum Fx : byte { Shot, Coin, Pickup, DeathZone }

    public static LanSync Instance { get; private set; }

    /// <summary>Verdadeiro numa máquina conectada que não é o Host.</summary>
    public static bool IsRemoteClient
    {
        get
        {
            NetworkManager network = NetworkManager.Singleton;
            return network != null && network.IsListening && !network.IsServer;
        }
    }

    /// <summary>Aviso para o menu (conexão recusada, perdida etc.).</summary>
    public static string LastError { get; set; } = "";

    /// <summary>Ligado enquanto o cliente cria o projétil que o Host mandou mostrar.</summary>
    public static bool SpawningRemoteShot { get; private set; }

    private static bool IsHosting
    {
        get
        {
            NetworkManager network = NetworkManager.Singleton;
            return network != null && network.IsListening && network.IsServer;
        }
    }

    private CustomMessagingManager registered;
    private NetworkSceneManager trackedSceneManager;
    private float nextSend;

    // Host: cena que cada cliente terminou de carregar
    private readonly Dictionary<ulong, string> loadedScenes = new Dictionary<ulong, string>();

    // Posições recebidas de agentes controlados por outra máquina
    private readonly Dictionary<AgentManager, Vector2> remotePositions = new Dictionary<AgentManager, Vector2>();
    private AgentManager[] agents = new AgentManager[0];
    private float nextAgentSearch;

    // Estado recebido do Host
    private int waveSerial = -1;
    private bool waveRunning;
    private int waveRemaining;
    private int waveTotal;
    private float waveElapsed;
    private bool shopOpen;
    private bool matchOver;
    private readonly Dictionary<string, Vector2> bossHealth = new Dictionary<string, Vector2>();
    private readonly HashSet<string> trackedBosses = new HashSet<string>();
    private readonly List<PlayerHUDUI.BossState> hostBosses = new List<PlayerHUDUI.BossState>();

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        NetworkManager network = NetworkManager.Singleton;
        if (network != null) network.OnClientDisconnectCallback -= OnClientDisconnect;
        Instance = null;
    }

    private void Start()
    {
        NetworkManager.Singleton.OnClientDisconnectCallback += OnClientDisconnect;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        remotePositions.Clear();
        agents = new AgentManager[0];
        nextAgentSearch = 0f;
        waveSerial = -1;
        waveRunning = shopOpen = matchOver = false;
        bossHealth.Clear();
        trackedBosses.Clear(); // O HUD anterior levou as barras junto
        if (IsRemoteClient) Time.timeScale = 1f; // A loja ou o fim de jogo podem ter pausado
    }

    // ==================== Carregamento de cena e desconexão ====================

    /// <summary>
    /// Sai da sessão por vontade própria. No Host, tira a sala da lista e derruba a partida.
    /// </summary>
    public static void EndSession()
    {
        NetworkManager network = NetworkManager.Singleton;
        if (network == null || !network.IsListening) return;

        if (network.IsHost)
        {
            if (LanDiscovery.Instance != null) LanDiscovery.Instance.StopAnnouncing();
            if (GameManager.Instance != null)
            {
                // A próxima sala começa vazia
                GameManager.Instance.LastLobbySlotStates = null;
                GameManager.Instance.LastLobbySkinIDs = null;
                GameManager.Instance.LastLobbyClientIds = null;
            }
        }

        LastError = "";
        network.Shutdown();
    }

    /// <summary>Encerra a sessão e recarrega o menu inicial.</summary>
    public void LeaveToMenu()
    {
        EndSession();
        StartCoroutine(ReturnToMenu());
    }

    /// <summary>(Host) Todos os clientes conectados já estão na cena atual?</summary>
    public bool AllClientsLoaded()
    {
        NetworkManager network = NetworkManager.Singleton;
        string scene = SceneManager.GetActiveScene().name;
        foreach (ulong id in network.ConnectedClientsIds)
        {
            if (id == network.LocalClientId) continue;
            if (!loadedScenes.TryGetValue(id, out string loaded) || loaded != scene) return false;
        }
        return true;
    }

    private void OnLoadStarted(ulong clientId, string sceneName, LoadSceneMode mode, AsyncOperation operation) =>
        loadedScenes.Clear(); // Reiniciar a mesma cena exige esperar de novo

    private void OnLoadComplete(ulong clientId, string sceneName, LoadSceneMode mode) =>
        loadedScenes[clientId] = sceneName;

    private void OnClientDisconnect(ulong clientId)
    {
        NetworkManager network = NetworkManager.Singleton;
        if (network.ShutdownInProgress) return; // Saída voluntária: não é erro

        if (network.IsServer)
        {
            loadedScenes.Remove(clientId);
            if (clientId != network.LocalClientId) StartCoroutine(CheckTeamAfterLeave());
            return;
        }

        string reason = network.DisconnectReason;
        LastError = !string.IsNullOrEmpty(reason) ? reason
            : network.IsConnectedClient ? "Conexão com o Host perdida."
            : "Não foi possível conectar. Confira o IP, se o Host está aberto e o firewall (UDP 7777).";
        StartCoroutine(ReturnToMenu());
    }

    // Quem saiu pode ter sido o último vivo
    private IEnumerator CheckTeamAfterLeave()
    {
        yield return null;
        if (PlayerManager.Instance != null) PlayerManager.Instance.CheckForAllPlayersDead();
    }

    private IEnumerator ReturnToMenu()
    {
        NetworkManager network = NetworkManager.Singleton;
        network.Shutdown();
        while (network.ShutdownInProgress) yield return null;
        Time.timeScale = 1f;
        SceneManager.LoadScene(LanConfig.MenuScene); // Recarrega o menu mesmo se a falha foi nele
    }

    // ==================== Ciclo ====================

    private void Update()
    {
        NetworkManager network = NetworkManager.Singleton;
        if (network == null || !network.IsListening)
        {
            registered = null;
            trackedSceneManager = null;
            return;
        }

        Register(network);
        InterpolateRemoteAgents();

        if (Time.unscaledTime < nextSend) return; // Tempo real: a loja pausa o jogo
        nextSend = Time.unscaledTime + SEND_INTERVAL;

        if (network.IsServer) SendSnapshot(network);
        else if (network.IsConnectedClient) SendInput(network);
    }

    private void Register(NetworkManager network)
    {
        if (network.CustomMessagingManager != null && registered != network.CustomMessagingManager)
        {
            registered = network.CustomMessagingManager;
            registered.RegisterNamedMessageHandler(MSG_SNAPSHOT, OnSnapshot);
            registered.RegisterNamedMessageHandler(MSG_INPUT, OnInput);
            registered.RegisterNamedMessageHandler(MSG_DAMAGE, OnDamage);
            registered.RegisterNamedMessageHandler(MSG_FX, OnFx);
        }

        if (network.IsServer && network.SceneManager != null && trackedSceneManager != network.SceneManager)
        {
            trackedSceneManager = network.SceneManager;
            loadedScenes.Clear();
            trackedSceneManager.OnLoad += OnLoadStarted;
            trackedSceneManager.OnLoadComplete += OnLoadComplete;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            lastTick = int.MinValue;
            network.NetworkTickSystem.Tick += CheckRepeatedTick;
#endif
        }
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private int lastTick;

    // Diagnóstico do [NT TICK DUPLICATE]: diz se o próprio Netcode está repetindo um tick
    private void CheckRepeatedTick()
    {
        int tick = NetworkManager.Singleton.ServerTime.Tick;
        if (tick <= lastTick)
        {
            Debug.LogWarning($"[LanSync] Tick de rede repetido: {tick} depois de {lastTick} (quadro {Time.frameCount}).");
        }
        lastTick = tick;
    }
#endif

    private AgentManager[] Agents()
    {
        if (Time.unscaledTime >= nextAgentSearch)
        {
            nextAgentSearch = Time.unscaledTime + 0.5f;
            agents = FindObjectsOfType<AgentManager>(true); // Inclui os mortos (desativados)
        }
        return agents;
    }

    private void InterpolateRemoteAgents()
    {
        if (GamePause.IsPaused && IsHosting) return;

        float blend = 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime);
        foreach (var pair in remotePositions)
        {
            AgentManager agent = pair.Key;
            if (agent == null || !agent.gameObject.activeInHierarchy) continue;

            Vector2 current = agent.transform.position;
            bool far = (pair.Value - current).sqrMagnitude > SNAP_DISTANCE * SNAP_DISTANCE;
            agent.MoveTo(far ? pair.Value : Vector2.Lerp(current, pair.Value, blend));
        }
    }

    private static bool TryGetSpawned(ulong id, out NetworkObject netObj) =>
        NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out netObj) && netObj != null;

    // ==================== Host -> clientes ====================

    private void SendSnapshot(NetworkManager network)
    {
        if (network.ConnectedClientsIds.Count <= 1) return;
        if (SceneManager.GetActiveScene().name == LanConfig.MenuScene) return;

        var waves = WaveManager.Current;
        int remaining = -1, total = 0;
        float elapsed = 0f;
        bool running = waves != null && waves.TryGetWaveProgress(out remaining, out total, out elapsed);

        PlayerHUDUI.CopyBosses(hostBosses);
        AgentManager[] team = Agents();

        using (var writer = new FastBufferWriter(1100, Allocator.Temp, 8192))
        {
            writer.WriteValueSafe(WaveManager.Serial);
            writer.WriteValueSafe(new FixedString64Bytes(WaveManager.CurrentWaveName));
            writer.WriteValueSafe(running);
            writer.WriteValueSafe(remaining);
            writer.WriteValueSafe(total);
            writer.WriteValueSafe(elapsed);
            writer.WriteValueSafe(UpgradeManager.IsShopOpen);
            writer.WriteValueSafe(GameManager.Instance != null && GameManager.Instance.IsGameOver);
            writer.WriteValueSafe(GamePause.IsPaused);

            writer.WriteValueSafe((byte)hostBosses.Count);
            foreach (var boss in hostBosses)
            {
                writer.WriteValueSafe(new FixedString64Bytes(boss.name));
                writer.WriteValueSafe(boss.current);
                writer.WriteValueSafe(boss.max);
            }

            int count = 0;
            foreach (AgentManager agent in team)
            {
                if (agent != null && agent.IsSpawned) count++;
            }
            writer.WriteValueSafe((byte)count);

            foreach (AgentManager agent in team)
            {
                if (agent == null || !agent.IsSpawned) continue;

                var health = agent.GetComponent<HealthSystem>();
                var wallet = agent.GetComponent<PlayerWallet>();
                writer.WriteValueSafe(agent.NetworkObjectId);
                writer.WriteValueSafe((Vector2)agent.transform.position);
                writer.WriteValueSafe((Vector2)agent.RoundStartPosition);
                writer.WriteValueSafe(health.CurrentHealth);
                writer.WriteValueSafe(health.MaxHealth);
                writer.WriteValueSafe(agent.gameObject.activeSelf);
                writer.WriteValueSafe(wallet != null ? wallet.CurrentMoney : 0);
                writer.WriteValueSafe(wallet != null ? wallet.TotalSpent : 0);
            }

            network.CustomMessagingManager.SendNamedMessageToAll(MSG_SNAPSHOT, writer,
                NetworkDelivery.ReliableFragmentedSequenced);
        }
    }

    private void OnSnapshot(ulong sender, FastBufferReader reader)
    {
        NetworkManager network = NetworkManager.Singleton;
        if (network.IsServer) return; // SendNamedMessageToAll também entrega ao próprio Host
        if (SceneManager.GetActiveScene().name == LanConfig.MenuScene) return;

        reader.ReadValueSafe(out int serial);
        reader.ReadValueSafe(out FixedString64Bytes waveName);
        reader.ReadValueSafe(out waveRunning);
        reader.ReadValueSafe(out waveRemaining);
        reader.ReadValueSafe(out waveTotal);
        reader.ReadValueSafe(out waveElapsed);
        reader.ReadValueSafe(out bool hostShop);
        reader.ReadValueSafe(out bool hostMatchOver);
        reader.ReadValueSafe(out bool hostPaused);

        ReadBosses(reader);

        bool newWave = serial != waveSerial;
        waveSerial = serial;

        reader.ReadValueSafe(out byte count);
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out ulong id);
            reader.ReadValueSafe(out Vector2 position);
            reader.ReadValueSafe(out Vector2 spawn);
            reader.ReadValueSafe(out float health);
            reader.ReadValueSafe(out float maxHealth);
            reader.ReadValueSafe(out bool alive);
            reader.ReadValueSafe(out int money);
            reader.ReadValueSafe(out int spentAck);

            if (!TryGetSpawned(id, out NetworkObject netObj) || !netObj.TryGetComponent(out AgentManager agent))
            {
                continue;
            }
            ApplyAgent(agent, position, spawn, health, maxHealth, alive, money, spentAck, newWave);
        }

        // Se o meu agente ainda não chegou, o reset desta onda é repetido no próximo pacote
        if (newWave && network.LocalClient?.PlayerObject == null) waveSerial = -1;

        if (newWave && waveSerial == serial && waveName.Length > 0)
        {
            var hud = FindObjectOfType<PlayerHUDUI>();
            if (hud != null) hud.UpdateWaveCounter(waveName.ToString());
        }

        // Despausa antes e pausa depois: assim o pause guarda o timeScale já atualizado pela loja
        if (!hostPaused) GamePause.Set(false);
        ApplyMatchState(hostShop, hostMatchOver);
        if (hostPaused) GamePause.Set(true);
    }

    private void ApplyAgent(AgentManager agent, Vector2 position, Vector2 spawn, float health, float maxHealth,
        bool alive, int money, int spentAck, bool newWave)
    {
        bool mine = agent.IsOwner && !agent.IsPlayerBot();
        var hs = agent.GetComponent<HealthSystem>();

        // O máximo do meu agente é calculado aqui (upgrades); o Host só repete o que recebeu
        hs.ApplyNetworkState(health, mine ? hs.MaxHealth : maxHealth, alive);

        if (newWave)
        {
            agent.ResetToSpawn(spawn);
            remotePositions.Remove(agent);
        }
        else if (!mine)
        {
            remotePositions[agent] = position;
        }

        if (mine)
        {
            var wallet = agent.GetComponent<PlayerWallet>();
            // Desconta as compras que o Host ainda não recebeu
            if (wallet != null) wallet.SyncMoney(money - (wallet.TotalSpent - spentAck));
        }
        else if (alive)
        {
            var spawner = FindObjectOfType<GameSceneManager>();
            if (spawner != null) spawner.EnsureHealthBarFor(hs);
        }
    }

    private void ReadBosses(FastBufferReader reader)
    {
        bool hadWall = bossHealth.TryGetValue(PlayerHUDUI.WallBossName, out _);
        bossHealth.Clear();

        reader.ReadValueSafe(out byte count);
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out FixedString64Bytes name);
            reader.ReadValueSafe(out float current);
            reader.ReadValueSafe(out float max);
            bossHealth[name.ToString()] = new Vector2(current, max);
        }

        trackedBosses.RemoveWhere(name => !bossHealth.ContainsKey(name)); // A barra some sozinha
        foreach (string name in bossHealth.Keys)
        {
            if (!trackedBosses.Add(name)) continue;

            string key = name;
            PlayerHUDUI.TrackBoss(this, key,
                () => bossHealth.TryGetValue(key, out Vector2 v) ? v.x : 0f,
                () => bossHealth.TryGetValue(key, out Vector2 v) ? v.y : 1f);
        }

        // As paredes são filhas do mesmo NetworkObject: destruí-las no Host não replica
        if (hadWall && !bossHealth.ContainsKey(PlayerHUDUI.WallBossName))
        {
            foreach (WallBossController wall in FindObjectsOfType<WallBossController>()) wall.DefeatWall();
        }
    }

    private void ApplyMatchState(bool hostShop, bool hostMatchOver)
    {
        if (UpgradeManager.Instance != null)
        {
            if (hostShop && !shopOpen) { UpgradeManager.Instance.ShowUpgradeScreen(); shopOpen = true; }
            else if (!hostShop && shopOpen)
            {
                if (UpgradeManager.IsShopOpen) UpgradeManager.Instance.CloseShop(); // O Host seguiu em frente
                shopOpen = false;
            }
        }

        if (hostMatchOver != matchOver)
        {
            matchOver = hostMatchOver;
            Time.timeScale = matchOver ? 0f : 1f;
        }
    }

    /// <summary>Progresso da onda visto pelo cliente.</summary>
    public bool TryGetWaveProgress(out int remaining, out int total, out float elapsed)
    {
        remaining = waveRemaining;
        total = waveTotal;
        elapsed = waveElapsed;
        return waveRunning;
    }

    // ==================== Cliente -> Host ====================

    private void SendInput(NetworkManager network)
    {
        NetworkObject mine = network.LocalClient?.PlayerObject;
        if (mine == null || waveSerial < 0 || !mine.TryGetComponent(out AgentManager agent)) return;

        var health = agent.GetComponent<HealthSystem>();
        var wallet = agent.GetComponent<PlayerWallet>();

        using (var writer = new FastBufferWriter(64, Allocator.Temp))
        {
            writer.WriteValueSafe(mine.NetworkObjectId);
            writer.WriteValueSafe(waveSerial);
            writer.WriteValueSafe((Vector2)agent.transform.position);
            writer.WriteValueSafe(health.MaxHealth);
            writer.WriteValueSafe(health.regenRate);
            writer.WriteValueSafe(health.damageCooldown);
            writer.WriteValueSafe(wallet != null ? wallet.TotalSpent : 0);
            network.CustomMessagingManager.SendNamedMessage(MSG_INPUT, NetworkManager.ServerClientId, writer,
                NetworkDelivery.ReliableSequenced);
        }
    }

    private void OnInput(ulong sender, FastBufferReader reader)
    {
        if (!IsHosting) return;

        reader.ReadValueSafe(out ulong id);
        reader.ReadValueSafe(out int serial);
        reader.ReadValueSafe(out Vector2 position);
        reader.ReadValueSafe(out float maxHealth);
        reader.ReadValueSafe(out float regenRate);
        reader.ReadValueSafe(out float damageCooldown);
        reader.ReadValueSafe(out int totalSpent);

        // Cada cliente só mexe no próprio agente
        if (!TryGetSpawned(id, out NetworkObject netObj) || netObj.OwnerClientId != sender
            || !netObj.IsPlayerObject || !netObj.TryGetComponent(out AgentManager agent)) return;

        var health = agent.GetComponent<HealthSystem>();
        health.ApplyRemoteStats(maxHealth, regenRate, damageCooldown);
        if (agent.TryGetComponent(out PlayerWallet wallet)) wallet.ApplyRemoteSpend(totalSpent);

        // Posição de antes da troca de onda desfaria o reset de spawn
        if (serial == WaveManager.Serial && !GamePause.IsPaused) remotePositions[agent] = position;
    }

    /// <summary>Descarta a posição recebida, usado quando o Host reposiciona o agente.</summary>
    public void ForgetPosition(AgentManager agent) => remotePositions.Remove(agent);

    /// <summary>(Cliente) Avisa o Host do dano que as minhas armas causaram.</summary>
    public void SendDamage(HealthSystem target, float amount)
    {
        var netObj = target.GetComponentInParent<NetworkObject>();
        if (netObj == null || !netObj.IsSpawned) return;

        int index = System.Array.IndexOf(netObj.GetComponentsInChildren<HealthSystem>(true), target);
        using (var writer = new FastBufferWriter(32, Allocator.Temp))
        {
            writer.WriteValueSafe(netObj.NetworkObjectId);
            writer.WriteValueSafe(index);
            writer.WriteValueSafe(amount);
            NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(MSG_DAMAGE,
                NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
        }
    }

    private void OnDamage(ulong sender, FastBufferReader reader)
    {
        if (!IsHosting || GamePause.IsPaused) return;

        reader.ReadValueSafe(out ulong id);
        reader.ReadValueSafe(out int index);
        reader.ReadValueSafe(out float amount);
        if (amount <= 0f || !TryGetSpawned(id, out NetworkObject netObj)) return;
        if (netObj.GetComponent<PlayerTargetable>() != null) return; // Sem fogo amigo

        HealthSystem[] parts = netObj.GetComponentsInChildren<HealthSystem>(true);
        if (index < 0 || index >= parts.Length) return;

        NetworkObject shooter = NetworkManager.Singleton.ConnectedClients.TryGetValue(sender, out var client)
            ? client.PlayerObject : null;
        MatchStats.Attacker = shooter != null ? shooter.GetComponent<AgentManager>() : null;
        parts[index].TakeDamage(new DamageInfo(amount, DamageType.Standard));
        MatchStats.Attacker = null;
    }

    // ==================== Efeitos que só existem no Host ====================

    public static void SendShot(EnemyShooter shooter, Vector3 position, Quaternion rotation, float speed, float lifetime)
    {
        var netObj = shooter.GetComponentInParent<NetworkObject>();
        if (netObj == null) return;
        int index = System.Array.IndexOf(netObj.GetComponentsInChildren<EnemyShooter>(true), shooter);
        SendFx(Fx.Shot, netObj, index, position, rotation.eulerAngles.z, speed, lifetime);
    }

    public static void SendCoin(LootDropper dropper, int lootIndex)
    {
        var netObj = dropper.GetComponentInParent<NetworkObject>();
        if (netObj != null) SendFx(Fx.Coin, netObj, lootIndex, dropper.transform.position);
    }

    public static void SendDeathZone(EnemyController enemy)
    {
        var netObj = enemy.GetComponent<NetworkObject>();
        if (netObj != null) SendFx(Fx.DeathZone, netObj, 0, enemy.transform.position);
    }

    public static void SendPickup(Vector3 position) => SendFx(Fx.Pickup, null, 0, position);

    private static void SendFx(Fx type, NetworkObject source, int index, Vector3 position,
        float angle = 0f, float speed = 0f, float lifetime = 0f)
    {
        if (!IsHosting || NetworkManager.Singleton.ConnectedClientsIds.Count <= 1) return;

        using (var writer = new FastBufferWriter(64, Allocator.Temp))
        {
            writer.WriteValueSafe((byte)type);
            writer.WriteValueSafe(source != null ? source.NetworkObjectId : 0UL);
            writer.WriteValueSafe(index);
            writer.WriteValueSafe(position);
            writer.WriteValueSafe(angle);
            writer.WriteValueSafe(speed);
            writer.WriteValueSafe(lifetime);
            NetworkManager.Singleton.CustomMessagingManager.SendNamedMessageToAll(MSG_FX, writer,
                NetworkDelivery.ReliableSequenced);
        }
    }

    private void OnFx(ulong sender, FastBufferReader reader)
    {
        if (NetworkManager.Singleton.IsServer) return;

        reader.ReadValueSafe(out byte type);
        reader.ReadValueSafe(out ulong id);
        reader.ReadValueSafe(out int index);
        reader.ReadValueSafe(out Vector3 position);
        reader.ReadValueSafe(out float angle);
        reader.ReadValueSafe(out float speed);
        reader.ReadValueSafe(out float lifetime);

        if ((Fx)type == Fx.Pickup)
        {
            var pickups = FindObjectOfType<HealthPickupSpawner>();
            if (pickups != null) pickups.SpawnAt(position);
            return;
        }

        if (!TryGetSpawned(id, out NetworkObject source)) return;

        switch ((Fx)type)
        {
            case Fx.Shot:
                EnemyShooter[] shooters = source.GetComponentsInChildren<EnemyShooter>(true);
                if (index < 0 || index >= shooters.Length) return;
                SpawningRemoteShot = true;
                // Dano 0: quem tira vida é o Host
                shooters[index].InstantiateProjectile(position, Quaternion.Euler(0f, 0f, angle), 0f, speed, lifetime);
                SpawningRemoteShot = false;
                break;

            case Fx.Coin:
                var dropper = source.GetComponentInChildren<LootDropper>(true);
                if (dropper != null && index >= 0 && index < dropper.lootTable.Count)
                {
                    Instantiate(dropper.lootTable[index].coinPrefab, position, Quaternion.identity);
                }
                break;

            case Fx.DeathZone:
                if (source.TryGetComponent(out EnemyController enemy)) enemy.SpawnDeathPayload(position);
                break;
        }
    }
}
