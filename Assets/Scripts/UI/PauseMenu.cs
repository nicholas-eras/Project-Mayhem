using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using Unity.Netcode;

/// <summary>
/// Pause da partida. Só o Host (ou o jogo offline) liga e desliga; os clientes recebem
/// o estado pelo LanSync. Zera o timeScale e, como Update continua rodando, os scripts
/// de gameplay também consultam IsPaused.
/// </summary>
public static class GamePause
{
    public static bool IsPaused { get; private set; }
    private static float previousTimeScale = 1f;

    public static void Set(bool paused)
    {
        if (paused == IsPaused) return;
        IsPaused = paused;
        if (paused)
        {
            previousTimeScale = Time.timeScale; // 0 se a loja estiver aberta
            Time.timeScale = 0f;
        }
        else Time.timeScale = previousTimeScale;
    }

    /// <summary>Esquece o pause sem mexer no timeScale (troca de cena ou fim de jogo).</summary>
    public static void Discard() => IsPaused = false;
}

/// <summary>
/// Menu de pause, criado sozinho em qualquer cena de mapa (as que têm MapDataManager).
/// No Host o menu pausa a partida para todos; no cliente ele só abre por cima do jogo.
/// </summary>
public class PauseMenu : MonoBehaviour
{
    public static bool IsOpen { get; private set; }

    private const string MENU_SCENE = "MapSelectScene";

    private GameObject openButton;
    private GameObject panel;
    private GameObject restartButton;
    private GameObject resumeButton;
    private Text title;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        IsOpen = false;
        GamePause.Discard();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        IsOpen = false;
        if (GamePause.IsPaused)
        {
            GamePause.Discard();
            Time.timeScale = 1f;
        }
        if (FindObjectOfType<MapDataManager>() == null) return; // Não é um mapa
        if (FindObjectOfType<PauseMenu>() != null) return;

        new GameObject("PauseMenu").AddComponent<PauseMenu>(); // Destruído junto com a cena
    }

    private static bool IsOnline =>
        NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

    private static bool IsHostOrSolo => !IsOnline || NetworkManager.Singleton.IsHost;

    // Tempo parado sem ser pela loja nem por este menu = tela de vitória ou derrota
    private bool IsMatchOver => Time.timeScale == 0f && !UpgradeManager.IsShopOpen && !GamePause.IsPaused;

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
        resumeButton = RuntimeUI.CreateButton(panel.transform, "Retomar", center, new Vector2(0, 35), size, Resume).gameObject;
        restartButton = RuntimeUI.CreateButton(panel.transform, "Reiniciar", center, new Vector2(0, -25), size, Restart).gameObject;
        RuntimeUI.CreateButton(panel.transform, "Desistir (seleção de mapa)", center, new Vector2(0, -85), size, Quit);

        panel.SetActive(false);
    }

    private void Update()
    {
        // Alguém saiu com o jogo pausado e isso encerrou a partida: o fim de jogo manda no timeScale
        if (GamePause.IsPaused && IsHostOrSolo && GameManager.Instance != null && GameManager.Instance.IsGameOver)
        {
            GamePause.Discard();
        }

        bool matchOver = IsMatchOver;
        bool pausedByHost = GamePause.IsPaused && !IsHostOrSolo;

        if (IsOpen && matchOver) Close(); // A partida acabou com o menu aberto
        else if (Input.GetKeyDown(KeyCode.Escape) && !pausedByHost)
        {
            if (IsOpen) Resume();
            else if (!matchOver) Open();
        }

        openButton.SetActive(!IsOpen && !matchOver && !pausedByHost);
        panel.SetActive(IsOpen || pausedByHost);
        if (!panel.activeSelf) return;

        resumeButton.SetActive(!pausedByHost);
        restartButton.SetActive(IsHostOrSolo);
        title.text = pausedByHost ? "Pausado pelo Host"
            : GamePause.IsPaused ? "Pausado" : "Menu (só o Host pausa)";
    }

    private void Open()
    {
        IsOpen = true;
        if (IsHostOrSolo) GamePause.Set(true);
    }

    private void Resume()
    {
        if (IsHostOrSolo) GamePause.Set(false);
        Close();
    }

    private void Close()
    {
        IsOpen = false;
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
        GamePause.Discard();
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
