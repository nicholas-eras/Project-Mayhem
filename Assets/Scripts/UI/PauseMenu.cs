using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using Unity.Netcode;

/// <summary>
/// Menu de pause, criado sozinho em qualquer cena de mapa (as que têm MapDataManager).
/// Só congela o tempo se não houver outros clientes conectados; numa partida com mais
/// gente o menu abre por cima do jogo, que continua rodando.
/// </summary>
public class PauseMenu : MonoBehaviour
{
    public static bool IsOpen { get; private set; }

    private const string MENU_SCENE = "MapSelectScene";

    private GameObject openButton;
    private GameObject panel;
    private GameObject restartButton;
    private Text title;
    private bool frozeTime;
    private float previousTimeScale;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        IsOpen = false;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        IsOpen = false;
        if (FindObjectOfType<MapDataManager>() == null) return; // Não é um mapa
        if (FindObjectOfType<PauseMenu>() != null) return;

        new GameObject("PauseMenu").AddComponent<PauseMenu>(); // Destruído junto com a cena
    }

    private static bool IsOnline =>
        NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

    private static bool IsHostOrSolo => !IsOnline || NetworkManager.Singleton.IsHost;

    // Host só com bots conta como solo. IsServer vem antes: clientes não podem ler ConnectedClientsIds.
    private static bool IsSolo =>
        !IsOnline || (NetworkManager.Singleton.IsServer && NetworkManager.Singleton.ConnectedClientsIds.Count <= 1);

    // Tempo parado sem ser pela loja nem por este menu = tela de vitória ou derrota
    private bool IsMatchOver => Time.timeScale == 0f && !UpgradeManager.IsShopOpen && !frozeTime;

    private void Awake()
    {
        var canvas = RuntimeUI.CreateCanvas("PauseCanvas", 1000, transform).transform;

        openButton = RuntimeUI.CreateButton(canvas, "II", Vector2.one, new Vector2(-10, -10), new Vector2(44, 44), Open).gameObject;

        panel = new GameObject("PausePanel", typeof(Image));
        panel.transform.SetParent(canvas, false);
        panel.GetComponent<Image>().color = new Color(0, 0, 0, 0.7f); // Também bloqueia cliques no que está atrás
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;

        var center = new Vector2(0.5f, 0.5f);
        var size = new Vector2(300, 50);
        title = RuntimeUI.CreateText(panel.transform, "", center, new Vector2(0, 100), new Vector2(600, 40));
        RuntimeUI.CreateButton(panel.transform, "Retomar", center, new Vector2(0, 35), size, Resume);
        restartButton = RuntimeUI.CreateButton(panel.transform, "Reiniciar", center, new Vector2(0, -25), size, Restart).gameObject;
        RuntimeUI.CreateButton(panel.transform, "Desistir (seleção de mapa)", center, new Vector2(0, -85), size, Quit);

        panel.SetActive(false);
    }

    private void Update()
    {
        bool matchOver = IsMatchOver;
        openButton.SetActive(!IsOpen && !matchOver);

        if (IsOpen && matchOver) Close(); // A partida acabou com o menu aberto (só ocorre sem pausa)
        else if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (IsOpen) Resume();
            else if (!matchOver) Open();
        }
    }

    private void Open()
    {
        IsOpen = true;
        frozeTime = IsSolo;
        if (frozeTime)
        {
            previousTimeScale = Time.timeScale; // 0 se a loja estiver aberta
            Time.timeScale = 0f;
        }

        title.text = frozeTime ? "Pausado" : "Menu (a partida continua)";
        restartButton.SetActive(IsHostOrSolo);
        panel.SetActive(true);
    }

    private void Resume()
    {
        if (frozeTime) Time.timeScale = previousTimeScale;
        Close();
    }

    private void Close()
    {
        IsOpen = false;
        frozeTime = false;
        panel.SetActive(false);
    }

    private void Restart()
    {
        if (!IsHostOrSolo) return;
        Leave(SceneManager.GetActiveScene().name);
    }

    private void Quit() => Leave(MENU_SCENE);

    private void Leave(string sceneName)
    {
        Close();
        Time.timeScale = 1f;

        // Host: o GameManager carrega a cena para todos e mantém a sessão (volta ao lobby).
        if (IsOnline && NetworkManager.Singleton.IsHost && GameManager.Instance != null)
        {
            if (sceneName == MENU_SCENE) GameManager.Instance.OnButtonQuitToMenu();
            else GameManager.Instance.OnButtonRestartScene();
            return;
        }

        // Cliente sai da sessão sozinho; offline não há sessão para preservar.
        if (IsOnline) NetworkManager.Singleton.Shutdown();
        SceneManager.LoadScene(sceneName);
    }
}
