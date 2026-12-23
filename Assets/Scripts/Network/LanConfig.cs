using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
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
    public static int LanPriority(string ip)
    {
        if (ip.StartsWith("192.168.")) return 0;
        if (ip.StartsWith("10.")) return 1;
        return ip.StartsWith("172.") ? 3 : 2;
    }

    /// <summary>IPs desta máquina, para o Host passar aos outros.</summary>
    public static string LocalIPs()
    {
        List<string> ips = LocalAddresses();
        return ips.Count > 0 ? string.Join("  ou  ", ips) : "desconhecido (veja nas configurações de rede)";
    }

    /// <summary>IPv4 desta máquina, os da LAN primeiro.</summary>
    public static List<string> LocalAddresses()
    {
        var ips = Interfaces().Select(i => i.Address.ToString()).ToList();
        if (ips.Count == 0)
        {
            try
            {
                ips = Dns.GetHostAddresses(Dns.GetHostName())
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                    .Select(a => a.ToString())
                    .ToList();
            }
            catch (SocketException) { }
        }
        return ips.Distinct().OrderBy(LanPriority).ToList();
    }

    /// <summary>Endereços de broadcast de cada placa, mais o geral.</summary>
    public static List<IPAddress> BroadcastAddresses()
    {
        var targets = new List<IPAddress> { IPAddress.Broadcast };
        foreach (var info in Interfaces())
        {
            byte[] address = info.Address.GetAddressBytes();
            byte[] mask = Mask(info);
            for (int i = 0; i < address.Length; i++) address[i] |= (byte)~mask[i];
            targets.Add(new IPAddress(address));
        }
        return targets;
    }

    private static byte[] Mask(UnicastIPAddressInformation info)
    {
        try
        {
            IPAddress mask = info.IPv4Mask;
            if (mask != null && !mask.Equals(IPAddress.Any)) return mask.GetAddressBytes();
        }
        catch (NotImplementedException) { } // Algumas plataformas não informam a máscara
        return new byte[] { 255, 255, 255, 0 };
    }

    // Placas ativas com IPv4; vazio se a plataforma não deixar listar
    private static IEnumerable<UnicastIPAddressInformation> Interfaces()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address))
                .ToList();
        }
        catch (Exception e) when (e is NetworkInformationException || e is NotImplementedException
            || e is SocketException)
        {
            return Enumerable.Empty<UnicastIPAddressInformation>();
        }
    }
}
