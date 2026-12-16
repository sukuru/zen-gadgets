using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace ZenGadgets.Gadgets.Net;

public sealed class PortEntry
{
    public string Protocol { get; init; } = "TCP";
    public string LocalAddress { get; init; } = "";
    public int LocalPort { get; init; }
    public string State { get; init; } = "";
    public int Pid { get; init; }
    public string ProcessName { get; init; } = "";
}

public sealed class LocalAdapterInfo
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string IPv4 { get; init; } = "";
    public string MacAddress { get; init; } = "";
    public string Gateway { get; init; } = "";
    public string SpeedText { get; init; } = "";
}

public sealed class WolTarget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string MacAddress { get; set; } = "";
    public string BroadcastIp { get; set; } = "255.255.255.255";
    public int Port { get; set; } = 9;
}

public static class ZenNetEngine
{
    private const int AF_INET = 2;
    private const int TCP_TABLE_OWNER_PID_ALL = 5;
    private const int UDP_TABLE_OWNER_PID = 1;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string WolStorePath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZenGadgets");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "zennet_wol.json");
        }
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(IntPtr pUdpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint dwState;
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwRemoteAddr;
        public uint dwRemotePort;
        public uint dwOwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_UDPROW_OWNER_PID
    {
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwOwningPid;
    }

    public static List<PortEntry> GetActivePorts(bool listeningOnly = true)
    {
        var procNames = BuildProcessMap();
        var list = new List<PortEntry>();

        // TCP IPv4
        int bufSize = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref bufSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
        if (bufSize > 0)
        {
            IntPtr buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                if (GetExtendedTcpTable(buf, ref bufSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) == 0)
                {
                    int count = Marshal.ReadInt32(buf);
                    IntPtr rowPtr = IntPtr.Add(buf, 4);
                    int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();
                    for (int i = 0; i < count; i++)
                    {
                        var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                        rowPtr = IntPtr.Add(rowPtr, rowSize);
                        string state = TcpStateName(row.dwState);
                        if (listeningOnly && state != "LISTENING") continue;

                        int port = SwapPort(row.dwLocalPort);
                        int pid = (int)row.dwOwningPid;
                        list.Add(new PortEntry
                        {
                            Protocol = "TCP",
                            LocalAddress = new IPAddress(row.dwLocalAddr).ToString(),
                            LocalPort = port,
                            State = state,
                            Pid = pid,
                            ProcessName = procNames.TryGetValue(pid, out var name) ? name : $"PID {pid}"
                        });
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // UDP IPv4
        int uSize = 0;
        GetExtendedUdpTable(IntPtr.Zero, ref uSize, true, AF_INET, UDP_TABLE_OWNER_PID, 0);
        if (uSize > 0)
        {
            IntPtr buf = Marshal.AllocHGlobal(uSize);
            try
            {
                if (GetExtendedUdpTable(buf, ref uSize, true, AF_INET, UDP_TABLE_OWNER_PID, 0) == 0)
                {
                    int count = Marshal.ReadInt32(buf);
                    IntPtr rowPtr = IntPtr.Add(buf, 4);
                    int rowSize = Marshal.SizeOf<MIB_UDPROW_OWNER_PID>();
                    for (int i = 0; i < count; i++)
                    {
                        var row = Marshal.PtrToStructure<MIB_UDPROW_OWNER_PID>(rowPtr);
                        rowPtr = IntPtr.Add(rowPtr, rowSize);
                        int port = SwapPort(row.dwLocalPort);
                        int pid = (int)row.dwOwningPid;
                        list.Add(new PortEntry
                        {
                            Protocol = "UDP",
                            LocalAddress = new IPAddress(row.dwLocalAddr).ToString(),
                            LocalPort = port,
                            State = "BOUND",
                            Pid = pid,
                            ProcessName = procNames.TryGetValue(pid, out var name) ? name : $"PID {pid}"
                        });
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        return list.OrderBy(p => p.LocalPort).ThenBy(p => p.Protocol).ToList();
    }

    public static (bool Ok, string Message) KillProcess(int pid)
    {
        if (pid <= 4 || pid == Environment.ProcessId)
            return (false, "システムプロセスまたは自身は終了できません。");
        try
        {
            using var p = Process.GetProcessById(pid);
            string name = p.ProcessName;
            p.Kill(entireProcessTree: false);
            return (true, $"プロセスを終了しました: {name} (PID {pid})");
        }
        catch (Exception ex)
        {
            return (false, $"終了できませんでした (PID {pid}): {ex.Message}");
        }
    }

    public static List<LocalAdapterInfo> GetLocalAdapters()
    {
        var list = new List<LocalAdapterInfo>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var props = nic.GetIPProperties();
                var v4 = props.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
                if (string.IsNullOrEmpty(v4)) continue;

                var gw = props.GatewayAddresses
                    .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "—";
                var macBytes = nic.GetPhysicalAddress().GetAddressBytes();
                string mac = macBytes.Length == 6 ? string.Join(":", macBytes.Select(b => b.ToString("X2"))) : "—";
                string speed = nic.Speed >= 1_000_000_000
                    ? $"{nic.Speed / 1_000_000_000.0:0.#} Gbps"
                    : (nic.Speed > 0 ? $"{nic.Speed / 1_000_000.0:0} Mbps" : "—");

                list.Add(new LocalAdapterInfo
                {
                    Name = nic.Name,
                    Description = nic.Description,
                    IPv4 = v4,
                    MacAddress = mac,
                    Gateway = gw,
                    SpeedText = speed
                });
            }
        }
        catch { }
        return list;
    }

    public static async Task<(bool Ok, string IpOrError)> FetchPublicIpAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ZenGadgets/3.0");
            string ip = (await http.GetStringAsync("https://api.ipify.org").ConfigureAwait(false)).Trim();
            return (true, ip);
        }
        catch (Exception ex)
        {
            return (false, $"取得失敗: {ex.Message}");
        }
    }

    public static List<WolTarget> LoadWolTargets()
    {
        try
        {
            if (File.Exists(WolStorePath))
                return JsonSerializer.Deserialize<List<WolTarget>>(File.ReadAllText(WolStorePath)) ?? new();
        }
        catch { }
        return new();
    }

    public static void SaveWolTargets(List<WolTarget> targets)
    {
        try { File.WriteAllText(WolStorePath, JsonSerializer.Serialize(targets, JsonOpts)); } catch { }
    }

    public static (bool Ok, string Message) SendWakeOnLan(string macAddress, string broadcastIp = "255.255.255.255", int port = 9)
    {
        try
        {
            string hex = new string((macAddress ?? "").Where(Uri.IsHexDigit).ToArray());
            if (hex.Length != 12)
                return (false, $"MAC アドレスの形式が不正です（12桁の16進数が必要）: {macAddress}");

            byte[] mac = new byte[6];
            for (int i = 0; i < 6; i++)
                mac[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);

            byte[] packet = new byte[6 + 16 * 6];
            for (int i = 0; i < 6; i++) packet[i] = 0xFF;
            for (int i = 0; i < 16; i++) Buffer.BlockCopy(mac, 0, packet, 6 + i * 6, 6);

            if (!IPAddress.TryParse(string.IsNullOrWhiteSpace(broadcastIp) ? "255.255.255.255" : broadcastIp.Trim(), out var ip))
                ip = IPAddress.Broadcast;

            using var udp = new UdpClient { EnableBroadcast = true };
            udp.Send(packet, packet.Length, new IPEndPoint(ip, port <= 0 ? 9 : port));

            string prettyMac = string.Join(":", mac.Select(b => b.ToString("X2")));
            return (true, $"Magic Packet を送信しました → {prettyMac} ({ip}:{port})");
        }
        catch (Exception ex)
        {
            return (false, $"WoL 送信に失敗しました: {ex.Message}");
        }
    }

    private static Dictionary<int, string> BuildProcessMap()
    {
        var map = new Dictionary<int, string>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try { map[p.Id] = p.ProcessName; } catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return map;
    }

    private static int SwapPort(uint raw) => ((int)(raw & 0xFF) << 8) | (int)((raw >> 8) & 0xFF);

    private static string TcpStateName(uint s) => s switch
    {
        1 => "CLOSED",
        2 => "LISTENING",
        3 => "SYN_SENT",
        4 => "SYN_RCVD",
        5 => "ESTABLISHED",
        6 => "FIN_WAIT1",
        7 => "FIN_WAIT2",
        8 => "CLOSE_WAIT",
        9 => "CLOSING",
        10 => "LAST_ACK",
        11 => "TIME_WAIT",
        _ => "OTHER"
    };
}
