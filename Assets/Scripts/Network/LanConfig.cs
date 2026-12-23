using System.Linq;
using System.Net;
using System.Net.Sockets;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

/// <summary>
/// Endereço, porta e limites da partida em rede local.
/// </summary>
public static class LanConfig
{
    public const int MaxPlayers = 4;
    public const ushort Port = 7777;
    public const string MenuScene = "MapSelectScene";

    private const string IP_PREF_KEY = "Lan_HostIP";
    private const int CONNECT_ATTEMPTS = 8; // 1s cada: o padrão (60) deixava o jogador esperando um minuto

    public static string HostIP
    {
        get => PlayerPrefs.GetString(IP_PREF_KEY, "127.0.0.1");
        set => PlayerPrefs.SetString(IP_PREF_KEY, value.Trim());
    }

    private static UnityTransport Transport => NetworkManager.Singleton.GetComponent<UnityTransport>();

    /// <summary>O Host escuta em todas as placas de rede, não só em 127.0.0.1.</summary>
    public static void PrepareHost() => Transport.SetConnectionData("127.0.0.1", Port, "0.0.0.0");

    public static bool PrepareClient(string ip)
    {
        ip = string.IsNullOrWhiteSpace(ip) ? "127.0.0.1" : ip.Trim();
        if (!IPAddress.TryParse(ip, out _)) return false;

        HostIP = ip;
        Transport.MaxConnectAttempts = CONNECT_ATTEMPTS;
        Transport.SetConnectionData(ip, Port);
        return true;
    }

    // 192.168.x.x primeiro; 172.x costuma ser adaptador virtual (WSL, Hyper-V, Docker)
    private static int LanPriority(string ip)
    {
        if (ip.StartsWith("192.168.")) return 0;
        if (ip.StartsWith("10.")) return 1;
        return ip.StartsWith("172.") ? 3 : 2;
    }

    /// <summary>IPs desta máquina, para o Host passar aos outros.</summary>
    public static string LocalIPs()
    {
        try
        {
            var ips = Dns.GetHostAddresses(Dns.GetHostName())
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString())
                .OrderBy(LanPriority)
                .ToArray();
            return ips.Length > 0 ? string.Join("  ou  ", ips) : "desconhecido (veja com ipconfig)";
        }
        catch (SocketException)
        {
            return "desconhecido (veja com ipconfig)";
        }
    }
}
