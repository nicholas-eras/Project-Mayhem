using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Estatísticas da partida por slot, contadas só onde a vida e as moedas são decididas
/// (Host ou modo offline). Zeram a cada cena carregada: nova partida, reinício ou lobby.
/// </summary>
public static class MatchStats
{
    public const int Slots = 4;

    public struct Row : INetworkSerializeByMemcpy
    {
        public bool present;
        public bool isBot;
        public ulong ownerClientId;
        public float damageDealt;
        public float damageTaken;
        public float healing;
        public float bossDamage;
        public int moneyEarned;
        public int kills;
        public int deaths;
    }

    private static readonly Row[] rows = new Row[Slots];
    private static int bossWave = -1;

    /// <summary>Quem está causando o dano que será aplicado agora.</summary>
    public static AgentManager Attacker { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Reset();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Reset();

    private static void Reset()
    {
        System.Array.Clear(rows, 0, rows.Length);
        bossWave = -1;
        Attacker = null;
    }

    private static bool Recording => !LanSync.IsRemoteClient;

    // Índice da linha do agente, registrando quem ele é; -1 se não houver agente
    private static int IndexOf(Component agentObject)
    {
        if (agentObject == null || !agentObject.TryGetComponent(out AgentManager agent)) return -1;

        int i = Mathf.Clamp(agent.Slot, 0, Slots - 1);
        rows[i].present = true;
        rows[i].isBot = agent.IsPlayerBot();
        rows[i].ownerClientId = agent.IsSpawned ? agent.OwnerClientId : 0;
        return i;
    }

    /// <summary>Vida realmente perdida por um jogador, bot ou inimigo.</summary>
    public static void Damage(HealthSystem target, float amount, bool killed, bool boss)
    {
        if (!Recording || amount <= 0f) return;

        if (target.GetComponent<PlayerTargetable>() != null)
        {
            int taken = IndexOf(target);
            if (taken >= 0) rows[taken].damageTaken += amount;
            return;
        }

        int i = IndexOf(Attacker);
        if (i < 0) return; // Dano de ambiente

        rows[i].damageDealt += amount;
        if (killed) rows[i].kills++;
        if (!boss) return;

        if (bossWave != WaveManager.Serial) // Chefe novo: só o último conta
        {
            bossWave = WaveManager.Serial;
            for (int r = 0; r < Slots; r++) rows[r].bossDamage = 0f;
        }
        rows[i].bossDamage += amount;
    }

    public static void Healed(HealthSystem target, float amount)
    {
        if (!Recording || amount <= 0f) return;
        int i = IndexOf(target);
        if (i >= 0) rows[i].healing += amount;
    }

    public static void Died(HealthSystem target)
    {
        if (!Recording) return;
        int i = IndexOf(target);
        if (i >= 0) rows[i].deaths++;
    }

    public static void Earned(PlayerWallet wallet, int amount)
    {
        if (!Recording) return;
        int i = IndexOf(wallet);
        if (i >= 0) rows[i].moneyEarned += amount;
    }

    /// <summary>Fecha o resumo e mostra em todas as máquinas. returnSeconds 0 = sem volta automática.</summary>
    public static void Publish(bool victory, int returnSeconds)
    {
        // Quem não fez nada também aparece
        foreach (AgentManager agent in Object.FindObjectsOfType<AgentManager>(true)) IndexOf(agent);
        Row[] summary = (Row[])rows.Clone();

        NetworkManager network = NetworkManager.Singleton;
        if (network != null && network.IsListening && network.IsServer)
        {
            NetworkObject host = network.LocalClient?.PlayerObject;
            if (host != null && host.TryGetComponent(out AgentManager sender))
            {
                sender.ShowMatchStatsClientRpc(summary, victory, returnSeconds);
                return;
            }
        }
        MatchStatsUI.Show(summary, victory, returnSeconds);
    }
}
