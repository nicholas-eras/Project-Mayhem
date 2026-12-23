using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Lista de salas na rede local por UDP broadcast. O Host no lobby anuncia a sala a cada segundo;
/// quem está no menu multiplayer escuta. Falhas de socket (firewall, sem rede) são silenciosas:
/// o campo de IP continua funcionando como alternativa.
/// </summary>
public class LanDiscovery : MonoBehaviour
{
    public const int DiscoveryPort = 47777;

    private const string PROTOCOL = "PMLAN1";
    private const float ANNOUNCE_INTERVAL = 1f;
    private const float ROOM_TIMEOUT = 3f;
    private const float RETRY_DELAY = 5f;

    public class Room
    {
        public string Id;
        public string Name;
        public string Address;
        public int Players;
        public int MaxPlayers;
        public float LastSeen;
    }

    public static LanDiscovery Instance { get; private set; }

    /// <summary>Ligado pelo menu enquanto a lista de salas está visível.</summary>
    public static bool Browsing { get; set; }

    private readonly List<Room> rooms = new List<Room>();
    public IReadOnlyList<Room> Rooms => rooms;
    /// <summary>Muda sempre que a lista muda, para a UI saber quando redesenhar.</summary>
    public int Version { get; private set; }

    private const string CLOSED = "CLOSED";

    private string roomId; // Novo a cada sala: assim o aviso de encerramento não bloqueia a próxima
    private readonly HashSet<string> closedRooms = new HashSet<string>();
    private UdpClient listener;
    private UdpClient announcer;
    private float nextAnnounce;
    private float nextRetry;

#if UNITY_ANDROID && !UNITY_EDITOR
    private AndroidJavaObject multicastLock;
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        CloseListener();
        StopAnnouncing();
        Instance = null;
    }

    private void Update()
    {
        NetworkManager network = NetworkManager.Singleton;
        bool online = network != null && network.IsListening;
        bool hostingLobby = online && network.IsHost && !network.ShutdownInProgress && SceneManager.GetActiveScene().name == LanConfig.MenuScene
            && LobbyManager.Instance != null && LobbyManager.Instance.IsSpawned;

        if (hostingLobby) Announce();
        else StopAnnouncing();

        if (Browsing && !online) Listen();
        else CloseListener();
    }

    // ==================== Host ====================

    private void Announce()
    {
        if (Time.unscaledTime < nextAnnounce) return;
        nextAnnounce = Time.unscaledTime + ANNOUNCE_INTERVAL;

        try
        {
            if (announcer == null)
            {
                announcer = new UdpClient { EnableBroadcast = true };
                roomId = Guid.NewGuid().ToString("N");
            }
        }
        catch (SocketException) { return; }

        List<string> ips = LanConfig.LocalAddresses();
        string message = string.Join("|", PROTOCOL, roomId, RoomName(), ips.Count > 0 ? ips[0] : "",
            LanConfig.Port.ToString(), LobbyManager.Instance.OccupiedSlots.ToString(), LanConfig.MaxPlayers.ToString());
        Broadcast(message);
    }

    private void Broadcast(string message)
    {
        byte[] data = Encoding.UTF8.GetBytes(message);

        // Um envio por placa: o 255.255.255.255 sozinho sai só por uma (às vezes a virtual)
        foreach (IPAddress target in LanConfig.BroadcastAddresses())
        {
            try { announcer.Send(data, data.Length, new IPEndPoint(target, DiscoveryPort)); }
            catch (SocketException) { } // Placa sem rota ou bloqueada: tenta as outras
        }
    }

    private static string RoomName()
    {
        string name = SystemInfo.deviceName;
        if (string.IsNullOrEmpty(name) || name.StartsWith("<")) name = SystemInfo.deviceModel;
        name = name.Replace('|', ' ');
        return name.Length > 24 ? name.Substring(0, 24) : name;
    }

    /// <summary>Para o anúncio na hora e avisa quem está procurando que a sala acabou.</summary>
    public void StopAnnouncing()
    {
        if (announcer == null) return;

        // UDP pode perder pacote: repete o aviso (a expiração em 3s cobre o resto)
        for (int i = 0; i < 3; i++) Broadcast(string.Join("|", PROTOCOL, roomId, CLOSED));
        announcer.Close();
        announcer = null;
    }

    // ==================== Quem procura ====================

    private void Listen()
    {
        if (listener == null && !OpenListener()) return;

        try
        {
            while (listener.Available > 0)
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                byte[] data = listener.Receive(ref from);
                Register(Encoding.UTF8.GetString(data), from.Address.ToString());
            }
        }
        catch (SocketException)
        {
            CloseListener();
            nextRetry = Time.unscaledTime + RETRY_DELAY;
        }

        if (rooms.RemoveAll(r => !IsAlive(r)) > 0) Version++;
    }

    private static bool IsAlive(Room room) => Time.unscaledTime - room.LastSeen <= ROOM_TIMEOUT;

    /// <summary>A sala, só se ainda estiver no ar e com vaga.</summary>
    public Room FindJoinable(string id) => rooms.Find(r => r.Id == id && IsAlive(r) && r.Players < r.MaxPlayers);

    private bool OpenListener()
    {
        if (Time.unscaledTime < nextRetry) return false;
        try
        {
            listener = new UdpClient();
            // Duas instâncias no mesmo PC precisam escutar a mesma porta
            listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            listener.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            AcquireMulticastLock();
            return true;
        }
        catch (SocketException)
        {
            CloseListener();
            nextRetry = Time.unscaledTime + RETRY_DELAY;
            return false;
        }
    }

    private void Register(string message, string address)
    {
        string[] parts = message.Split('|');
        if (parts.Length == 3 && parts[0] == PROTOCOL && parts[2] == CLOSED)
        {
            closedRooms.Add(parts[1]); // Pacotes atrasados não ressuscitam a sala
            if (rooms.RemoveAll(r => r.Id == parts[1]) > 0) Version++;
            return;
        }
        if (parts.Length != 7 || parts[0] != PROTOCOL || parts[4] != LanConfig.Port.ToString()) return;
        if (!int.TryParse(parts[5], out int players) || !int.TryParse(parts[6], out int max)) return;

        if (closedRooms.Contains(parts[1])) return;

        Room room = rooms.Find(r => r.Id == parts[1]);
        if (room == null)
        {
            room = new Room { Id = parts[1], Address = address };
            rooms.Add(room);
            Version++;
        }

        // O endereço de quem enviou é o que alcança o Host; entre vários, o da LAN de verdade
        if (LanConfig.LanPriority(address) < LanConfig.LanPriority(room.Address))
        {
            room.Address = address;
            Version++;
        }
        if (room.Name != parts[2] || room.Players != players || room.MaxPlayers != max) Version++;

        room.Name = parts[2];
        room.Players = players;
        room.MaxPlayers = max;
        room.LastSeen = Time.unscaledTime;
    }

    private void CloseListener()
    {
        listener?.Close();
        listener = null;
        ReleaseMulticastLock();
        if (rooms.Count == 0) return;
        rooms.Clear();
        Version++;
    }

    // Muitos aparelhos Android descartam broadcast no Wi-Fi sem este bloqueio
    private void AcquireMulticastLock()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var wifi = activity.Call<AndroidJavaObject>("getSystemService", "wifi"))
            {
                multicastLock = wifi.Call<AndroidJavaObject>("createMulticastLock", "mayhem-lan");
                multicastLock.Call("setReferenceCounted", false);
                multicastLock.Call("acquire");
            }
        }
        catch (AndroidJavaException) { multicastLock = null; }
#endif
    }

    private void ReleaseMulticastLock()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (multicastLock == null) return;
        try { multicastLock.Call("release"); }
        catch (AndroidJavaException) { }
        multicastLock.Dispose();
        multicastLock = null;
#endif
    }
}
