using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode; // <-- Adicione isto
using UnityEngine.UI;
using TMPro;

public class MapSelectionManager : MonoBehaviour
{
    [Header("Configuração de Dados")]
    [SerializeField] private MapDatabase mapDatabase;

    [Header("Configuração de UI")]
    [SerializeField] private GameObject mapCardPrefab;
    [SerializeField] private Transform cardContainer;

    [Header("Painéis de UI (Todos)")]
    [SerializeField] private GameObject modeSelectionPanel;
    [SerializeField] private GameObject mapSelectionPanel;
    [SerializeField] private GameObject multiplayerPanel;
    [SerializeField] private GameObject lobbyPanel;
    [SerializeField] private GameObject waitingPanel; // <-- Painel "Aguardando..."

    [Header("Managers")]
    [SerializeField] private LobbyManager lobbyManager; // <-- Referência ao Lobby de rede

    void Awake()
    {
        // Tenta encontrar o LobbyManager de rede
        if (lobbyManager == null)
        {
            lobbyManager = FindObjectOfType<LobbyManager>();
        }
    }

    // --- ESTE É O NOVO MÉTODO START() COMBINADO ---
    private InputField ipField;

    void Start()
    {
        CreateLanUI();
        SpaceLobbySlots();

        // 1. Prepara o carrossel (sempre)
        PopulateMapCarousel();

        // 2. Verifica o estado da rede (Lógica do NetworkConnect)
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
        {
            if (NetworkManager.Singleton.IsHost)
            {
                // ESTÁ A VOLTAR COMO HOST
                Debug.Log("MapSelectionManager: Voltando ao Lobby como Host.");
                modeSelectionPanel.SetActive(false);
                mapSelectionPanel.SetActive(false);
                multiplayerPanel.SetActive(false);
                if (waitingPanel != null) waitingPanel.SetActive(false);
                
                lobbyPanel.SetActive(true); // Mostra o Lobby diretamente
            }
            else if (NetworkManager.Singleton.IsClient)
            {
                // ESTÁ A VOLTAR COMO CLIENTE
                Debug.Log("MapSelectionManager: Voltando ao Lobby como Cliente.");
                ShowClientLobby();
            }
        }
        else
        {
            // 3. ESTADO OFFLINE (Lógica do MapSelectionManager original)
            Debug.Log("MapSelectionManager: Iniciando offline.");
            modeSelectionPanel.SetActive(true); // <-- Mostra o painel inicial
            mapSelectionPanel.SetActive(false);
            multiplayerPanel.SetActive(false);
            lobbyPanel.SetActive(false);
            if (waitingPanel != null) waitingPanel.SetActive(false);
        }
    }

    // --- LÓGICA DE BOTÕES (Modo) ---

    public void OnSinglePlayerSelected()
    {
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.SetGameMode(GameMode.SinglePlayer);
        }
        modeSelectionPanel.SetActive(false);
        mapSelectionPanel.SetActive(true);
    }

    public void OnMultiplayerSelected()
    {
        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.SetGameMode(GameMode.Multiplayer);
        }
        modeSelectionPanel.SetActive(false);
        multiplayerPanel.SetActive(true);
    }
    
    // --- LÓGICA DE BOTÕES (Rede - do NetworkConnect) ---
    
    public void OnClickHost()
    {
        if (NetworkManager.Singleton.IsListening)
        {
            // Host que voltou um painel retorna ao lobby; cliente conectando não vira Host
            if (NetworkManager.Singleton.IsHost)
            {
                multiplayerPanel.SetActive(false);
                lobbyPanel.SetActive(true);
            }
            return;
        }

        LanConfig.PrepareHost();
        LanSync.LastError = "";
        if (NetworkManager.Singleton.StartHost())
        {
            multiplayerPanel.SetActive(false);
            lobbyPanel.SetActive(true); 
        }
        else
        {
            Debug.LogError("Falha ao iniciar Host!");
            LanSync.LastError = $"Não foi possível abrir a porta UDP {LanConfig.Port}. Outro Host já está aberto?";
            NetworkManager.Singleton.Shutdown(); 
            multiplayerPanel.SetActive(true);
            lobbyPanel.SetActive(false);
        }
    }
    
    public void OnClickJoin()
    {
        // Um segundo clique durante a tentativa de conexão não pode reiniciá-la
        if (NetworkManager.Singleton.IsListening) return;

        LanSync.LastError = "";
        if (!LanConfig.PrepareClient(ipField != null ? ipField.text : LanConfig.HostIP))
        {
            LanSync.LastError = "IP inválido. Exemplo: 192.168.0.10";
            return;
        }

        if (NetworkManager.Singleton.StartClient())
        {
            // O painel fica até a conexão ser aceita; o Update troca para o lobby
            LanSync.LastError = "Conectando...";
        }
        else
        {
            Debug.LogError("Falha ao conectar como Cliente!");
            NetworkManager.Singleton.Shutdown();
            LanSync.LastError = "Não foi possível iniciar o Cliente. Confira o IP e tente de novo.";
            multiplayerPanel.SetActive(true);
        }
    }

    // Campo de IP, IP do Host e avisos, criados por código para não editar a cena
    private void CreateLanUI()
    {
        var bottom = new Vector2(0.5f, 0f);

        // O painel empilha os filhos: a ordem abaixo é a da tela, antes do botão "Voltar"
        Transform panel = multiplayerPanel.transform;
        int index = Mathf.Max(0, panel.childCount - 1);

        Text label = RuntimeUI.CreateText(panel, "IP do Host (para Entrar):", bottom, Vector2.zero, new Vector2(400, 24));
        ipField = RuntimeUI.CreateInputField(panel, "IP do Host", bottom, Vector2.zero, new Vector2(260, 36));
        ipField.text = LanConfig.HostIP;
        // onEndEdit também dispara ao perder o foco: só o Enter conecta
        ipField.onEndEdit.AddListener(_ =>
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) OnClickJoin();
        });
        Button join = RuntimeUI.CreateButton(panel, "Entrar", bottom, Vector2.zero, new Vector2(160, 30), OnClickJoin);

        label.transform.SetSiblingIndex(index);
        ipField.transform.SetSiblingIndex(index + 1);
        join.transform.SetSiblingIndex(index + 2);

        hostIpText = RuntimeUI.CreateText(lobbyPanel.transform, "", bottom,
            new Vector2(0, 24), new Vector2(600, 24));
        hostIpText.gameObject.AddComponent<LayoutElement>().ignoreLayout = true; // Fica embaixo, fora da pilha

        var canvas = RuntimeUI.CreateCanvas("AvisosLAN", 500, null).transform; // Raiz: aninhado perderia a escala
        errorText = RuntimeUI.CreateText(canvas, "", bottom, new Vector2(0, 4), new Vector2(760, 30));
        errorText.color = new Color(1f, 0.6f, 0.5f);
    }

    // Os slots têm 100 de largura e o texto 200: cada nome invadia o slot vizinho
    private void SpaceLobbySlots()
    {
        const float width = 185f; // 4 slots + espaços cabem nos 800 do canvas

        foreach (SlotUI slot in lobbyPanel.GetComponentsInChildren<SlotUI>(true))
        {
            var rect = (RectTransform)slot.transform;
            rect.sizeDelta = new Vector2(width, rect.sizeDelta.y);

            if (slot.TryGetComponent(out VerticalLayoutGroup column)) column.childAlignment = TextAnchor.UpperCenter;

            if (slot.transform.parent.TryGetComponent(out HorizontalLayoutGroup row))
            {
                row.spacing = 8f;
                row.childForceExpandWidth = false;
                row.childAlignment = TextAnchor.UpperCenter;
            }

            foreach (Transform child in slot.transform)
            {
                if (!child.TryGetComponent(out TMP_Text status)) continue;

                var statusRect = (RectTransform)child;
                statusRect.sizeDelta = new Vector2(width - 8f, statusRect.sizeDelta.y);
                status.enableAutoSizing = true;
                status.fontSizeMin = 11f;
                status.fontSizeMax = 20f;
                status.enableWordWrapping = false;
                status.overflowMode = TextOverflowModes.Ellipsis;
                status.alignment = TextAlignmentOptions.Center;
            }
        }
    }

    private Text hostIpText;
    private Text errorText;

    private void ShowClientLobby()
    {
        modeSelectionPanel.SetActive(false);
        mapSelectionPanel.SetActive(false);
        multiplayerPanel.SetActive(false);
        if (waitingPanel != null) waitingPanel.SetActive(false);
        lobbyPanel.SetActive(true);

        // "Jogar" é do Host; o dono de cada slot já é controlado pelo LobbyManager
        foreach (Button button in lobbyPanel.GetComponentsInChildren<Button>(true))
        {
            if (button.onClick.GetPersistentEventCount() > 0
                && button.onClick.GetPersistentMethodName(0) == nameof(OnStartFromLobbyButtonSelected))
            {
                button.interactable = false;
            }
        }
    }

    void Update()
    {
        NetworkManager network = NetworkManager.Singleton;
        if (LanSync.IsRemoteClient && network.IsConnectedClient && !network.ShutdownInProgress && !lobbyPanel.activeSelf)
        {
            LanSync.LastError = "";
            ShowClientLobby();
        }

        if (errorText != null) errorText.text = LanSync.LastError;

        if (hostIpText != null && hostIpText.text == "" && NetworkManager.Singleton != null
            && NetworkManager.Singleton.IsHost)
        {
            hostIpText.text = $"Seu IP: {LanConfig.LocalIPs()}  (porta {LanConfig.Port})";
        }
    }

    // --- LÓGICA DE BOTÕES (Lobby) ---

// Em MapSelectionManager.cs

    public void OnStartFromLobbyButtonSelected()
    {
        if (LanSync.IsRemoteClient) return; // Só o Host escolhe o mapa

        // --- CÓDIGO DE GARANTIA ---
        // Se a referência do lobbyManager estiver nula (esquecida no Inspector),
        // tenta encontrá-la agora.
        if (lobbyManager == null)
        {
            Debug.LogWarning("[MapSelectionManager] Referência do LobbyManager estava nula, a tentar encontrá-la...");
            lobbyManager = FindObjectOfType<LobbyManager>();
        }
        // --- FIM DO CÓDIGO DE GARANTIA ---


        // Agora tenta guardar os dados
        if (lobbyManager != null)
        {
            Debug.Log("[MapSelectionManager] A chamar CacheLobbyDataForSceneLoad() para guardar skins/bots.");
            lobbyManager.CacheLobbyDataForSceneLoad();
        }
        else
        {
            // Se mesmo assim não encontrou, falha e avisa.
            Debug.LogError("[MapSelectionManager] FALHA CRÍTICA: Não foi possível encontrar o LobbyManager para guardar os dados!");
        }
        
        // (O seu código original)
        lobbyPanel.SetActive(false);
        mapSelectionPanel.SetActive(true);
    }

    // --- LÓGICA DE BOTÕES "VOLTAR" ---

    public void BackToModeSelection()
    {
        multiplayerPanel.SetActive(false);
        mapSelectionPanel.SetActive(false);
        lobbyPanel.SetActive(false);
        modeSelectionPanel.SetActive(true);
    }

    public void BackToMultiplayerPanel()
    {
        if (LanSync.IsRemoteClient)
        {
            NetworkManager.Singleton.Shutdown(); // Libera a vaga no lobby do Host
            LanSync.LastError = "";
        }

        lobbyPanel.SetActive(false);
        multiplayerPanel.SetActive(true);
    }

    // --- O RESTO DO SEU SCRIPT (QuitGame, PopulateMapCarousel, etc.) ---

    public void QuitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
    }
    
    private void PopulateMapCarousel()
    {
        // Limpa qualquer UI antiga
        foreach (Transform child in cardContainer)
        {
            Destroy(child.gameObject);
        }

        foreach (var entry in mapDatabase.maps)
        {
            // 1. Cria o objeto MapData (temporário) para a carta
            MapData mapData = ScriptableObject.CreateInstance<MapData>();
            mapData.mapName = entry.mapName;
            mapData.gameScenePath = entry.scenePath;
            mapData.mapSprite = entry.mapImage;
            
            // 2. Instancia a carta de UI
            GameObject cardInstance = Instantiate(mapCardPrefab, cardContainer);
            
            // 3. Configura o cartão
            MapSelectorUI cardUI = cardInstance.GetComponent<MapSelectorUI>();
            if (cardUI != null)
            {
                cardUI.Setup(mapData);
            }
            else
            {
                Debug.LogError("O Prefab do Map Card não tem o script MapSelectorUI!");
            }
        }
    }

    // Função para ser ligada ao botão "Voltar" (Opcional)
    public void BackToMainMenu()
    {
        SceneManager.LoadScene("MainMenu"); // Altere para o nome da sua cena de menu
    }
}