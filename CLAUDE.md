# Project Mayhem

Jogo 2D de ondas de inimigos em Unity **2020.3.48f1**. Código e comentários em português.

## Regras
- **Nunca altere, apague ou recrie arquivos `.meta`.** Eles guardam os GUIDs que ligam cenas, prefabs e assets.
- **Não quebre referências de prefabs/ScriptableObjects.** Ao mover ou renomear um asset, leve o `.meta` junto (de preferência pelo editor). Antes de apagar, procure o GUID em `*.unity`, `*.prefab` e `*.asset`.
- Não renomeie classes MonoBehaviour, campos serializados ou métodos chamados por botões (`OnClick` no YAML) sem atualizar as referências.

## Fluxo de cenas (ordem no Build Settings)
1. `Assets/Scenes/MapSelectScene.unity`: modo → (single) cartas de mapa, ou (multi) Host/Join → lobby de 4 slots → mapa. UI em `MapSelectionManager`; cartas vêm de `MapDatabase.asset`. `GameManager`, `GameModeManager` e `NetworkManager` nascem aqui.
2. `Assets/Scenes/Maps/{Cyberpunk,Jungle,Volcano}/*.unity`: `WaveManager` roda as ondas → loja (`UpgradeManager`) → próxima onda.
3. Vitória ou derrota: `GameManager` volta para `MapSelectScene` (boss "GreaterBoss" permite tentar de novo).

Atenção aos nomes nos mapas: o script `GameSceneManager` (spawn no servidor) está no objeto `WaveManagerHost`; o objeto chamado `GameSceneManager` tem `SinglePlayerManager` e `PlayerManager`.

## Rede
- **Netcode for GameObjects 1.7.1** com **Unity Transport** (UDP, `127.0.0.1:7777`). Sem Relay nem Unity Lobby.
- `NetworkManager` em `MapSelectScene`: scene management ligado, connection approval ligado (`ConnectionManager`).
- A lista de network prefabs usada é `Assets/Prefabs/Characters/DefaultNetworkPrefabs.asset` (não a de `Assets/`).
- Estado sincronizado: lobby (`LobbyManager`) e skin/bot do agente (`AgentManager`). A maior parte do gameplay é local.
