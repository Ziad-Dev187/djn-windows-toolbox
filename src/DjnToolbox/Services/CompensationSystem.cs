using System.Diagnostics;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace DjnToolbox.Services;

/// <summary>
/// Compensation batch: LAN scan, established connections, Wake-on-LAN,
/// ping quality, DNS-over-HTTPS, TLS inspection, hosts blocking, privacy
/// usage timestamps, PDF device report, user environment variables, file
/// association audit, Djn-only context-menu entries, user fonts, Windows
/// Update policy profiles, scheduled night mode, portable mode and local
/// automation rules. Everything uses direct APIs or the registry; user
/// text is validated and never reaches a shell. The only external process
/// is schtasks.exe through the ProcessRunner allow-list, with a fixed
/// action (this executable plus a fixed switch) and validated times.
/// </summary>
public static class CompensationSystem
{
    // ------------------------------------------------------------------
    // Shared validation
    // ------------------------------------------------------------------

    /// <summary>Strict DNS name check (labels, hyphens, total length).
    /// Rejects IPs, wildcards, underscores and anything shell-shaped.</summary>
    public static bool IsValidDomain(string? domain, bool requireDot = true)
    {
        if (string.IsNullOrWhiteSpace(domain)) return false;
        domain = domain.Trim().TrimEnd('.');
        if (domain.Length is < 1 or > 253) return false;
        if (IPAddress.TryParse(domain, out _)) return false;
        string[] labels = domain.Split('.');
        if (requireDot && labels.Length < 2) return false;
        foreach (string label in labels)
        {
            if (label.Length is < 1 or > 63) return false;
            if (label.StartsWith('-') || label.EndsWith('-')) return false;
            if (!label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                return false;
        }
        string tld = labels[^1];
        return tld.Length >= 2 && tld.All(char.IsAsciiLetter);
    }

    public static bool TryParseTime(string? text, out string normalized)
    {
        normalized = "";
        if (text == null) return false;
        if (!TimeOnly.TryParseExact(text.Trim(), "HH:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return false;
        normalized = time.ToString("HH:mm", CultureInfo.InvariantCulture);
        return true;
    }

    private static string AppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DjnToolbox");

    // ------------------------------------------------------------------
    // 1) LAN device scan (own subnet only, capped at a /24 slice)
    // ------------------------------------------------------------------

    public sealed record LanInterface(
        string Name, IPAddress Address, IPAddress Mask,
        IPAddress Network, int Prefix, bool Truncated, IPAddress? Gateway);

    public sealed record LanDevice(
        string Ip, string? Mac, string? Hostname, long? RttMs,
        bool ArpOnly, bool IsSelf, bool IsGateway);

    private static uint ToUInt(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16)
             | ((uint)b[2] << 8) | b[3];
    }

    private static IPAddress FromUInt(uint value) => new(new[]
    {
        (byte)(value >> 24), (byte)(value >> 16),
        (byte)(value >> 8), (byte)value
    });

    public static List<LanInterface> LocalLanInterfaces()
    {
        var result = new List<LanInterface>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            var props = nic.GetIPProperties();
            IPAddress? gateway = props.GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork
                                     && !a.Equals(IPAddress.Any));
            foreach (var unicast in props.UnicastAddresses
                         .Where(a => a.Address.AddressFamily
                                     == AddressFamily.InterNetwork))
            {
                IPAddress mask = unicast.IPv4Mask;
                if (mask == null || mask.Equals(IPAddress.Any)) continue;
                uint ip = ToUInt(unicast.Address);
                uint maskValue = ToUInt(mask);
                int prefix = BitOperations_PopCount(maskValue);
                if (prefix < 8 || prefix > 30) continue;
                bool truncated = prefix < 24;
                // Never scan more than the /24 slice containing this PC,
                // even on a wide corporate subnet.
                uint effectiveMask = truncated ? 0xFFFFFF00u : maskValue;
                uint network = ip & effectiveMask;
                result.Add(new LanInterface(
                    nic.Name, unicast.Address, FromUInt(effectiveMask),
                    FromUInt(network), truncated ? 24 : prefix,
                    truncated, gateway));
            }
        }
        return result
            .GroupBy(i => i.Address.ToString())
            .Select(g => g.First())
            .ToList();
    }

    private static int BitOperations_PopCount(uint value)
    {
        int count = 0;
        while (value != 0) { count += (int)(value & 1); value >>= 1; }
        return count;
    }

    public static IPAddress DirectedBroadcast(LanInterface iface) =>
        FromUInt(ToUInt(iface.Network) | ~ToUInt(iface.Mask));

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpNetTable(IntPtr table, ref int size, bool sort);

    /// <summary>ARP cache as IP -> MAC, read straight from iphlpapi.</summary>
    private static Dictionary<string, string> ArpTable()
    {
        var result = new Dictionary<string, string>();
        int size = 0;
        GetIpNetTable(IntPtr.Zero, ref size, false);
        if (size <= 0) return result;
        size += 65536; // headroom if the table grows before the read
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIpNetTable(buffer, ref size, false) != 0) return result;
            int count = Marshal.ReadInt32(buffer);
            const int rowSize = 24; // MIB_IPNETROW
            for (int i = 0; i < count; i++)
            {
                IntPtr row = buffer + 4 + i * rowSize;
                int physLen = Marshal.ReadInt32(row + 4);
                int type = Marshal.ReadInt32(row + 20);
                if (type == 2 || physLen is < 1 or > 8) continue; // invalid
                var mac = new byte[Math.Min(physLen, 6)];
                Marshal.Copy(row + 8, mac, 0, mac.Length);
                if (mac.All(b => b == 0) || mac.All(b => b == 0xFF)) continue;
                int addr = Marshal.ReadInt32(row + 16);
                string ip = new IPAddress(BitConverter.GetBytes(addr)).ToString();
                result[ip] = string.Join("-", mac.Select(b => b.ToString("X2")));
            }
        }
        catch { /* ARP table unavailable: scan still works via ping */ }
        finally { Marshal.FreeHGlobal(buffer); }
        return result;
    }

    /// <summary>Ping sweep of at most 254 hosts on the chosen local
    /// subnet, merged with the ARP cache. Nothing outside the subnet is
    /// ever contacted.</summary>
    public static async Task<List<LanDevice>> ScanLanAsync(
        LanInterface iface, Action<string>? progress = null)
    {
        uint network = ToUInt(iface.Network);
        uint mask = ToUInt(iface.Mask);
        uint broadcast = network | ~mask;
        var hosts = new List<IPAddress>();
        for (uint host = network + 1; host < broadcast && hosts.Count < 254; host++)
            hosts.Add(FromUInt(host));

        var replies = new System.Collections.Concurrent.ConcurrentDictionary<string, long>();
        using var gate = new SemaphoreSlim(32);
        var pings = hosts.Select(async host =>
        {
            await gate.WaitAsync();
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(host, 450);
                if (reply.Status == IPStatus.Success)
                    replies[host.ToString()] = reply.RoundtripTime;
            }
            catch { /* silent host */ }
            finally { gate.Release(); }
        }).ToList();
        await Task.WhenAll(pings);
        progress?.Invoke(L.T(
            $"رد {replies.Count} جهاز على Ping، بنقرا جدول ARP والأسماء...",
            $"{replies.Count} device(s) answered ping; reading ARP table and names..."));

        var arp = ArpTable();
        var ips = new SortedSet<string>(replies.Keys, Comparer<string>.Create(
            (a, b) => ToUInt(IPAddress.Parse(a)).CompareTo(ToUInt(IPAddress.Parse(b)))));
        foreach (string ip in arp.Keys)
        {
            if (!IPAddress.TryParse(ip, out var parsed)) continue;
            uint value = ToUInt(parsed);
            if (value > network && value < broadcast) ips.Add(ip);
        }
        ips.Add(iface.Address.ToString());
        if (iface.Gateway != null
            && ToUInt(iface.Gateway) > network
            && ToUInt(iface.Gateway) < broadcast)
            ips.Add(iface.Gateway.ToString());

        // Reverse names only for found devices, capped and time-boxed.
        var names = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        using var nameGate = new SemaphoreSlim(16);
        await Task.WhenAll(ips.Take(128).Select(async ip =>
        {
            await nameGate.WaitAsync();
            try
            {
                var lookup = Dns.GetHostEntryAsync(ip);
                if (await Task.WhenAny(lookup, Task.Delay(700)) == lookup)
                {
                    string hostName = (await lookup).HostName;
                    if (!string.IsNullOrWhiteSpace(hostName) && hostName != ip)
                        names[ip] = hostName;
                }
                else
                {
                    _ = lookup.ContinueWith(
                        t => _ = t.Exception,
                        TaskContinuationOptions.OnlyOnFaulted);
                }
            }
            catch { /* no PTR record */ }
            finally { nameGate.Release(); }
        }));

        return ips.Select(ip => new LanDevice(
            ip,
            arp.GetValueOrDefault(ip),
            names.GetValueOrDefault(ip),
            replies.TryGetValue(ip, out long rtt) ? rtt : null,
            ArpOnly: !replies.ContainsKey(ip)
                     && ip != iface.Address.ToString(),
            IsSelf: ip == iface.Address.ToString(),
            IsGateway: iface.Gateway != null && ip == iface.Gateway.ToString()
        )).ToList();
    }

    // ------------------------------------------------------------------
    // 2) Established TCP connections grouped by process
    // ------------------------------------------------------------------

    public sealed record ConnectionRow(
        string Process, int Pid, string Local, string Remote);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetExtendedTcpTable(
        IntPtr table, ref int size, bool sort, int ipVersion,
        int tableClass, int reserved);

    private static int NetworkPort(int raw)
    {
        int p = raw & 0xFFFF;
        return ((p & 0xFF) << 8) | ((p >> 8) & 0xFF);
    }

    /// <summary>Established TCP connections (IPv4 + IPv6) with the owning
    /// process, from GetExtendedTcpTable. Listening sockets are a
    /// different tool; this is only live connections.</summary>
    public static List<ConnectionRow> EstablishedConnections()
    {
        var rows = new List<(int Pid, string Local, string Remote)>();
        ReadTcpTable(2, rows);   // AF_INET
        ReadTcpTable(23, rows);  // AF_INET6

        var names = new Dictionary<int, string>();
        string NameFor(int pid)
        {
            if (names.TryGetValue(pid, out string? cached)) return cached;
            string name = pid switch
            {
                0 => "System Idle",
                4 => "System",
                _ => LookupProcessName(pid)
            };
            names[pid] = name;
            return name;
        }

        return rows
            .Select(r => new ConnectionRow(NameFor(r.Pid), r.Pid, r.Local, r.Remote))
            .OrderBy(r => r.Process, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Pid)
            .ThenBy(r => r.Remote, StringComparer.Ordinal)
            .ToList();
    }

    private static string LookupProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch { return L.T("(انتهت العملية)", "(exited)"); }
    }

    private static void ReadTcpTable(
        int ipVersion, List<(int Pid, string Local, string Remote)> rows)
    {
        const int tcpTableOwnerPidAll = 5;
        const int established = 5;
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false,
            ipVersion, tcpTableOwnerPidAll, 0);
        if (size <= 0) return;
        size += 65536; // headroom if the table grows before the read
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false,
                    ipVersion, tcpTableOwnerPidAll, 0) != 0)
                return;
            int count = Marshal.ReadInt32(buffer);
            if (ipVersion == 2)
            {
                const int rowSize = 24; // MIB_TCPROW_OWNER_PID
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = buffer + 4 + i * rowSize;
                    if (Marshal.ReadInt32(row) != established) continue;
                    string localIp = new IPAddress(BitConverter.GetBytes(
                        Marshal.ReadInt32(row + 4))).ToString();
                    int localPort = NetworkPort(Marshal.ReadInt32(row + 8));
                    string remoteIp = new IPAddress(BitConverter.GetBytes(
                        Marshal.ReadInt32(row + 12))).ToString();
                    int remotePort = NetworkPort(Marshal.ReadInt32(row + 16));
                    int pid = Marshal.ReadInt32(row + 20);
                    rows.Add((pid, $"{localIp}:{localPort}",
                              $"{remoteIp}:{remotePort}"));
                }
            }
            else
            {
                const int rowSize = 56; // MIB_TCP6ROW_OWNER_PID
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = buffer + 4 + i * rowSize;
                    if (Marshal.ReadInt32(row + 48) != established) continue;
                    var localBytes = new byte[16];
                    var remoteBytes = new byte[16];
                    Marshal.Copy(row, localBytes, 0, 16);
                    Marshal.Copy(row + 24, remoteBytes, 0, 16);
                    int localPort = NetworkPort(Marshal.ReadInt32(row + 20));
                    int remotePort = NetworkPort(Marshal.ReadInt32(row + 44));
                    int pid = Marshal.ReadInt32(row + 52);
                    rows.Add((pid,
                        $"[{new IPAddress(localBytes)}]:{localPort}",
                        $"[{new IPAddress(remoteBytes)}]:{remotePort}"));
                }
            }
        }
        catch { /* one family unavailable: keep the other */ }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ------------------------------------------------------------------
    // 3) Wake-on-LAN
    // ------------------------------------------------------------------

    public static bool TryParseMac(string? text, out byte[] mac)
    {
        mac = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(text)) return false;
        string hex = new(text.Trim()
            .Where(c => c != ':' && c != '-' && c != '.' && c != ' ')
            .ToArray());
        if (hex.Length != 12 || !hex.All(Uri.IsHexDigit)) return false;
        mac = new byte[6];
        for (int i = 0; i < 6; i++)
            mac[i] = byte.Parse(hex.AsSpan(i * 2, 2),
                NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return !mac.All(b => b == 0) && !mac.All(b => b == 0xFF);
    }

    private static string WolMacPath => Path.Combine(AppDataDir, "wol-last-mac.txt");

    public static string? LastWolMac()
    {
        try
        {
            if (!File.Exists(WolMacPath)) return null;
            string saved = File.ReadAllText(WolMacPath).Trim();
            return TryParseMac(saved, out _) ? saved : null;
        }
        catch { return null; }
    }

    public static void RememberWolMac(string mac)
    {
        try
        {
            Directory.CreateDirectory(AppDataDir);
            File.WriteAllText(WolMacPath, mac.Trim());
        }
        catch { /* remembering is a convenience only */ }
    }

    /// <summary>Send the magic packet three times. Sending is all that can
    /// be verified; whether the target wakes depends on its BIOS/NIC.</summary>
    public static async Task SendWakeOnLanAsync(byte[] mac, IPAddress broadcast)
    {
        if (mac.Length != 6) throw new ArgumentException("MAC must be 6 bytes.");
        var packet = new byte[102];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;
        for (int repeat = 0; repeat < 16; repeat++)
            Array.Copy(mac, 0, packet, 6 + repeat * 6, 6);
        using var udp = new UdpClient { EnableBroadcast = true };
        foreach (int port in new[] { 9, 7 })
            for (int attempt = 0; attempt < 3; attempt++)
            {
                await udp.SendAsync(packet, packet.Length,
                    new IPEndPoint(broadcast, port));
                await Task.Delay(120);
            }
    }

    // ------------------------------------------------------------------
    // 4) Ping loss / jitter monitor
    // ------------------------------------------------------------------

    /// <summary>Sequential pings (jitter is meaningless in parallel).
    /// Count is capped by the caller; each probe times out at 800 ms.</summary>
    public static async Task<string> PingMonitorAsync(
        string host, int count, Action<string>? progress = null)
    {
        count = Math.Clamp(count, 5, 60);
        var rtts = new List<long>();
        int lost = 0;
        using var ping = new Ping();
        for (int i = 0; i < count; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(host, 800);
                if (reply.Status == IPStatus.Success) rtts.Add(reply.RoundtripTime);
                else lost++;
            }
            catch { lost++; }
            if ((i + 1) % 10 == 0 && i + 1 < count)
                progress?.Invoke(L.T(
                    $"... {i + 1}/{count} (فقد {lost})",
                    $"... {i + 1}/{count} (lost {lost})"));
            if (i + 1 < count) await Task.Delay(200);
        }

        double lossPct = 100.0 * lost / count;
        var lines = new List<string>
        {
            L.T($"الهدف: {host} — {count} محاولة",
                $"Target: {host} — {count} probes"),
            L.T($"وصل: {rtts.Count} | فقد: {lost} ({lossPct:N1}%)",
                $"Received: {rtts.Count} | Lost: {lost} ({lossPct:N1}%)")
        };
        if (rtts.Count > 0)
        {
            double avg = rtts.Average();
            double jitter = rtts.Count > 1
                ? Enumerable.Range(1, rtts.Count - 1)
                    .Average(i => Math.Abs(rtts[i] - rtts[i - 1]))
                : 0;
            double stdDev = Math.Sqrt(rtts.Average(r => (r - avg) * (r - avg)));
            lines.Add(L.T(
                $"الزمن: أقل {rtts.Min()} | متوسط {avg:N1} | أعلى {rtts.Max()} مللي ثانية",
                $"RTT: min {rtts.Min()} | avg {avg:N1} | max {rtts.Max()} ms"));
            lines.Add(L.T(
                $"الاهتزاز (متوسط الفرق بين ردين متتاليين): {jitter:N1} مللي ثانية | الانحراف: {stdDev:N1}",
                $"Jitter (mean gap between consecutive replies): {jitter:N1} ms | std-dev {stdDev:N1} ms"));
            lines.Add(lossPct == 0 && jitter < 10
                ? L.T("✅ اتصال مستقر.", "✅ Stable connection.")
                : lossPct >= 10
                    ? L.T("⚠️ فقد عالي — جرّب كابل بدل واي فاي، أو قرّب من الراوتر.",
                          "⚠️ High loss — try a cable instead of Wi-Fi, or move closer to the router.")
                    : L.T("ℹ️ فيه اهتزاز/فقد بسيط؛ ممكن يبان في المكالمات والألعاب.",
                          "ℹ️ Some jitter/loss; may show in calls and games."));
        }
        else
        {
            lines.Add(L.T(
                "⚠️ مفيش أي رد. الجهاز/الموقع ممكن يكون قافل Ping أصلاً، فده مش دليل قاطع إنه واقع.",
                "⚠️ No replies at all. The host may simply block ping, so this alone does not prove it is down."));
        }
        return string.Join("\n", lines);
    }

    // ------------------------------------------------------------------
    // 5) DNS over HTTPS lookup (read-only; system DNS untouched)
    // ------------------------------------------------------------------

    private static readonly (string Name, string Url)[] DohProviders =
    {
        ("Cloudflare (1.1.1.1)", "https://cloudflare-dns.com/dns-query"),
        ("Google (8.8.8.8)", "https://dns.google/resolve")
    };

    public static string DohProviderName(int provider) =>
        DohProviders[Math.Clamp(provider, 0, DohProviders.Length - 1)].Name;

    private static string DnsTypeName(int type) => type switch
    {
        1 => "A", 2 => "NS", 5 => "CNAME", 15 => "MX",
        16 => "TXT", 28 => "AAAA", 257 => "CAA", _ => "TYPE" + type
    };

    public static async Task<string> DohQueryAsync(
        string domain, string recordType, int provider)
    {
        if (!IsValidDomain(domain))
            throw new InvalidOperationException(L.T(
                "اسم نطاق غير صالح.", "Invalid domain name."));
        if (recordType is not ("A" or "AAAA" or "CNAME" or "MX" or "TXT" or "NS"))
            throw new InvalidOperationException("Unsupported record type.");
        var (providerName, baseUrl) =
            DohProviders[Math.Clamp(provider, 0, DohProviders.Length - 1)];
        string url = $"{baseUrl}?name={Uri.EscapeDataString(domain.Trim().TrimEnd('.'))}"
                   + $"&type={recordType}";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.Accept.ParseAdd("application/dns-json");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DjnToolbox");
        using var response = await http.GetAsync(
            url, HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(L.T(
                $"مزود DoH رد بخطأ {(int)response.StatusCode}.",
                $"DoH provider answered HTTP {(int)response.StatusCode}."));
        // Bounded read: a DNS JSON answer is small; refuse anything huge.
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > 256 * 1024)
                throw new InvalidOperationException(L.T(
                    "رد DoH أكبر من الحد المسموح، فوقفنا.",
                    "DoH response exceeded the size limit; stopped."));
            buffer.Write(chunk, 0, read);
        }

        using var doc = JsonDocument.Parse(buffer.ToArray(),
            new JsonDocumentOptions { MaxDepth = 16 });
        var root = doc.RootElement;
        int status = root.TryGetProperty("Status", out var statusEl)
            && statusEl.TryGetInt32(out int s) ? s : -1;
        string statusText = status switch
        {
            0 => "NOERROR", 2 => "SERVFAIL", 3 => "NXDOMAIN (not found)",
            5 => "REFUSED", _ => "status " + status
        };
        var lines = new List<string>
        {
            $"{domain}  {recordType}  via {providerName}",
            L.T($"الحالة: {statusText}", $"Status: {statusText}"),
            ""
        };
        int answers = 0;
        if (root.TryGetProperty("Answer", out var answerEl)
            && answerEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var answer in answerEl.EnumerateArray().Take(50))
            {
                string name = answer.TryGetProperty("name", out var n)
                    ? n.GetString() ?? "" : "";
                int type = answer.TryGetProperty("type", out var t)
                    && t.TryGetInt32(out int tv) ? tv : 0;
                long ttl = answer.TryGetProperty("TTL", out var ttlEl)
                    && ttlEl.TryGetInt64(out long ttlValue) ? ttlValue : 0;
                string data = answer.TryGetProperty("data", out var d)
                    ? d.GetString() ?? "" : "";
                lines.Add($"{DnsTypeName(type),-6} TTL {ttl,-8} {name} -> {data}");
                answers++;
            }
        }
        if (answers == 0)
            lines.Add(L.T("مفيش إجابات من النوع ده للنطاق ده.",
                          "No answers of this type for this domain."));
        lines.Add("");
        lines.Add(L.T(
            "ℹ️ الاستعلام راح للمزود اللي اخترته عبر HTTPS، ومتغيرش DNS الجهاز. المزود نفسه شاف الاستعلام.",
            "ℹ️ The query went to the provider you picked over HTTPS; system DNS was not changed. That provider saw the query."));
        return string.Join("\n", lines);
    }

    // ------------------------------------------------------------------
    // 6) TLS certificate inspection
    // ------------------------------------------------------------------

    /// <summary>Connects once, captures the certificate even if invalid
    /// (nothing is sent beyond the handshake) and reports expiry and any
    /// validation errors honestly. Revocation is not checked.</summary>
    public static async Task<string> TlsCertificateAsync(string host, int port)
    {
        if (!NetworkTools.IsValidHost(host) || port is < 1 or > 65535)
            throw new InvalidOperationException(L.T(
                "عنوان أو منفذ غير صالح.", "Invalid host or port."));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, cts.Token);

        X509Certificate2? captured = null;
        SslPolicyErrors policyErrors = SslPolicyErrors.None;
        var chainStatuses = new List<string>();
        using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false,
            (sender, certificate, chain, errors) =>
            {
                policyErrors = errors;
                if (certificate != null)
                    captured = new X509Certificate2(certificate);
                if (chain != null)
                    chainStatuses.AddRange(chain.ChainStatus
                        .Select(s => s.StatusInformation.Trim())
                        .Where(s => s.Length > 0));
                return true; // inspect only; no data is exchanged
            });
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        }, cts.Token);

        using var cert = captured
            ?? throw new InvalidOperationException(L.T(
                "الخادم مبعتش شهادة.", "The server sent no certificate."));
        double daysLeft = (cert.NotAfter - DateTime.Now).TotalDays;
        string san = cert.Extensions["2.5.29.17"]?.Format(false) ?? "-";
        string keyInfo;
        using (var rsa = cert.GetRSAPublicKey())
        using (var ecdsa = cert.GetECDsaPublicKey())
        {
            keyInfo = rsa != null ? $"RSA {rsa.KeySize}-bit"
                : ecdsa != null ? $"ECDSA {ecdsa.KeySize}-bit"
                : cert.PublicKey.Oid.FriendlyName ?? "?";
        }
        var lines = new List<string>
        {
            $"{host}:{port} — {ssl.SslProtocol} / {ssl.NegotiatedCipherSuite}",
            "",
            $"{L.T("الموضوع", "Subject")}: {cert.Subject}",
            $"{L.T("الأسماء البديلة (SAN)", "Subject alternative names")}: {san}",
            $"{L.T("المُصدِر", "Issuer")}: {cert.Issuer}",
            $"{L.T("صالحة من", "Valid from")}: {cert.NotBefore:yyyy-MM-dd HH:mm}",
            $"{L.T("تنتهي", "Expires")}: {cert.NotAfter:yyyy-MM-dd HH:mm}",
            daysLeft < 0
                ? L.T($"⛔ الشهادة منتهية من {Math.Abs(daysLeft):N0} يوم!",
                      $"⛔ Certificate expired {Math.Abs(daysLeft):N0} day(s) ago!")
                : L.T($"المتبقي: {daysLeft:N0} يوم{(daysLeft < 30 ? "  ⚠️ قربت تنتهي" : "  ✅")}",
                      $"Remaining: {daysLeft:N0} day(s){(daysLeft < 30 ? "  ⚠️ expiring soon" : "  ✅")}"),
            $"{L.T("المفتاح", "Key")}: {keyInfo} | {L.T("التوقيع", "Signature")}: {cert.SignatureAlgorithm.FriendlyName}",
            $"Serial: {cert.SerialNumber}",
            $"SHA-256: {cert.GetCertHashString(HashAlgorithmName.SHA256)}",
            "",
            policyErrors == SslPolicyErrors.None
                ? L.T("✅ التحقق الأساسي سليم (سلسلة الثقة والاسم والتاريخ).",
                      "✅ Basic validation passed (chain, name, dates).")
                : L.T($"⚠️ أخطاء تحقق: {policyErrors}",
                      $"⚠️ Validation errors: {policyErrors}")
        };
        lines.AddRange(chainStatuses.Distinct().Select(s => "  • " + s));
        lines.Add(L.T(
            "ℹ️ فحص الإلغاء (Revocation) متعملش هنا؛ الشهادة ممكن تكون ملغية رغم سلامة الباقي.",
            "ℹ️ Revocation was not checked here; a revoked certificate could still look fine above."));
        return string.Join("\n", lines);
    }

    // ------------------------------------------------------------------
    // 7) Website blocking via hosts (Djn-managed block, backups, admin)
    // ------------------------------------------------------------------

    private const string HostsBlockStart = "# >>> Djn blocked sites (managed by Djn) >>>";
    private const string HostsBlockEnd = "# <<< Djn blocked sites <<<";
    private const int MaxBlockedDomains = 200;
    private const int MaxHostsBackups = 20;

    public static string HostsPath => Path.Combine(
        Environment.SystemDirectory, "drivers", "etc", "hosts");

    private static List<string> ReadHostsLines() =>
        File.Exists(HostsPath)
            ? File.ReadAllLines(HostsPath, Encoding.UTF8).ToList()
            : new List<string>();

    /// <summary>Domains inside the Djn block only. Lines outside the
    /// markers are never touched by this tool.</summary>
    public static List<string> BlockedDomains()
    {
        var domains = new List<string>();
        bool inside = false;
        foreach (string line in ReadHostsLines())
        {
            string trimmed = line.Trim();
            if (trimmed == HostsBlockStart) { inside = true; continue; }
            if (trimmed == HostsBlockEnd) { inside = false; continue; }
            if (!inside || trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;
            string[] parts = trimmed.Split(
                new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2
                && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1"))
                domains.Add(parts[1].ToLowerInvariant());
        }
        return domains.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string BackupHosts()
    {
        string dir = Path.GetDirectoryName(HostsPath)!;
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture);
        string backup = Path.Combine(dir, $"hosts.djn-backup-{stamp}");
        for (int i = 1; File.Exists(backup); i++)
            backup = Path.Combine(dir, $"hosts.djn-backup-{stamp}-{i}");
        File.Copy(HostsPath, backup);
        // Keep only the newest Djn backups so etc stays tidy.
        var old = HostsBackups();
        foreach (string stale in old.Skip(MaxHostsBackups))
        {
            try { File.Delete(Path.Combine(dir, stale)); }
            catch { /* locked backup stays; not fatal */ }
        }
        return Path.GetFileName(backup);
    }

    public static List<string> HostsBackups()
    {
        string dir = Path.GetDirectoryName(HostsPath)!;
        if (!Directory.Exists(dir)) return new List<string>();
        return Directory.EnumerateFiles(dir, "hosts.djn-backup-*")
            .Select(Path.GetFileName)
            .Where(name => name != null && IsHostsBackupName(name))
            .Select(name => name!)
            .OrderByDescending(name => name, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsHostsBackupName(string name)
    {
        // hosts.djn-backup-yyyyMMdd-HHmmss[-n]
        const string prefix = "hosts.djn-backup-";
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) return false;
        string rest = name[prefix.Length..];
        string[] parts = rest.Split('-');
        return parts.Length is 2 or 3
            && parts[0].Length == 8 && parts[0].All(char.IsAsciiDigit)
            && parts[1].Length == 6 && parts[1].All(char.IsAsciiDigit)
            && (parts.Length == 2 || parts[2].All(char.IsAsciiDigit));
    }

    private static void WriteHostsBlock(List<string> blocked)
    {
        var lines = ReadHostsLines();
        int start = lines.FindIndex(l => l.Trim() == HostsBlockStart);
        int end = lines.FindIndex(l => l.Trim() == HostsBlockEnd);
        if ((start < 0) != (end < 0) || (start >= 0 && end < start))
            throw new InvalidOperationException(L.T(
                "علامات كتلة دجن في ملف hosts مش سليمة، فمش هنعدّل حاجة. صلّحها يدوياً أو استرجع نسخة احتياطية.",
                "The Djn block markers in hosts are malformed, so nothing was changed. Fix them manually or restore a backup."));

        var block = new List<string> { HostsBlockStart };
        block.AddRange(blocked
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Select(d => $"0.0.0.0 {d}"));
        block.Add(HostsBlockEnd);

        List<string> output;
        if (start >= 0)
        {
            output = lines.Take(start).Concat(block)
                .Concat(lines.Skip(end + 1)).ToList();
        }
        else
        {
            output = lines.ToList();
            if (output.Count > 0 && output[^1].Trim().Length > 0)
                output.Add("");
            output.AddRange(block);
        }

        string dir = Path.GetDirectoryName(HostsPath)!;
        string temp = Path.Combine(dir,
            "hosts.djn-tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(temp,
                string.Join("\r\n", output) + "\r\n", Encoding.UTF8);
            if (File.Exists(HostsPath)) File.Replace(temp, HostsPath, null);
            else File.Move(temp, HostsPath);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch { /* temp cleanup only */ }
        }
        InternalTools.FlushDns();
    }

    private static bool DomainMappedOutsideBlock(string domain)
    {
        bool inside = false;
        foreach (string line in ReadHostsLines())
        {
            string trimmed = line.Trim();
            if (trimmed == HostsBlockStart) { inside = true; continue; }
            if (trimmed == HostsBlockEnd) { inside = false; continue; }
            if (inside || trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;
            string[] parts = trimmed.Split(
                new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2
                && parts.Skip(1).Any(p => p.Equals(
                    domain, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    /// <summary>Add a domain (and optionally its www form) to the Djn
    /// block. Backs hosts up first. Caller must already be admin.</summary>
    public static string AddBlockedDomain(string domain, bool includeWww)
    {
        domain = domain.Trim().TrimEnd('.').ToLowerInvariant();
        if (!IsValidDomain(domain))
            throw new InvalidOperationException(L.T(
                "اسم موقع غير صالح. اكتب النطاق بس زي example.com من غير https أو مسارات.",
                "Invalid site name. Type the domain only, like example.com, without https or paths."));
        string tld = domain.Split('.')[^1];
        if (domain == "localhost" || tld is "local" or "lan" or "home"
                or "internal" or "corp")
            throw new InvalidOperationException(L.T(
                "ده اسم شبكة محلية، وحجبه ممكن يبوّظ أجهزة/خدمات عندك، فرفضنا.",
                "That is a local-network name; blocking it could break your own devices/services, so it was refused."));

        var wanted = new List<string> { domain };
        if (includeWww && !domain.StartsWith("www.", StringComparison.Ordinal))
            wanted.Add("www." + domain);
        foreach (string candidate in wanted)
            if (DomainMappedOutsideBlock(candidate))
                throw new InvalidOperationException(L.T(
                    $"{candidate} موجود أصلاً في hosts بره كتلة دجن، فمش هنلمسه.",
                    $"{candidate} already exists in hosts outside the Djn block, so it was left untouched."));

        var blocked = BlockedDomains();
        var added = wanted.Where(w => !blocked.Contains(
            w, StringComparer.OrdinalIgnoreCase)).ToList();
        if (added.Count == 0)
            return L.T("الموقع محجوب أصلاً من دجن.", "Already blocked by Djn.");
        if (blocked.Count + added.Count > MaxBlockedDomains)
            throw new InvalidOperationException(L.T(
                $"الحد الأقصى {MaxBlockedDomains} نطاق محجوب.",
                $"Limit is {MaxBlockedDomains} blocked domains."));

        string backup = BackupHosts();
        blocked.AddRange(added);
        WriteHostsBlock(blocked);
        return L.T(
            $"✅ اتحجب: {string.Join(", ", added)}\nنسخة احتياطية قبل التعديل: {backup}\nملحوظة: متصفح بيستخدم DNS مشفر (DoH) أو تطبيق بيعدّي hosts ممكن يفتح الموقع رغم الحجب.",
            $"✅ Blocked: {string.Join(", ", added)}\nBackup taken first: {backup}\nNote: a browser using encrypted DNS (DoH), or an app that bypasses hosts, may still open the site.");
    }

    public static string RemoveBlockedDomains(IReadOnlyCollection<string> domains)
    {
        var blocked = BlockedDomains();
        var removing = blocked.Where(d => domains.Contains(
            d, StringComparer.OrdinalIgnoreCase)).ToList();
        if (removing.Count == 0)
            return L.T("مفيش حاجة من الاختيار محجوبة أصلاً.",
                       "None of the selection was blocked.");
        string backup = BackupHosts();
        WriteHostsBlock(blocked.Except(removing,
            StringComparer.OrdinalIgnoreCase).ToList());
        return L.T(
            $"✅ اتشال الحجب عن: {string.Join(", ", removing)}\nنسخة احتياطية قبل التعديل: {backup}",
            $"✅ Unblocked: {string.Join(", ", removing)}\nBackup taken first: {backup}");
    }

    /// <summary>Restore one Djn backup over hosts. The current hosts is
    /// backed up first, so restoring is itself reversible.</summary>
    public static string RestoreHostsBackup(string backupFileName)
    {
        if (!IsHostsBackupName(backupFileName))
            throw new InvalidOperationException(L.T(
                "اسم نسخة احتياطية غير صالح.", "Invalid backup name."));
        string dir = Path.GetDirectoryName(HostsPath)!;
        string source = Path.Combine(dir, backupFileName);
        if (!File.Exists(source))
            throw new InvalidOperationException(L.T(
                "النسخة الاحتياطية مش موجودة.", "Backup file not found."));
        if (new FileInfo(source).Length > 4 * 1024 * 1024)
            throw new InvalidOperationException(L.T(
                "النسخة الاحتياطية كبيرة بشكل غير طبيعي، فوقفنا.",
                "Backup is abnormally large; stopped."));
        string safety = BackupHosts();
        string temp = Path.Combine(dir,
            "hosts.djn-tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.Copy(source, temp);
            File.Replace(temp, HostsPath, null);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch { /* temp cleanup only */ }
        }
        InternalTools.FlushDns();
        return L.T(
            $"✅ اتسترجعت {backupFileName}.\nالحالة اللي قبل الاسترجاع اتحفظت في: {safety}",
            $"✅ Restored {backupFileName}.\nThe pre-restore state was saved as: {safety}");
    }

    // ------------------------------------------------------------------
    // 8) Privacy usage log (camera / microphone / location timestamps)
    // ------------------------------------------------------------------

    /// <summary>Aggregated last-used timestamps from the CapabilityAccess
    /// Manager consent store. Windows keeps only the last start/stop per
    /// app, not a full history, and the report says so.</summary>
    public static string PrivacyUsageReport()
    {
        var capabilities = new[]
        {
            ("webcam", "الكاميرا", "Camera"),
            ("microphone", "المايكروفون", "Microphone"),
            ("location", "الموقع", "Location")
        };
        const string root =
            @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
        var lines = new List<string>();

        foreach (var (keyName, ar, en) in capabilities)
        {
            lines.Add($"=== {L.T(ar, en)} ===");
            using var baseKey = RegistryKey.OpenBaseKey(
                RegistryHive.CurrentUser, RegistryView.Registry64);
            using var capKey = baseKey.OpenSubKey(root + "\\" + keyName);
            if (capKey == null)
            {
                lines.Add(L.T("مفيش بيانات مسجلة.", "No recorded data."));
                lines.Add("");
                continue;
            }
            string? global = capKey.GetValue("Value")?.ToString();
            if (global != null)
                lines.Add(L.T($"الإعداد العام: {global}",
                              $"Global setting: {global}"));

            var apps = new List<(string App, DateTime? Start, DateTime? Stop,
                bool InUse)>();
            void ReadApp(string displayName, RegistryKey appKey)
            {
                DateTime? start = FileTimeValue(appKey, "LastUsedTimeStart");
                DateTime? stop = FileTimeValue(appKey, "LastUsedTimeStop");
                if (start == null && stop == null) return;
                bool inUse = start != null && (stop == null || start > stop);
                apps.Add((displayName, start, stop, inUse));
            }
            foreach (string subName in capKey.GetSubKeyNames())
            {
                using var sub = capKey.OpenSubKey(subName);
                if (sub == null) continue;
                if (subName.Equals("NonPackaged",
                        StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string appName in sub.GetSubKeyNames())
                    {
                        using var appKey = sub.OpenSubKey(appName);
                        if (appKey != null)
                            ReadApp(appName.Replace('#', '\\'), appKey);
                    }
                }
                else ReadApp(subName, sub);
            }

            if (apps.Count == 0)
            {
                lines.Add(L.T(
                    "مفيش طوابع استخدام مسجلة (ممكن محصلش استخدام، أو الويندوز مسجّلش).",
                    "No usage timestamps recorded (maybe never used, or Windows did not record it)."));
            }
            else
            {
                int inUseCount = apps.Count(a => a.InUse);
                DateTime? last = apps.Max(a => a.Start);
                lines.Add(L.T(
                    $"برامج ليها سجل: {apps.Count} | شغالة دلوقتي حسب السجل: {inUseCount}"
                    + (last != null ? $" | آخر استخدام: {last:yyyy-MM-dd HH:mm}" : ""),
                    $"Apps with a record: {apps.Count} | In use now per record: {inUseCount}"
                    + (last != null ? $" | Last used: {last:yyyy-MM-dd HH:mm}" : "")));
                foreach (var app in apps
                             .OrderByDescending(a => a.Start ?? DateTime.MinValue)
                             .Take(12))
                {
                    string when = app.InUse
                        ? L.T($"شغال من {app.Start:yyyy-MM-dd HH:mm}",
                              $"in use since {app.Start:yyyy-MM-dd HH:mm}")
                        : app.Start != null && app.Stop != null
                            ? $"{app.Start:yyyy-MM-dd HH:mm} -> {app.Stop:HH:mm}"
                              + $" ({(app.Stop.Value - app.Start.Value).TotalMinutes:N0} min)"
                            : $"{app.Start:yyyy-MM-dd HH:mm}";
                    lines.Add($"  {(app.InUse ? "🔴" : "•")} {Shorten(app.App, 70)}");
                    lines.Add($"      {when}");
                }
                if (apps.Count > 12)
                    lines.Add(L.T($"  ... و{apps.Count - 12} برنامج كمان بسجل أقدم.",
                                  $"  ... and {apps.Count - 12} more with older records."));
            }
            lines.Add("");
        }
        lines.Add(L.T(
            "ℹ️ الويندوز بيحتفظ بآخر بداية/نهاية لكل برنامج بس، مش سجل كامل. غياب برنامج مش دليل إنه مستخدمش الحساس أبداً، وبرامج سطح المكتب بتظهر بمسارها.",
            "ℹ️ Windows keeps only the last start/stop per app, not a full history. A missing app is not proof it never used the sensor; desktop apps appear by path."));
        return string.Join("\n", lines);
    }

    private static DateTime? FileTimeValue(RegistryKey key, string name)
    {
        try
        {
            object? raw = key.GetValue(name);
            if (raw == null) return null;
            long value = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            if (value <= 0) return null;
            return DateTime.FromFileTimeUtc(value).ToLocalTime();
        }
        catch { return null; }
    }

    private static string Shorten(string text, int max) =>
        text.Length <= max ? text : "..." + text[^(max - 3)..];

    // ------------------------------------------------------------------
    // 9) PDF device report (English text; bilingual document title)
    // ------------------------------------------------------------------

    /// <summary>Drawn text is English/numbers only because PDFsharp does
    /// not shape Arabic; the bilingual title lives in the PDF metadata.
    /// Non-ASCII characters in names are shown as '?'.</summary>
    public static string SaveDevicePdfReport(string folder)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException(folder);
        string path = Path.Combine(folder,
            $"Djn-Device-Report-{DateTime.Now:yyyyMMdd-HHmm}.pdf");

        var sections = new List<(string Title, List<string> Lines)>();
        var (_, ramTotal, ramFree) = SystemInfo.RamUsage();
        sections.Add(("Device", new List<string>
        {
            $"Name: {Environment.MachineName}",
            $"Windows: {SystemInfo.WindowsVersion()}",
            $"CPU: {SystemInfo.CpuName()} ({Environment.ProcessorCount} threads)",
            $"RAM: {SystemInfo.FormatBytes(ramTotal)} total, {SystemInfo.FormatBytes(ramFree)} free",
            $"Uptime: {SystemInfo.Uptime():d\\.hh\\:mm}",
            $"Health score: {SystemInfo.HealthScore()}/100"
        }));
        var gpus = WmiTools.VideoControllers();
        if (gpus.Count > 0) sections.Add(("Graphics", gpus));
        sections.Add(("Drives", SystemInfo.FixedDrives().Select(d =>
            $"{d.Name} {SystemInfo.FormatBytes(d.TotalSize)} total, "
            + $"{SystemInfo.FormatBytes(d.AvailableFreeSpace)} free").ToList()));
        var battery = InternalTools.BatterySnapshot();
        if (battery != null)
            sections.Add(("Battery", new List<string>
            {
                $"Charge: {battery.Value.Charge}%"
                + (battery.Value.Health is double health
                    ? $", health {health:N1}%" : "")
            }));
        var adapters = NetworkTools.AdapterInfo();
        if (adapters.Count > 0) sections.Add(("Network", adapters));
        sections.Add(("Top processes by memory",
            SystemInfo.TopProcessesByMemory(12).Select(p =>
            {
                try
                {
                    return $"{p.ProcessName}  {SystemInfo.FormatBytes(p.WorkingSet64)}";
                }
                catch { return p.ProcessName; }
                finally { p.Dispose(); }
            }).ToList()));
        var startup = WmiTools.StartupItems().Take(20).ToList();
        if (startup.Count > 0) sections.Add(("Startup programs", startup));
        sections.Add(("Security", InternalTools.DefenderStatus()
            .Split('\n').Select(StripEmoji).ToList()));

        using var document = new PdfDocument();
        document.Info.Title = "Djn Device Report / تقرير جهاز دجن";
        document.Info.Author = "Djn";
        document.Info.Subject = "Device report generated by Djn";
        var titleFont = new XFont("Arial", 18, XFontStyleEx.Bold);
        var headingFont = new XFont("Arial", 13, XFontStyleEx.Bold);
        var bodyFont = new XFont("Arial", 10.5);
        var footerFont = new XFont("Arial", 8.5);

        PdfPage page = document.AddPage();
        page.Size = PageSize.A4;
        XGraphics gfx = XGraphics.FromPdfPage(page);
        const double margin = 42;
        double width = page.Width.Point - margin * 2;
        double y = margin;
        int pageNumber = 1;

        void NewPage()
        {
            gfx.DrawString($"Page {pageNumber}", footerFont, XBrushes.Gray,
                new XPoint(page.Width.Point / 2, page.Height.Point - 24),
                XStringFormats.Center);
            gfx.Dispose();
            page = document.AddPage();
            page.Size = PageSize.A4;
            gfx = XGraphics.FromPdfPage(page);
            y = margin;
            pageNumber++;
        }
        void EnsureSpace(double needed)
        {
            if (y + needed > page.Height.Point - margin) NewPage();
        }
        void DrawLine(string text, XFont font, double lineHeight)
        {
            foreach (string part in WrapPdfLine(gfx, AsciiOnly(text), font, width))
            {
                EnsureSpace(lineHeight);
                gfx.DrawString(part, font, XBrushes.Black,
                    new XPoint(margin, y), XStringFormats.TopLeft);
                y += lineHeight;
            }
        }

        DrawLine("Djn Device Report", titleFont, 26);
        DrawLine($"Generated {DateTime.Now:yyyy-MM-dd HH:mm} by Djn "
                 + $"v{SelfUpdate.CurrentVersion}", bodyFont, 16);
        y += 8;
        foreach (var (title, lines) in sections)
        {
            EnsureSpace(30);
            y += 6;
            DrawLine(title, headingFont, 20);
            foreach (string line in lines) DrawLine(line, bodyFont, 15);
        }
        gfx.DrawString($"Page {pageNumber}", footerFont, XBrushes.Gray,
            new XPoint(page.Width.Point / 2, page.Height.Point - 24),
            XStringFormats.Center);
        gfx.Dispose();
        document.Save(path);
        return path;
    }

    private static IEnumerable<string> WrapPdfLine(
        XGraphics gfx, string text, XFont font, double maxWidth)
    {
        if (text.Length == 0) { yield return ""; yield break; }
        string current = "";
        foreach (string word in text.Split(' '))
        {
            string candidate = current.Length == 0 ? word : current + " " + word;
            if (gfx.MeasureString(candidate, font).Width <= maxWidth)
            {
                current = candidate;
                continue;
            }
            if (current.Length > 0) yield return current;
            // A single token longer than the page gets hard-split.
            string remaining = word;
            while (gfx.MeasureString(remaining, font).Width > maxWidth
                   && remaining.Length > 1)
            {
                int fit = Math.Max(1, (int)(remaining.Length * maxWidth
                    / gfx.MeasureString(remaining, font).Width));
                yield return remaining[..fit];
                remaining = remaining[fit..];
            }
            current = remaining;
        }
        if (current.Length > 0) yield return current;
    }

    private static string AsciiOnly(string text) =>
        new(text.Select(c => c is >= ' ' and <= '~' ? c : '?').ToArray());

    private static string StripEmoji(string text) =>
        AsciiOnly(text).TrimStart('?', ' ');

    // ------------------------------------------------------------------
    // 10) User environment variables (HKCU\Environment only)
    // ------------------------------------------------------------------

    public sealed record EnvVar(string Name, string Value, string Kind);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hwnd, uint message, IntPtr wParam, string lParam,
        uint flags, uint timeout, out IntPtr result);

    private static void BroadcastSettingChange(string area)
    {
        try
        {
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero,
                area, 0x0002, 2000, out _);
        }
        catch { /* broadcast is best-effort */ }
    }

    public static bool IsValidEnvName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 128
        && (char.IsAsciiLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    public static List<EnvVar> UserEnvironmentVariables()
    {
        var result = new List<EnvVar>();
        using var key = Registry.CurrentUser.OpenSubKey("Environment");
        if (key == null) return result;
        foreach (string name in key.GetValueNames().OrderBy(n => n,
                     StringComparer.OrdinalIgnoreCase))
        {
            string value = key.GetValue(name, "",
                RegistryValueOptions.DoNotExpandEnvironmentNames)
                ?.ToString() ?? "";
            result.Add(new EnvVar(name, value, key.GetValueKind(name).ToString()));
        }
        return result;
    }

    public static void SetUserEnvironmentVariable(string name, string value)
    {
        if (!IsValidEnvName(name))
            throw new InvalidOperationException(L.T(
                "اسم متغير غير صالح (حروف وأرقام و_ بس، وميبدأش برقم).",
                "Invalid variable name (letters, digits and _ only, not starting with a digit)."));
        if (value.Length > 8192)
            throw new InvalidOperationException(L.T(
                "القيمة أطول من 8192 حرف، فوقفنا.",
                "Value is longer than 8192 characters; stopped."));
        if (value.Any(c => c < ' ' && c != '\t'))
            throw new InvalidOperationException(L.T(
                "القيمة فيها حروف تحكم غير مسموحة.",
                "Value contains disallowed control characters."));
        using var key = Registry.CurrentUser.CreateSubKey("Environment",
            writable: true);
        var kind = value.Contains('%')
            ? RegistryValueKind.ExpandString
            : key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)
                ? key.GetValueKind(name)
                : RegistryValueKind.String;
        if (kind is not (RegistryValueKind.String
                         or RegistryValueKind.ExpandString))
            kind = RegistryValueKind.String;
        key.SetValue(name, value, kind);
        BroadcastSettingChange("Environment");
    }

    public static void DeleteUserEnvironmentVariable(string name)
    {
        if (!IsValidEnvName(name))
            throw new InvalidOperationException(L.T(
                "اسم متغير غير صالح.", "Invalid variable name."));
        using var key = Registry.CurrentUser.OpenSubKey("Environment",
            writable: true);
        if (key == null
            || !key.GetValueNames().Contains(name,
                StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T(
                "المتغير مش موجود أصلاً.", "Variable does not exist."));
        key.DeleteValue(name);
        BroadcastSettingChange("Environment");
    }

    // ------------------------------------------------------------------
    // 11) Default file-association audit (read-only)
    // ------------------------------------------------------------------

    /// <summary>Windows protects UserChoice with a hash, so associations
    /// cannot be set from here; this audit shows what opens what and
    /// flags handlers whose program file is gone.</summary>
    public static string FileAssociationAudit()
    {
        string[] extensions =
        {
            ".pdf", ".txt", ".md", ".jpg", ".png", ".gif", ".mp3", ".mp4",
            ".zip", ".rar", ".7z", ".docx", ".xlsx", ".pptx", ".csv",
            ".html", ".htm"
        };
        var lines = new List<string>();
        foreach (string ext in extensions)
        {
            string? progId = null;
            string source = "";
            using (var userChoice = Registry.CurrentUser.OpenSubKey(
                       $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{ext}\UserChoice"))
            {
                progId = userChoice?.GetValue("ProgId")?.ToString();
                if (!string.IsNullOrWhiteSpace(progId))
                    source = L.T("اختيارك", "your choice");
            }
            if (string.IsNullOrWhiteSpace(progId))
            {
                using var extKey = Registry.ClassesRoot.OpenSubKey(ext);
                progId = extKey?.GetValue("")?.ToString();
                source = L.T("افتراضي النظام", "system default");
            }
            if (string.IsNullOrWhiteSpace(progId))
            {
                lines.Add($"{ext,-6} " + L.T("⚠️ مفيش برنامج افتراضي",
                                             "⚠️ no default app"));
                continue;
            }
            string? friendly = null;
            string? command = null;
            using (var progKey = Registry.ClassesRoot.OpenSubKey(progId))
            {
                friendly = progKey?.GetValue("")?.ToString();
                using var commandKey = progKey?.OpenSubKey(@"shell\open\command");
                command = commandKey?.GetValue("")?.ToString();
            }
            string label = !string.IsNullOrWhiteSpace(friendly)
                           && !friendly.StartsWith('@')
                ? friendly : progId;
            string handler = ExtractHandlerPath(command);
            string state = handler.Length == 0
                ? L.T("ℹ️ من غير أمر فتح مباشر (تطبيق متجر غالباً)",
                      "ℹ️ no direct open command (likely a Store app)")
                : File.Exists(handler)
                    ? "✅ " + Path.GetFileName(handler)
                    : L.T($"⚠️ البرنامج مش موجود: {handler}",
                          $"⚠️ handler missing: {handler}");
            lines.Add($"{ext,-6} {Shorten(label, 42)} ({source})");
            lines.Add($"       {state}");
        }
        lines.Add("");
        lines.Add(L.T(
            "ℹ️ تدقيق بس، مفيش تعديل: الويندوز بيحمي الارتباطات الافتراضية، والتغيير الرسمي من الإعدادات > التطبيقات الافتراضية.",
            "ℹ️ Audit only, nothing changed: Windows protects default associations; change them in Settings > Default apps."));
        return string.Join("\n", lines);
    }

    private static string ExtractHandlerPath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "";
        string text = Environment.ExpandEnvironmentVariables(command.Trim());
        if (text.StartsWith('"'))
        {
            int close = text.IndexOf('"', 1);
            return close > 1 ? text[1..close] : "";
        }
        int exeEnd = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeEnd > 0) return text[..(exeEnd + 4)].Trim();
        int space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }

    // ------------------------------------------------------------------
    // 12) Context-menu entries (Djn's own keys only)
    // ------------------------------------------------------------------

    public sealed record ContextEntry(
        string Id, string LabelAr, string LabelEn,
        string ScopeAr, string ScopeEn, bool Installed, string Command);

    private sealed record ContextDef(
        string Id, string ScopeKey, string KeyName,
        string LabelAr, string LabelEn,
        string ScopeAr, string ScopeEn, Func<string, string> CommandFor);

    private static string ExePath =>
        Environment.ProcessPath
        ?? throw new InvalidOperationException("Executable path is unknown.");

    private static List<ContextDef> ContextDefs() => new()
    {
        new("open-file", "*", "DjnOpen",
            "فتح دجن", "Open Djn",
            "على أي ملف", "on any file",
            exe => $"\"{exe}\""),
        new("notepad-file", "*", "DjnNotepad",
            "فتح بالمفكرة (دجن)", "Open in Notepad (Djn)",
            "على أي ملف", "on any file",
            _ => $"\"{Path.Combine(Environment.SystemDirectory, "notepad.exe")}\" \"%1\""),
        new("open-folder", "Directory", "DjnOpen",
            "فتح دجن", "Open Djn",
            "على أي مجلد", "on any folder",
            exe => $"\"{exe}\""),
        new("open-background", @"Directory\Background", "DjnOpen",
            "فتح دجن", "Open Djn",
            "على خلفية مجلد", "on folder background",
            exe => $"\"{exe}\""),
        new("maintenance-background", @"Directory\Background",
            "DjnSilentMaintenance",
            "صيانة دجن الصامتة الآن", "Djn silent maintenance now",
            "على خلفية مجلد", "on folder background",
            exe => $"\"{exe}\" --silent-maintenance")
    };

    private static string ContextShellKey(ContextDef def) =>
        $@"Software\Classes\{def.ScopeKey}\shell\{def.KeyName}";

    public static List<ContextEntry> ContextMenuEntries()
    {
        string exe = ExePath;
        return ContextDefs().Select(def =>
        {
            string? command = null;
            using var key = Registry.CurrentUser.OpenSubKey(
                ContextShellKey(def) + @"\command");
            command = key?.GetValue("")?.ToString();
            return new ContextEntry(def.Id, def.LabelAr, def.LabelEn,
                def.ScopeAr, def.ScopeEn,
                Installed: command != null,
                Command: command ?? def.CommandFor(exe));
        }).ToList();
    }

    /// <summary>Add or remove one of Djn's own fixed entries. Only the
    /// exact HKCU keys above are ever written or deleted.</summary>
    public static void SetContextEntry(string id, bool install)
    {
        var def = ContextDefs().FirstOrDefault(d => d.Id == id)
            ?? throw new InvalidOperationException("Unknown context entry.");
        string shellKey = ContextShellKey(def);
        if (install)
        {
            string exe = ExePath;
            using var key = Registry.CurrentUser.CreateSubKey(shellKey,
                writable: true);
            key.SetValue("", L.T(def.LabelAr, def.LabelEn),
                RegistryValueKind.String);
            key.SetValue("Icon", exe, RegistryValueKind.String);
            using var commandKey = key.CreateSubKey("command", writable: true);
            commandKey.SetValue("", def.CommandFor(exe),
                RegistryValueKind.String);
        }
        else
        {
            using (var key = Registry.CurrentUser.OpenSubKey(
                       shellKey + @"\command"))
            {
                string? command = key?.GetValue("")?.ToString();
                if (command == null) return; // already absent
                // Refuse to delete a key someone repurposed to run
                // something that is neither Djn nor Notepad.
                if (!command.Contains("djn", StringComparison.OrdinalIgnoreCase)
                    && !command.Contains("notepad.exe",
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(L.T(
                        "الإدخال ده اتعدّل يدوياً وبقى يشغّل حاجة تانية، فمش هنحذفه من هنا.",
                        "This entry was hand-edited to run something else, so it was not deleted from here."));
            }
            Registry.CurrentUser.DeleteSubKeyTree(shellKey,
                throwOnMissingSubKey: false);
        }
    }

    // ------------------------------------------------------------------
    // 13) Per-user fonts (install / list / remove, no admin)
    // ------------------------------------------------------------------

    public sealed record UserFont(
        string RegistryName, string FileName, string FullPath,
        bool Exists, long Size);

    private const string UserFontsKey =
        @"Software\Microsoft\Windows NT\CurrentVersion\Fonts";

    private static string UserFontsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Fonts");

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int AddFontResourceEx(
        string fileName, uint flags, IntPtr reserved);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool RemoveFontResourceEx(
        string fileName, uint flags, IntPtr reserved);

    private static void BroadcastFontChange()
    {
        try
        {
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001D, IntPtr.Zero,
                "", 0x0002, 2000, out _);
        }
        catch { /* best-effort */ }
    }

    public static List<UserFont> UserFonts()
    {
        var result = new List<UserFont>();
        using var key = Registry.CurrentUser.OpenSubKey(UserFontsKey);
        if (key == null) return result;
        foreach (string name in key.GetValueNames().OrderBy(n => n,
                     StringComparer.OrdinalIgnoreCase))
        {
            string fileName = key.GetValue(name)?.ToString() ?? "";
            string fullPath = Path.IsPathRooted(fileName)
                ? fileName : Path.Combine(UserFontsDir, fileName);
            var info = new FileInfo(fullPath);
            result.Add(new UserFont(name, fileName, fullPath,
                info.Exists, info.Exists ? info.Length : 0));
        }
        return result;
    }

    private static bool HasFontMagic(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var magic = new byte[4];
            if (stream.Read(magic, 0, 4) != 4) return false;
            string tag = Encoding.ASCII.GetString(magic);
            return tag is "OTTO" or "true" or "typ1" or "ttcf"
                || (magic[0] == 0 && magic[1] == 1 && magic[2] == 0
                    && magic[3] == 0);
        }
        catch { return false; }
    }

    /// <summary>Install a font for the current user only: copy into the
    /// per-user fonts folder and register it under HKCU. System fonts
    /// (HKLM) are never touched.</summary>
    public static string InstallUserFont(string sourcePath)
    {
        var info = new FileInfo(sourcePath);
        if (!info.Exists)
            throw new InvalidOperationException(L.T(
                "ملف الخط مش موجود.", "Font file not found."));
        string ext = info.Extension.ToLowerInvariant();
        if (ext is not (".ttf" or ".otf" or ".ttc"))
            throw new InvalidOperationException(L.T(
                "الصيغ المدعومة: ttf وotf وttc بس.",
                "Supported formats: ttf, otf and ttc only."));
        if (info.Length > 50 * 1024 * 1024)
            throw new InvalidOperationException(L.T(
                "ملف الخط أكبر من 50 ميجا، فوقفنا.",
                "Font file is larger than 50 MB; stopped."));
        if (!HasFontMagic(sourcePath))
            throw new InvalidOperationException(L.T(
                "الملف ده مش خط حقيقي (بصمته الداخلية مش خط).",
                "This file is not a real font (bad internal signature)."));

        var families = new List<string>();
        using (var collection = new PrivateFontCollection())
        {
            collection.AddFontFile(sourcePath);
            families.AddRange(collection.Families
                .Select(f => f.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }
        if (families.Count == 0)
            throw new InvalidOperationException(L.T(
                "معرفناش نقرا اسم عيلة الخط من الملف.",
                "Could not read a font family name from the file."));

        Directory.CreateDirectory(UserFontsDir);
        string destName = info.Name;
        string destPath = Path.Combine(UserFontsDir, destName);
        if (File.Exists(destPath)
            && !FilesIdentical(sourcePath, destPath))
        {
            string hash;
            using (var stream = File.OpenRead(sourcePath))
                hash = Convert.ToHexString(
                    SHA256.HashData(stream))[..8].ToLowerInvariant();
            destName = $"{Path.GetFileNameWithoutExtension(info.Name)}-{hash}{ext}";
            destPath = Path.Combine(UserFontsDir, destName);
        }
        if (!File.Exists(destPath)) File.Copy(sourcePath, destPath);

        string suffix = ext == ".otf" ? " (OpenType)" : " (TrueType)";
        var registered = new List<string>();
        using (var key = Registry.CurrentUser.CreateSubKey(UserFontsKey,
                   writable: true))
        {
            foreach (string family in families)
            {
                string valueName = family + suffix;
                for (int i = 2;
                     key.GetValue(valueName) is string existing
                     && !existing.Equals(destName,
                         StringComparison.OrdinalIgnoreCase);
                     i++)
                    valueName = $"{family} {i}{suffix}";
                key.SetValue(valueName, destName, RegistryValueKind.String);
                registered.Add(valueName);
            }
        }
        AddFontResourceEx(destPath, 0, IntPtr.Zero);
        BroadcastFontChange();
        return L.T(
            $"✅ اتثبت الخط لحسابك بس: {string.Join(", ", registered)}\nالملف: {destPath}\nبرامج مفتوحة أصلاً ممكن تحتاج إعادة فتح عشان تشوفه.",
            $"✅ Font installed for your account only: {string.Join(", ", registered)}\nFile: {destPath}\nAlready-open apps may need a restart to see it.");
    }

    private static bool FilesIdentical(string a, string b)
    {
        try
        {
            var infoA = new FileInfo(a);
            var infoB = new FileInfo(b);
            if (infoA.Length != infoB.Length) return false;
            using var streamA = File.OpenRead(a);
            using var streamB = File.OpenRead(b);
            return SHA256.HashData(streamA)
                .SequenceEqual(SHA256.HashData(streamB));
        }
        catch { return false; }
    }

    public static string RemoveUserFont(string registryName)
    {
        var font = UserFonts().FirstOrDefault(f => f.RegistryName.Equals(
            registryName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(L.T(
                "الخط مش مسجل لحسابك.", "Font is not registered for your account."));
        string fontsRoot = Path.GetFullPath(UserFontsDir)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        bool insideUserDir = Path.GetFullPath(font.FullPath)
            .StartsWith(fontsRoot, StringComparison.OrdinalIgnoreCase);

        if (font.Exists && insideUserDir)
            RemoveFontResourceEx(font.FullPath, 0, IntPtr.Zero);
        using (var key = Registry.CurrentUser.OpenSubKey(UserFontsKey,
                   writable: true))
            key?.DeleteValue(font.RegistryName, throwOnMissingValue: false);

        bool fileDeleted = false;
        bool stillReferenced = UserFonts().Any(f => f.FileName.Equals(
            font.FileName, StringComparison.OrdinalIgnoreCase));
        if (font.Exists && insideUserDir && !stillReferenced)
        {
            try { File.Delete(font.FullPath); fileDeleted = true; }
            catch { /* locked until sign-out; registry entry is gone */ }
        }
        BroadcastFontChange();
        return L.T(
            $"✅ اتشال تسجيل الخط: {font.RegistryName}"
            + (fileDeleted ? " واتحذف ملفه."
                : font.Exists && insideUserDir && !stillReferenced
                    ? " — الملف مقفول حالياً وهيتشال يدوياً أو بعد تسجيل الخروج، بس الخط مش هيتحمل تاني."
                    : "."),
            $"✅ Font unregistered: {font.RegistryName}"
            + (fileDeleted ? " and its file was deleted."
                : font.Exists && insideUserDir && !stillReferenced
                    ? " — the file is locked right now; delete it manually or after sign-out, but the font will not load again."
                    : "."));
    }

    // ------------------------------------------------------------------
    // 14) Windows Update policy profiles (backup + rollback, admin)
    // ------------------------------------------------------------------

    private const string UpdateAuKey =
        @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
    private const string UpdateKey =
        @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";

    // The only policy values this tool manages. Everything else under
    // the WindowsUpdate policy keys is left exactly as found.
    private static readonly (string Key, string Value)[] ManagedUpdateValues =
    {
        (UpdateAuKey, "NoAutoUpdate"),
        (UpdateAuKey, "AUOptions"),
        (UpdateAuKey, "ScheduledInstallDay"),
        (UpdateAuKey, "ScheduledInstallTime"),
        (UpdateKey, "ExcludeWUDriversInQualityUpdate")
    };

    private static string UpdateBackupPath => Path.Combine(
        AppDataDir, "update-policy-backup.json");

    // Public so System.Text.Json can round-trip the backup file.
    public sealed record PolicyValue(string Key, string Value, int? Data);
    public sealed record PolicyBackup(string SavedAt, List<PolicyValue> Values);

    private static List<PolicyValue> ReadManagedUpdateValues() =>
        ManagedUpdateValues.Select(m =>
        {
            object? raw = RegistryTools.Get(
                RegistryHive.LocalMachine, m.Key, m.Value);
            int? data = raw == null ? null
                : int.TryParse(raw.ToString(), out int parsed) ? parsed : null;
            return new PolicyValue(m.Key, m.Value, data);
        }).ToList();

    private static void WriteManagedUpdateValues(List<PolicyValue> values)
    {
        foreach (var value in values)
        {
            using var baseKey = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64);
            if (value.Data is int data)
            {
                using var key = baseKey.CreateSubKey(value.Key, writable: true);
                key.SetValue(value.Value, data, RegistryValueKind.DWord);
            }
            else
            {
                using var key = baseKey.OpenSubKey(value.Key, writable: true);
                key?.DeleteValue(value.Value, throwOnMissingValue: false);
            }
        }
    }

    private static void SaveUpdateBackup(List<PolicyValue> values)
    {
        Directory.CreateDirectory(AppDataDir);
        var backup = new PolicyBackup(
            DateTime.Now.ToString("yyyy-MM-dd HH:mm",
                CultureInfo.InvariantCulture), values);
        File.WriteAllText(UpdateBackupPath,
            JsonSerializer.Serialize(backup,
                new JsonSerializerOptions { WriteIndented = true }));
    }

    public static bool HasUpdatePolicyBackup() => File.Exists(UpdateBackupPath);

    public static string CurrentUpdatePolicy()
    {
        var values = ReadManagedUpdateValues();
        int? Get(string name) => values.First(v => v.Value == name).Data;
        string auOptions = Get("AUOptions") switch
        {
            null => L.T("مش مضبوطة (افتراضي الويندوز)", "not set (Windows default)"),
            2 => L.T("2 = إشعار قبل التنزيل والتثبيت", "2 = notify before download and install"),
            3 => L.T("3 = تنزيل تلقائي، تثبيت بإشعار", "3 = auto-download, notify to install"),
            4 => L.T("4 = تثبيت مجدول", "4 = scheduled install"),
            5 => L.T("5 = المسؤول المحلي يختار", "5 = local admin chooses"),
            int other => other.ToString(CultureInfo.InvariantCulture)
        };
        var lines = new List<string>
        {
            $"NoAutoUpdate: {Get("NoAutoUpdate")?.ToString() ?? "-"}",
            $"AUOptions: {auOptions}",
            $"ScheduledInstallDay: {Get("ScheduledInstallDay")?.ToString() ?? "-"}"
            + $"  ScheduledInstallTime: {Get("ScheduledInstallTime")?.ToString() ?? "-"}",
            $"ExcludeWUDriversInQualityUpdate: {Get("ExcludeWUDriversInQualityUpdate")?.ToString() ?? "-"}",
            ""
        };
        if (HasUpdatePolicyBackup())
        {
            try
            {
                var backup = JsonSerializer.Deserialize<PolicyBackup>(
                    File.ReadAllText(UpdateBackupPath));
                if (backup != null)
                    lines.Add(L.T(
                        $"نسخة احتياطية من قبل آخر تغيير: {backup.SavedAt} (تقدر تسترجعها).",
                        $"Backup from before the last change: {backup.SavedAt} (restorable)."));
            }
            catch { lines.Add(L.T("⚠️ ملف النسخة الاحتياطية مش مقروء.",
                                  "⚠️ Backup file is unreadable.")); }
        }
        else
        {
            lines.Add(L.T("مفيش نسخة احتياطية لسياسة التحديث لسه.",
                          "No update-policy backup yet."));
        }
        lines.Add(L.T(
            "ℹ️ سياسات المؤسسة/الإدارة (MDM) ممكن تتغلب على الإعدادات دي، وبعض إصدارات Home ممكن تتجاهل جزء منها.",
            "ℹ️ Organization/MDM policy can override these settings, and some Home editions may ignore parts of them."));
        return string.Join("\n", lines);
    }

    /// <summary>Profiles: 0 Windows default (remove managed policies),
    /// 1 notify only, 2 auto-download + manual install, 3 scheduled
    /// install (day 0=every day..7=Saturday, hour 0-23), 4 notify only
    /// without driver updates. Full manual control (NoAutoUpdate) stays
    /// with the existing tweak; it is not duplicated here. Current
    /// values are backed up before every change. Caller must be admin.</summary>
    public static string ApplyUpdateProfile(int profile, int day = 0, int hour = 3)
    {
        if (profile is < 0 or > 4)
            throw new InvalidOperationException("Unknown update profile.");
        if (profile == 3 && (day is < 0 or > 7 || hour is < 0 or > 23))
            throw new InvalidOperationException(L.T(
                "يوم/ساعة الجدولة غير صالحين.", "Invalid schedule day/hour."));

        SaveUpdateBackup(ReadManagedUpdateValues());
        PolicyValue V(string key, string value, int? data) => new(key, value, data);
        var target = profile switch
        {
            0 => new List<PolicyValue>
            {
                V(UpdateAuKey, "NoAutoUpdate", null),
                V(UpdateAuKey, "AUOptions", null),
                V(UpdateAuKey, "ScheduledInstallDay", null),
                V(UpdateAuKey, "ScheduledInstallTime", null),
                V(UpdateKey, "ExcludeWUDriversInQualityUpdate", null)
            },
            1 => new List<PolicyValue>
            {
                V(UpdateAuKey, "NoAutoUpdate", 0),
                V(UpdateAuKey, "AUOptions", 2),
                V(UpdateAuKey, "ScheduledInstallDay", null),
                V(UpdateAuKey, "ScheduledInstallTime", null),
                V(UpdateKey, "ExcludeWUDriversInQualityUpdate", null)
            },
            2 => new List<PolicyValue>
            {
                V(UpdateAuKey, "NoAutoUpdate", 0),
                V(UpdateAuKey, "AUOptions", 3),
                V(UpdateAuKey, "ScheduledInstallDay", null),
                V(UpdateAuKey, "ScheduledInstallTime", null),
                V(UpdateKey, "ExcludeWUDriversInQualityUpdate", null)
            },
            3 => new List<PolicyValue>
            {
                V(UpdateAuKey, "NoAutoUpdate", 0),
                V(UpdateAuKey, "AUOptions", 4),
                V(UpdateAuKey, "ScheduledInstallDay", day),
                V(UpdateAuKey, "ScheduledInstallTime", hour),
                V(UpdateKey, "ExcludeWUDriversInQualityUpdate", null)
            },
            _ => new List<PolicyValue>
            {
                V(UpdateAuKey, "NoAutoUpdate", 0),
                V(UpdateAuKey, "AUOptions", 2),
                V(UpdateAuKey, "ScheduledInstallDay", null),
                V(UpdateAuKey, "ScheduledInstallTime", null),
                V(UpdateKey, "ExcludeWUDriversInQualityUpdate", 1)
            }
        };
        WriteManagedUpdateValues(target);
        return L.T(
            "✅ اتطبق البروفايل، والحالة اللي قبله اتحفظت نسخة احتياطية تقدر تسترجعها من نفس الأداة.\n"
            + CurrentUpdatePolicy(),
            "✅ Profile applied; the previous state was backed up and can be restored from this tool.\n"
            + CurrentUpdatePolicy());
    }

    public static string RestoreUpdatePolicyBackup()
    {
        if (!HasUpdatePolicyBackup())
            throw new InvalidOperationException(L.T(
                "مفيش نسخة احتياطية لسياسة التحديث.",
                "No update-policy backup exists."));
        PolicyBackup backup;
        try
        {
            backup = JsonSerializer.Deserialize<PolicyBackup>(
                File.ReadAllText(UpdateBackupPath))
                ?? throw new InvalidOperationException("empty");
        }
        catch (Exception ex) when (ex is JsonException
                                   or InvalidOperationException)
        {
            throw new InvalidOperationException(L.T(
                "ملف النسخة الاحتياطية تالف، فمش هنطبق حاجة.",
                "Backup file is corrupt; nothing was applied."));
        }
        // Only the managed values may come back, whatever the file says.
        var values = ManagedUpdateValues.Select(m =>
            backup.Values.FirstOrDefault(v => v.Key == m.Key
                && v.Value == m.Value)
            ?? new PolicyValue(m.Key, m.Value, null)).ToList();
        // Save the current state as the new backup so restore reverses.
        SaveUpdateBackup(ReadManagedUpdateValues());
        WriteManagedUpdateValues(values);
        return L.T(
            $"✅ اتسترجعت سياسة التحديث من نسخة {backup.SavedAt}، والحالة الحالية بقت هي النسخة الاحتياطية.\n"
            + CurrentUpdatePolicy(),
            $"✅ Update policy restored from the {backup.SavedAt} backup; the current state is now the backup.\n"
            + CurrentUpdatePolicy());
    }

    // ------------------------------------------------------------------
    // 15) Scheduled night mode (fixed silent switches, schtasks)
    // ------------------------------------------------------------------

    public const string NightModeOnTask = "Djn Night Mode On";
    public const string NightModeOffTask = "Djn Night Mode Off";

    public static string NightModeScheduleStatus()
    {
        string tasksDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "Tasks");
        bool on = File.Exists(Path.Combine(tasksDir, NightModeOnTask));
        bool off = File.Exists(Path.Combine(tasksDir, NightModeOffTask));
        return on || off
            ? L.T($"مهام الوضع الليلي: التشغيل {(on ? "موجودة ✅" : "مش موجودة")}، الإيقاف {(off ? "موجودة ✅" : "مش موجودة")}.",
                  $"Night-mode tasks: on-task {(on ? "present ✅" : "missing")}, off-task {(off ? "present ✅" : "missing")}.")
            : L.T("مفيش جدولة وضع ليلي من دجن حالياً.",
                  "No Djn night-mode schedule exists right now.");
    }

    /// <summary>Create the two daily tasks. The action is this executable
    /// with a fixed switch; only the validated HH:mm times vary. The
    /// switches themselves are handled by the app entry point.</summary>
    public static async Task<string> ScheduleNightModeAsync(
        string onTime, string offTime)
    {
        if (!TryParseTime(onTime, out string on)
            || !TryParseTime(offTime, out string off))
            throw new InvalidOperationException(L.T(
                "الوقت لازم يكون HH:mm زي 21:30.",
                "Times must be HH:mm, like 21:30."));
        if (on == off)
            throw new InvalidOperationException(L.T(
                "وقت التشغيل والإيقاف مينفعش يكونوا زي بعض.",
                "On and off times cannot be the same."));
        string exe = ExePath;
        var (onExit, onOutput) = await ProcessRunner.RunCaptureWithExitAsync(
            "schtasks.exe", new[]
            {
                "/create", "/tn", NightModeOnTask,
                "/tr", $"\"{exe}\" --night-mode-on",
                "/sc", "DAILY", "/st", on, "/f"
            });
        if (onExit != 0)
            throw new InvalidOperationException(onOutput);
        var (offExit, offOutput) = await ProcessRunner.RunCaptureWithExitAsync(
            "schtasks.exe", new[]
            {
                "/create", "/tn", NightModeOffTask,
                "/tr", $"\"{exe}\" --night-mode-off",
                "/sc", "DAILY", "/st", off, "/f"
            });
        if (offExit != 0)
        {
            // Roll back the half-created schedule.
            await ProcessRunner.RunCaptureWithExitAsync(
                "schtasks.exe",
                new[] { "/delete", "/tn", NightModeOnTask, "/f" });
            throw new InvalidOperationException(offOutput);
        }
        return L.T(
            $"✅ الوضع الليلي هيشتغل يومياً {on} ويقفل {off}.\nالمهام بتشتغل وانت مسجل دخول؛ لو الجهاز نايم/مقفول في الوقت ده، الميعاد هيعدي من غير ما يصحي الجهاز.",
            $"✅ Night mode will turn on daily at {on} and off at {off}.\nTasks run while you are signed in; if the PC is asleep/off then, that slot is skipped without waking it.");
    }

    public static async Task<string> CancelNightModeAsync()
    {
        var lines = new List<string>();
        foreach (string task in new[] { NightModeOnTask, NightModeOffTask })
        {
            var (exit, _) = await ProcessRunner.RunCaptureWithExitAsync(
                "schtasks.exe", new[] { "/delete", "/tn", task, "/f" });
            lines.Add(exit == 0
                ? L.T($"✅ اتلغت مهمة {task}.", $"✅ Deleted task {task}.")
                : L.T($"ℹ️ مهمة {task} مش موجودة أصلاً.",
                      $"ℹ️ Task {task} did not exist."));
        }
        return string.Join("\n", lines);
    }

    /// <summary>Dark/light for Windows and apps, same registry values as
    /// the existing manual toggle. Public so the silent night-mode
    /// switches and automation rules share one implementation.</summary>
    public static void SetDarkMode(bool dark)
    {
        const string personalize =
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        RegistryTools.Set(RegistryHive.CurrentUser, personalize,
            "AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
        RegistryTools.Set(RegistryHive.CurrentUser, personalize,
            "SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
        BroadcastSettingChange("ImmersiveColorSet");
    }

    // ------------------------------------------------------------------
    // 16) Portable mode marker beside the executable
    // ------------------------------------------------------------------

    /// <summary>Contract: when <see cref="PortableMarkerName"/> exists
    /// beside the EXE, settings live in <see cref="PortableSettingsName"/>
    /// beside the EXE instead of %AppData%. The settings-path code honors
    /// the marker; this tool only creates/removes it and copies settings.</summary>
    public const string PortableMarkerName = "Djn.portable";
    public const string PortableSettingsName = "settings.json";

    public static string ExeDirectory =>
        Path.GetDirectoryName(ExePath) ?? "";

    public static bool PortableMarkerExists() =>
        File.Exists(Path.Combine(ExeDirectory, PortableMarkerName));

    public static bool PortableSettingsExists() =>
        File.Exists(Path.Combine(ExeDirectory, PortableSettingsName));

    private static string AppDataSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DjnToolbox", "settings.json");

    public static bool ExeDirectoryWritable()
    {
        string probe = Path.Combine(ExeDirectory,
            ".djn-write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(probe, "probe");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    public static string EnablePortable(bool overwritePortableSettings)
    {
        if (!ExeDirectoryWritable())
            throw new InvalidOperationException(L.T(
                $"مجلد البرنامج مش قابل للكتابة: {ExeDirectory}\nانقل ملف البرنامج لمجلد تقدر تكتب فيه (زي فلاشة أو مجلدك) وجرّب تاني.",
                $"The program folder is not writable: {ExeDirectory}\nMove the EXE somewhere writable (USB stick or your own folder) and try again."));
        string dest = Path.Combine(ExeDirectory, PortableSettingsName);
        string copied;
        if (File.Exists(AppDataSettingsPath)
            && (!File.Exists(dest) || overwritePortableSettings))
        {
            File.Copy(AppDataSettingsPath, dest, overwrite: true);
            copied = L.T("إعداداتك الحالية اتنسخت جنب البرنامج.",
                         "Your current settings were copied beside the EXE.");
        }
        else if (File.Exists(dest))
        {
            copied = L.T("ملف الإعدادات اللي جنب البرنامج اتساب زي ما هو.",
                         "The settings file beside the EXE was kept as is.");
        }
        else
        {
            File.WriteAllText(dest, "{}\n");
            copied = L.T("اتعمل ملف إعدادات جديد جنب البرنامج (مكنش فيه إعدادات حالية).",
                         "A fresh settings file was created beside the EXE (no current settings existed).");
        }
        File.WriteAllText(Path.Combine(ExeDirectory, PortableMarkerName),
            "Djn portable mode. Settings live in settings.json beside the EXE.\n"
            + $"Enabled {DateTime.Now:yyyy-MM-dd HH:mm}\n");
        return L.T(
            $"✅ الوضع المحمول اتفعّل: علامة {PortableMarkerName} جنب البرنامج.\n{copied}\nيبدأ فعلياً من التشغيل الجاي للبرنامج؛ الجلسة الحالية لسه على مكان الإعدادات القديم.",
            $"✅ Portable mode enabled: {PortableMarkerName} marker beside the EXE.\n{copied}\nIt takes effect from the next launch; this session still uses the old settings location.");
    }

    public static string DisablePortable(bool copySettingsBack)
    {
        string marker = Path.Combine(ExeDirectory, PortableMarkerName);
        if (!File.Exists(marker))
            return L.T("الوضع المحمول مش مفعّل أصلاً.",
                       "Portable mode is not enabled.");
        string portableSettings = Path.Combine(
            ExeDirectory, PortableSettingsName);
        string copied = "";
        if (copySettingsBack && File.Exists(portableSettings))
        {
            Directory.CreateDirectory(
                Path.GetDirectoryName(AppDataSettingsPath)!);
            File.Copy(portableSettings, AppDataSettingsPath, overwrite: true);
            copied = L.T("إعدادات المحمول اتنسخت راجعة لمكانها العادي.",
                         "Portable settings were copied back to the normal location.");
        }
        File.Delete(marker);
        return L.T(
            $"✅ الوضع المحمول اتقفل (العلامة اتشالت). {copied}\nملف {PortableSettingsName} اللي جنب البرنامج اتساب مكانه؛ احذفه يدوياً لو مش عاوزه. يبدأ فعلياً من التشغيل الجاي.",
            $"✅ Portable mode off (marker removed). {copied}\n{PortableSettingsName} beside the EXE was left in place; delete it manually if unwanted. Takes effect from the next launch.");
    }

    // ------------------------------------------------------------------
    // 17) Local automation rules (engine runs while the app is open)
    // ------------------------------------------------------------------

    public sealed class AutomationRule
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";
        /// <summary>time | battery | process</summary>
        public string Trigger { get; set; } = "time";
        /// <summary>HH:mm, battery percent, or process name.</summary>
        public string Parameter { get; set; } = "";
        public string Action { get; set; } = "flush-dns";
        public bool Enabled { get; set; } = true;
        public string? LastFiredKey { get; set; }
    }

    public static readonly (string Id, string Ar, string En)[] RuleActions =
    {
        ("flush-dns", "مسح كاش DNS", "Flush DNS cache"),
        ("health-report", "حفظ تقرير صحة", "Save a health report"),
        ("empty-recycle-bin", "إفراغ سلة المحذوفات", "Empty the Recycle Bin"),
        ("clean-user-temp", "تنضيف مؤقت المستخدم", "Clean user temp"),
        ("dark-on", "تشغيل الوضع الليلي", "Turn dark mode on"),
        ("dark-off", "إيقاف الوضع الليلي", "Turn dark mode off")
    };

    public const int MaxAutomationRules = 20;

    private static string RulesPath => Path.Combine(
        AppDataDir, "automation-rules.json");

    private static string RuleLogPath => Path.Combine(
        AppDataDir, "logs", "automation-rules.log");

    public static bool IsValidRule(AutomationRule rule)
    {
        if (rule.Name.Length is < 1 or > 60) return false;
        if (!RuleActions.Any(a => a.Id == rule.Action)) return false;
        return rule.Trigger switch
        {
            "time" => TryParseTime(rule.Parameter, out _),
            "battery" => int.TryParse(rule.Parameter, out int pct)
                         && pct is >= 5 and <= 95,
            "process" => IsValidProcessName(rule.Parameter),
            _ => false
        };
    }

    public static bool IsValidProcessName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 64
        && name.All(c => char.IsAsciiLetterOrDigit(c)
                         || c is '.' or '_' or '-' or ' ');

    public static List<AutomationRule> LoadRules()
    {
        try
        {
            if (!File.Exists(RulesPath)) return new List<AutomationRule>();
            var rules = JsonSerializer.Deserialize<List<AutomationRule>>(
                File.ReadAllText(RulesPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<AutomationRule>();
            return rules.Where(IsValidRule).Take(MaxAutomationRules).ToList();
        }
        catch { return new List<AutomationRule>(); }
    }

    public static void SaveRules(List<AutomationRule> rules)
    {
        if (rules.Count > MaxAutomationRules)
            throw new InvalidOperationException(L.T(
                $"الحد الأقصى {MaxAutomationRules} قاعدة.",
                $"Limit is {MaxAutomationRules} rules."));
        if (rules.Any(r => !IsValidRule(r)))
            throw new InvalidOperationException(L.T(
                "فيه قاعدة غير صالحة، فمحفظناش حاجة.",
                "A rule is invalid; nothing was saved."));
        Directory.CreateDirectory(AppDataDir);
        string temp = RulesPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(rules,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, RulesPath, overwrite: true);
    }

    public static string DescribeRule(AutomationRule rule)
    {
        string trigger = rule.Trigger switch
        {
            "time" => L.T($"يومياً {rule.Parameter}", $"daily at {rule.Parameter}"),
            "battery" => L.T($"البطارية تنزل لـ{rule.Parameter}% أو أقل",
                             $"battery at or below {rule.Parameter}%"),
            "process" => L.T($"تشغيل عملية {rule.Parameter}",
                             $"process {rule.Parameter} starts"),
            _ => rule.Trigger
        };
        var action = RuleActions.FirstOrDefault(a => a.Id == rule.Action);
        string actionText = action.Id == null
            ? rule.Action : L.T(action.Ar, action.En);
        return $"{(rule.Enabled ? "🟢" : "⚪")} {rule.Name}: {trigger} -> {actionText}";
    }

    private static readonly object RuleEngineLock = new();
    private static Timer? _ruleTimer;
    private static readonly Dictionary<string, bool> _processWasRunning = new();
    private static bool _ruleBaselineDone;

    /// <summary>Start the in-app rule engine once. Safe to call from
    /// catalog construction and from the tool itself; later calls are
    /// no-ops. Rules only run while Djn is open.</summary>
    public static void EnsureRuleEngineStarted()
    {
        lock (RuleEngineLock)
        {
            if (_ruleTimer != null) return;
            _ruleTimer = new Timer(
                _ => CheckRules(), null,
                TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30));
        }
    }

    public static string RuleEngineStatus()
    {
        var rules = LoadRules();
        return L.T(
            $"المحرك: {(_ruleTimer != null ? "شغال طول ما البرنامج مفتوح" : "مش شغال")} | قواعد: {rules.Count} (مفعّلة {rules.Count(r => r.Enabled)})\nالسجل: {RuleLogPath}",
            $"Engine: {(_ruleTimer != null ? "running while the app is open" : "not running")} | Rules: {rules.Count} ({rules.Count(r => r.Enabled)} enabled)\nLog: {RuleLogPath}");
    }

    private static void CheckRules()
    {
        if (!Monitor.TryEnter(RuleEngineLock)) return;
        try
        {
            var rules = LoadRules();
            bool changed = false;
            foreach (var rule in rules.Where(r => r.Enabled))
            {
                try
                {
                    bool fire = rule.Trigger switch
                    {
                        "time" => ShouldFireTime(rule),
                        "battery" => ShouldFireBattery(rule, ref changed),
                        "process" => ShouldFireProcess(rule),
                        _ => false
                    };
                    if (!fire) continue;
                    if (rule.Trigger == "time")
                    {
                        // Mark first: a failing action must not retry
                        // every tick for the rest of the day.
                        rule.LastFiredKey = DateTime.Now.ToString(
                            "yyyy-MM-dd", CultureInfo.InvariantCulture);
                        changed = true;
                    }
                    string result = ApplyRuleAction(rule.Action);
                    LogRule(rule, result);
                }
                catch (Exception ex)
                {
                    LogRule(rule, "ERROR: " + ex.Message);
                }
            }
            _ruleBaselineDone = true;
            if (changed) SaveRules(rules);
        }
        catch { /* the engine must never take the app down */ }
        finally { Monitor.Exit(RuleEngineLock); }
    }

    private static bool ShouldFireTime(AutomationRule rule)
    {
        // Catch-up: opening Djn after the slot still fires once that day.
        if (!TimeOnly.TryParseExact(rule.Parameter, "HH:mm",
                CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var slot))
            return false;
        string today = DateTime.Now.ToString("yyyy-MM-dd",
            CultureInfo.InvariantCulture);
        return TimeOnly.FromDateTime(DateTime.Now) >= slot
            && rule.LastFiredKey != today;
    }

    private static bool ShouldFireBattery(
        AutomationRule rule, ref bool changed)
    {
        if (!int.TryParse(rule.Parameter, out int threshold)) return false;
        var battery = InternalTools.BatterySnapshot();
        if (battery == null) return false; // desktop: never fires
        if (battery.Value.Charge <= threshold
            && rule.LastFiredKey != "low")
        {
            rule.LastFiredKey = "low";
            changed = true;
            return true;
        }
        // Hysteresis: re-arm only after charging 5 points past it.
        if (battery.Value.Charge >= threshold + 5
            && rule.LastFiredKey == "low")
        {
            rule.LastFiredKey = null;
            changed = true;
        }
        return false;
    }

    private static bool ShouldFireProcess(AutomationRule rule)
    {
        string name = rule.Parameter.EndsWith(".exe",
            StringComparison.OrdinalIgnoreCase)
            ? rule.Parameter[..^4] : rule.Parameter;
        bool running;
        var processes = Process.GetProcessesByName(name);
        running = processes.Length > 0;
        foreach (var process in processes) process.Dispose();
        bool was = _processWasRunning.TryGetValue(rule.Id, out bool previous)
            ? previous : running; // first sight is the baseline, no fire
        _processWasRunning[rule.Id] = running;
        return _ruleBaselineDone && running && !was;
    }

    private static string ApplyRuleAction(string action) => action switch
    {
        "dark-on" => ApplyDark(true),
        "dark-off" => ApplyDark(false),
        "clean-user-temp" => AutomationProfile.Apply(
            new AutomationProfile.Profile(1, null,
                new List<string>(), new List<string> { "user-temp" })),
        "flush-dns" or "health-report" or "empty-recycle-bin" =>
            AutomationProfile.Apply(new AutomationProfile.Profile(
                1, null, new List<string> { action }, new List<string>())),
        _ => throw new InvalidOperationException("Unknown rule action.")
    };

    private static string ApplyDark(bool dark)
    {
        SetDarkMode(dark);
        return dark ? "Dark mode on." : "Dark mode off.";
    }

    private static void LogRule(AutomationRule rule, string result)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RuleLogPath)!);
            if (File.Exists(RuleLogPath)
                && new FileInfo(RuleLogPath).Length > 256 * 1024)
            {
                var tail = File.ReadAllLines(RuleLogPath).TakeLast(200);
                File.WriteAllLines(RuleLogPath, tail);
            }
            File.AppendAllText(RuleLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {rule.Name} "
                + $"({rule.Trigger}:{rule.Parameter} -> {rule.Action})\n"
                + result + "\n\n");
        }
        catch { /* logging must not break the engine */ }
    }
}
