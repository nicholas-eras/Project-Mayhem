using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Tabela de fim de partida, criada por código por cima da tela de fim de jogo.
/// Pode ser fechada para alcançar os botões que ficam atrás.
/// </summary>
public class MatchStatsUI : MonoBehaviour
{
    private const float LABEL_WIDTH = 220f;
    private const float COLUMN_WIDTH = 135f;
    private const float ROW_HEIGHT = 30f;

    private static MatchStatsUI current;

    private GameObject panel;
    private GameObject reopenButton;
    private Text countdown;
    private float returnAt;
    private bool sawPause;

    public static void Show(MatchStats.Row[] rows, bool victory, int returnSeconds)
    {
        if (current != null) Destroy(current.gameObject);
        current = new GameObject("MatchStatsUI").AddComponent<MatchStatsUI>(); // Morre com a cena
        current.Build(rows, victory, returnSeconds);
    }

    private void Build(MatchStats.Row[] rows, bool victory, int returnSeconds)
    {
        // Acima do HUD e do modo espectador, abaixo do pause
        var canvas = RuntimeUI.CreateCanvas("MatchStatsCanvas", 950, transform).transform;
        var center = new Vector2(0.5f, 0.5f);

        panel = new GameObject("Fundo", typeof(Image));
        panel.transform.SetParent(canvas, false);
        panel.GetComponent<Image>().color = new Color(0.03f, 0.03f, 0.05f, 0.95f);
        var rect = (RectTransform)panel.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;

        // Bloco de tamanho fixo no centro: cabe de 4:3 a 20:9
        var table = new GameObject("Tabela", typeof(RectTransform)).GetComponent<RectTransform>();
        table.SetParent(rect, false);
        RuntimeUI.Place(table, center, Vector2.zero, new Vector2(LABEL_WIDTH + MatchStats.Slots * COLUMN_WIDTH, 420));

        var top = new Vector2(0.5f, 1f);
        RuntimeUI.CreateText(table, victory ? "Vitória" : "Derrota", top, Vector2.zero, new Vector2(400, 34));
        countdown = RuntimeUI.CreateText(table, "", top, new Vector2(0, -34), new Vector2(500, 22));
        returnAt = returnSeconds > 0 ? Time.unscaledTime + returnSeconds : 0f;

        float bestBoss = 0f;
        foreach (var row in rows) bestBoss = Mathf.Max(bestBoss, row.bossDamage);

        AddRow(table, 0, "", rows, (row, slot) => Name(row, slot), null);
        AddRow(table, 1, "Dano causado", rows, (row, _) => $"{row.damageDealt:F0}", null);
        AddRow(table, 2, "Dano recebido", rows, (row, _) => $"{row.damageTaken:F0}", null);
        AddRow(table, 3, "Vida curada", rows, (row, _) => $"{row.healing:F0}", null);
        AddRow(table, 4, "Dinheiro ganho", rows, (row, _) => $"{row.moneyEarned}", null);
        AddRow(table, 5, "Abates", rows, (row, _) => $"{row.kills}", null);
        AddRow(table, 6, "Mortes", rows, (row, _) => $"{row.deaths}", null);
        AddRow(table, 7, "Dano no último chefe", rows,
            (row, _) => bestBoss <= 0f ? "—" : row.bossDamage >= bestBoss ? $"TOP {row.bossDamage:F0}" : $"{row.bossDamage:F0}",
            row => bestBoss > 0f && row.bossDamage >= bestBoss);

        var bottom = new Vector2(0.5f, 0f);
        var size = new Vector2(220, 38);
        NetworkManager network = NetworkManager.Singleton;
        bool online = network != null && network.IsListening;
        bool isClient = online && !network.IsServer;

        RuntimeUI.CreateButton(table, "Fechar", bottom, new Vector2(-120, 0), size, () => SetOpen(false));
        RuntimeUI.CreateButton(table, isClient ? "Sair da sala" : online ? "Voltar ao Lobby" : "Voltar ao Menu",
            bottom, new Vector2(120, 0), size, () => Leave(isClient));

        reopenButton = RuntimeUI.CreateButton(canvas, "Estatísticas", new Vector2(1f, 0f), new Vector2(-10, 10),
            new Vector2(150, 36), () => SetOpen(true)).gameObject;
        SetOpen(true);
    }

    private static void AddRow(RectTransform table, int line, string label, MatchStats.Row[] rows,
        Func<MatchStats.Row, int, string> value, Func<MatchStats.Row, bool> highlight)
    {
        var topLeft = new Vector2(0f, 1f);
        float y = -64f - line * ROW_HEIGHT;
        RuntimeUI.CreateText(table, label, topLeft, new Vector2(0, y), new Vector2(LABEL_WIDTH - 6, ROW_HEIGHT - 4))
            .alignment = TextAnchor.MiddleLeft;

        for (int i = 0; i < MatchStats.Slots; i++)
        {
            MatchStats.Row row = rows[i];
            Text cell = RuntimeUI.CreateText(table, row.present ? value(row, i) : "—", topLeft,
                new Vector2(LABEL_WIDTH + i * COLUMN_WIDTH, y), new Vector2(COLUMN_WIDTH - 6, ROW_HEIGHT - 4));
            if (row.present && highlight != null && highlight(row)) cell.color = new Color(1f, 0.85f, 0.2f);
        }
    }

    private static string Name(MatchStats.Row row, int slot)
    {
        if (row.isBot) return $"Bot {slot + 1}";
        NetworkManager network = NetworkManager.Singleton;
        bool mine = network == null || !network.IsListening || row.ownerClientId == network.LocalClientId;
        return mine ? "Você" : $"Jogador {slot + 1}";
    }

    private void SetOpen(bool open)
    {
        panel.SetActive(open);
        reopenButton.SetActive(!open);
    }

    private static void Leave(bool isClient)
    {
        if (isClient)
        {
            if (LanSync.Instance != null) LanSync.Instance.LeaveToMenu();
        }
        else if (GameManager.Instance != null)
        {
            GameManager.Instance.ReturnToLobby();
        }
    }

    private void Update()
    {
        // "Tentar Novamente" solta o tempo: a tabela sai junto, em todas as máquinas
        if (Time.timeScale == 0f) sawPause = true;
        else if (sawPause) { Destroy(gameObject); return; }

        if (returnAt > 0f)
        {
            int left = Mathf.Max(0, Mathf.CeilToInt(returnAt - Time.unscaledTime));
            countdown.text = $"Voltando ao lobby em {left}s";
        }
    }
}
