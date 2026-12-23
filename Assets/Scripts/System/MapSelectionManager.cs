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
        RuntimeUI.AdaptCanvas(lobbyPanel.transform.root.GetComponent<CanvasScaler>());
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
        // Encerramento em andamento ou cliente conectando
        if (NetworkManager.Singleton.IsListening || NetworkManager.Singleton.ShutdownInProgress) return;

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
        if (NetworkManager.Singleton.IsListening || NetworkManager.Singleton.ShutdownInProgress) return;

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
        }
    }

    // Campo de IP, IP do Host e avisos, criados por código para não editar a cena
    private void CreateLanUI()
    {
        var bottom = new Vector2(0.5f, 0f);

        CreateMultiplayerButtons();
        CreateJoinScreen(bottom);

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

    // "Hospedar" vira "Criar sala" e ganha ao lado o "Entrar em sala", com a mesma aparência
    private void CreateMultiplayerButtons()
    {
        foreach (Button host in multiplayerPanel.GetComponentsInChildren<Button>(true))
        {
            if (host.onClick.GetPersistentEventCount() == 0
                || host.onClick.GetPersistentMethodName(0) != nameof(OnClickHost)) continue;

            Button join = Instantiate(host, host.transform.parent);
            join.onClick = new Button.ButtonClickedEvent(); // Descarta o OnClickHost copiado
            join.onClick.AddListener(ShowJoinScreen);
            join.transform.SetSiblingIndex(host.transform.GetSiblingIndex() + 1);
            SetLabel(host, "Criar sala");
            SetLabel(join, "Entrar em sala");
            return;
        }
        Debug.LogError("[MapSelectionManager] Botão com OnClickHost não encontrado no painel multiplayer.");
    }

    private static void SetLabel(Button button, string text)
    {
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label == null) return;
        label.text = text;
        label.enableAutoSizing = true;
        label.fontSizeMin = 12f;
        label.fontSizeMax = 24f;
    }

    // Lista de salas em cima, IP manual e "Voltar" embaixo
    private void CreateJoinScreen(Vector2 bottom)
    {
        joinPanel = new GameObject("JoinPanel", typeof(RectTransform));
        var rect = (RectTransform)joinPanel.transform;
        rect.SetParent(multiplayerPanel.transform.parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;

        roomList = new GameObject("Salas", typeof(RectTransform)).GetComponent<RectTransform>();
        roomList.SetParent(rect, false);
        RuntimeUI.Place(roomList, new Vector2(0.5f, 1f), new Vector2(0, -16), new Vector2(440, 120));

        RuntimeUI.CreateText(rect, "Ou digite o IP do Host:", bottom, new Vector2(0, 162), new Vector2(400, 24));
        ipField = RuntimeUI.CreateInputField(rect, "IP do Host", bottom, new Vector2(0, 122), new Vector2(260, 36));
        ipField.text = LanConfig.HostIP;
        // onEndEdit também dispara ao perder o foco: só o Enter conecta
        ipField.onEndEdit.AddListener(_ =>
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) OnClickJoin();
        });
        RuntimeUI.CreateButton(rect, "Entrar", bottom, new Vector2(0, 84), new Vector2(160, 32), OnClickJoin);
        RuntimeUI.CreateButton(rect, "Voltar", bottom, new Vector2(0, 46), new Vector2(160, 32), BackFromJoinScreen);

        joinPanel.SetActive(false);
    }

    private void ShowJoinScreen()
    {
        LanSync.LastError = "";
        multiplayerPanel.SetActive(false);
        joinPanel.SetActive(true);
    }

    private void BackFromJoinScreen()
    {
        LanSync.EndSession(); // Cancela uma conexão em andamento
        LanSync.LastError = "";
        joinPanel.SetActive(false);
        multiplayerPanel.SetActive(true);
    }

    private GameObject joinPanel;
    private Text hostIpText;
    private Text errorText;
    private RectTransform roomList;
    private int roomListVersion = -1;

    private const int MAX_ROOMS_SHOWN = 3; // O que cabe acima dos botões

    private void RefreshRoomList()
    {
        LanDiscovery discovery = LanDiscovery.Instance;
        LanDiscovery.Browsing = joinPanel != null && joinPanel.activeInHierarchy;
        if (discovery == null || roomList == null || discovery.Version == roomListVersion) return;
        roomListVersion = discovery.Version;

        foreach (Transform child in roomList) Destroy(child.gameObject);

        var top = new Vector2(0.5f, 1f);
        int count = discovery.Rooms.Count;
        string title = count == 0 ? "Procurando salas na rede..."
            : count > MAX_ROOMS_SHOWN ? $"Salas na rede ({count}, mostrando {MAX_ROOMS_SHOWN}):" : "Salas na rede:";
        RuntimeUI.CreateText(roomList, title, top, Vector2.zero, new Vector2(440, 22));

        for (int i = 0; i < count && i < MAX_ROOMS_SHOWN; i++)
        {
            LanDiscovery.Room room = discovery.Rooms[i];
            float y = -26f - 32f * i;

            Text label = RuntimeUI.CreateText(roomList, $"{room.Name}  {room.Players}/{room.MaxPlayers}  {room.Address}",
                new Vector2(0f, 1f), new Vector2(0, y), new Vector2(330, 28));
            label.supportRichText = false; // O nome vem de outra máquina

            bool full = room.Players >= room.MaxPlayers;
            string id = room.Id;
            Button button = RuntimeUI.CreateButton(roomList, full ? "Cheia" : "Entrar", Vector2.one,
                new Vector2(0, y), new Vector2(100, 28), () => JoinRoom(id));
            button.interactable = !full;
        }
    }

    private void JoinRoom(string id)
    {
        // A lista pode estar um quadro atrasada: confere de novo na hora do clique
        LanDiscovery.Room room = LanDiscovery.Instance != null ? LanDiscovery.Instance.FindJoinable(id) : null;
        if (room == null)
        {
            LanSync.LastError = "Essa sala foi encerrada ou está cheia.";
            roomListVersion = -1;
            return;
        }

        ipField.text = room.Address;
        OnClickJoin();
    }

    void OnDestroy()
    {
        LanDiscovery.Browsing = false;
    }

    private void ShowClientLobby()
    {
        modeSelectionPanel.SetActive(false);
        mapSelectionPanel.SetActive(false);
        multiplayerPanel.SetActive(false);
        if (joinPanel != null) joinPanel.SetActive(false);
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

        RefreshRoomList();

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
        LanSync.EndSession(); // Host: tira a sala do ar. Cliente: libera a vaga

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