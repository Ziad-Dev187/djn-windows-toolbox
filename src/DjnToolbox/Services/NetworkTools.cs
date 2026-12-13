using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DjnToolbox.Services;

/// <summary>Network inspection and tests. Nothing runs without the user pressing the tool.</summary>
public static class NetworkTools
{
    public static List<string> AdapterInfo()
    {
        var lines = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == OperationalStatus.Up
                                 && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            lines.Add($"{nic.Name} ({nic.NetworkInterfaceType}) — {nic.Speed / 1_000_000} Mbps");
            var props = nic.GetIPProperties();
            foreach (var addr in props.UnicastAddresses
                         .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
                lines.Add($"    IP: {addr.Address}");
            foreach (var gw in props.GatewayAddresses)
                lines.Add($"    Gateway: {gw.Address}");
            foreach (var dns in props.DnsAddresses)
                lines.Add($"    DNS: {dns}");
        }
        return lines;
    }

    public static async Task<string> PublicIpAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        string ip = (await http.GetStringAsync("https://api.ipify.org")).Trim();
        return IPAddress.TryParse(ip, out _) ? ip : "unexpected response";
    }

    public static async Task<string> PingSummaryAsync(string host)
    {
        // Host comes from a fixed list or validated user input (hostname/IP only).
        using var ping = new Ping();
        var times = new List<long>();
        for (int i = 0; i < 4; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(host, 3000);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
            }
            catch { /* unreachable */ }
        }
        return times.Count == 0
            ? $"{host}: no reply ⚠️"
            : $"{host}: avg {times.Average():N0} ms (min {times.Min()}, max {times.Max()}, {times.Count}/4 replies)";
    }

    public static List<string> ListeningPorts()
    {
        var lines = new List<string>();
        var props = IPGlobalProperties.GetIPGlobalProperties();
        foreach (var endpoint in props.GetActiveTcpListeners().OrderBy(e => e.Port))
            lines.Add($"TCP {endpoint.Address}:{endpoint.Port}");
        return lines;
    }

    public static bool IsValidHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253) return false;
        if (IPAddress.TryParse(host, out _)) return true;
        return host.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-')
               && !host.StartsWith('.') && !host.StartsWith('-');
    }

    public static async Task<bool> CheckPortAsync(string host, int port)
    {
        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            await client.ConnectAsync(host, port, cts.Token);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Download speed test against Cloudflare (10 MB). User-initiated only.</summary>
    public static async Task<string> DownloadSpeedAsync()
    {
        const int bytes = 10 * 1024 * 1024;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        byte[] data = await http.GetByteArrayAsync($"https://speed.cloudflare.com/__down?bytes={bytes}");
        watch.Stop();
        double mbps = data.Length * 8.0 / watch.Elapsed.TotalSeconds / 1_000_000;
        return $"{mbps:N1} Mbps ({SystemInfo.FormatBytes(data.Length)} in {watch.Elapsed.TotalSeconds:N1}s)";
    }
}
