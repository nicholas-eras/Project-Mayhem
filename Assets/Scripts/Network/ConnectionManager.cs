using UnityEngine;
using Unity.Netcode;
using UnityEngine.SceneManagement;

public class ConnectionManager : MonoBehaviour
{
    private NetworkManager manager;

    void Start()
    {
        manager = GetComponent<NetworkManager>();
        if (manager == null)
        {
            Debug.LogError("Este script precisa estar no mesmo objeto do NetworkManager!");
            return;
        }
        
        // "Escuta" o evento de um novo cliente tentando se conectar
        manager.ConnectionApprovalCallback += ApproveConnection;

        if (GetComponent<LanSync>() == null) gameObject.AddComponent<LanSync>();
        if (GetComponent<LanDiscovery>() == null) gameObject.AddComponent<LanDiscovery>();
    }

    private void ApproveConnection(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        // Esta função é chamada no Host sempre que um Cliente tenta entrar.

        string refusal = request.ClientNetworkId == NetworkManager.ServerClientId ? null : RefusalReason();

        response.Approved = refusal == null;
        response.Reason = refusal; // O cliente lê em NetworkManager.DisconnectReason
        response.CreatePlayerObject = false;  // NÃO, não crie o 'Player Prefab' ainda!
                                            // Nós vamos spawná-lo manualmente DEPOIS que a cena do jogo carregar.
        
        response.Pending = false;       // Finaliza a aprovação.
    }

    private string RefusalReason()
    {
        if (SceneManager.GetActiveScene().name != LanConfig.MenuScene)
        {
            return "Partida em andamento. Entre quando o Host voltar ao lobby.";
        }

        bool full = manager.ConnectedClientsIds.Count >= LanConfig.MaxPlayers
            || (LobbyManager.Instance != null && LobbyManager.Instance.IsSpawned && !LobbyManager.Instance.HasFreeSlot);
        return full ? "Lobby cheio (4 jogadores e bots)." : null;
    }
}