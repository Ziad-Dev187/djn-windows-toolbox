using System.IO;
using System.Net;
using DjnToolbox.Services;

namespace DjnToolbox;

/// <summary>
/// Compensation batch (network / security / system). Thin UI flows over
/// <see cref="CompensationSystem"/>; every change confirms first, admin
/// tools say so, and limits are stated in the descriptions.
/// </summary>
public partial class MainWindow
{
    private List<ToolItem> CompensationNetworkTools() => new()
    {
        Tool("📡 ماسح أجهزة الشبكة المحلية", "📡 LAN device scanner",
            "أجهزة شبكتك بس (حتى 254 عنوان) بـPing وARP — مفيش مسح بره الشبكة",
            "Your subnet only (up to 254 addresses) via ping + ARP — nothing outside the LAN",
            async () =>
            {
                var interfaces = CompensationSystem.LocalLanInterfaces();
                if (interfaces.Count == 0)
                    return L.T("⚠️ ملقيناش كارت شبكة شغال بعنوان IPv4 محلي.",
                               "⚠️ No active adapter with a local IPv4 address was found.");
                int pick = interfaces.Count == 1 ? 0
                    : PickOneFromList("اختار الشبكة:", "Pick the network:",
                        interfaces.Select(i =>
                            $"{i.Name} — {i.Address}/{i.Prefix}").ToList());
                if (pick < 0) return L.Cancelled;
                var iface = interfaces[pick];
                if (!Confirm(
                        $"مسح شبكتك المحلية {iface.Network}/{iface.Prefix}؟\nهنبعت Ping لحد 254 عنوان جوه الشبكة دي بس، ونقرا جدول ARP. مفيش أي عنوان بره الشبكة هيتلمس.",
                        $"Scan your local subnet {iface.Network}/{iface.Prefix}?\nPing to at most 254 addresses inside this subnet only, plus the ARP table. Nothing outside the subnet is contacted."))
                    return L.Cancelled;
                Log(L.Working);
                var devices = await CompensationSystem.ScanLanAsync(
                    iface, progress => Log(progress));
                var lines = new List<string>
                {
                    L.T($"الشبكة {iface.Network}/{iface.Prefix} — لقينا {devices.Count} جهاز:",
                        $"Subnet {iface.Network}/{iface.Prefix} — {devices.Count} device(s) found:"),
                    ""
                };
                foreach (var device in devices)
                {
                    var tags = new List<string>();
                    if (device.IsSelf) tags.Add(L.T("جهازك", "this PC"));
                    if (device.IsGateway) tags.Add(L.T("الراوتر", "gateway"));
                    if (device.ArpOnly)
                        tags.Add(L.T("ARP بس، مردش على Ping", "ARP only, no ping reply"));
                    lines.Add($"{device.Ip,-16} {device.Mac ?? "--:--:--:--:--:--"}"
                        + (device.RttMs is long rtt ? $"  {rtt} ms" : "")
                        + (device.Hostname != null ? $"  {device.Hostname}" : "")
                        + (tags.Count > 0 ? $"  ({string.Join(", ", tags)})" : ""));
                }
                if (iface.Truncated)
                    lines.Add("\n" + L.T(
                        "ℹ️ شبكتك أوسع من /24، فمسحنا الشريحة اللي فيها جهازك بس (حد أمان).",
                        "ℹ️ Your subnet is wider than /24, so only the slice containing this PC was scanned (safety cap)."));
                lines.Add(L.T(
                    "ℹ️ جهاز قافل Ping ومش في جدول ARP ممكن ميظهرش.",
                    "ℹ️ A device that blocks ping and is absent from the ARP cache may not appear."));
                return Lines(lines);
            }),

        Tool("🔗 اتصالات قائمة حسب العملية", "🔗 Established connections by process",
            "مين متصل بمين دلوقتي فعلياً (TCP) — مش المنافذ المستمعة",
            "Who is actually connected to whom right now (TCP) — not listening ports",
            async () =>
            {
                Log(L.Working);
                var rows = await Task.Run(
                    CompensationSystem.EstablishedConnections);
                if (rows.Count == 0)
                    return L.T("مفيش اتصالات TCP قائمة حالياً.",
                               "No established TCP connections right now.");
                var lines = new List<string>
                {
                    L.T($"اتصالات قائمة: {rows.Count}",
                        $"Established connections: {rows.Count}"),
                    ""
                };
                foreach (var group in rows.GroupBy(r => (r.Process, r.Pid)))
                {
                    if (lines.Count > 220) break;
                    lines.Add($"{group.Key.Process} (PID {group.Key.Pid})"
                              + $" — {group.Count()}");
                    foreach (var row in group.Take(30))
                    {
                        if (lines.Count > 220) break;
                        lines.Add($"    {row.Local}  ->  {row.Remote}");
                    }
                    if (group.Count() > 30)
                        lines.Add(L.T($"    ... و{group.Count() - 30} اتصال كمان لنفس العملية",
                                      $"    ... and {group.Count() - 30} more for this process"));
                }
                if (lines.Count > 220)
                    lines.Add(L.T("... القائمة اتقصت عند حد العرض.",
                                  "... list truncated at the display cap."));
                lines.Add("");
                lines.Add(L.T(
                    "ℹ️ العناوين زي ما هي من غير ترجمة أسماء، عشان منبعتش استعلامات DNS عن اتصالاتك.",
                    "ℹ️ Addresses are shown raw without name lookups, so no DNS queries leak your connections."));
                return Lines(lines);
            }),

        Tool("⏰ إيقاظ جهاز Wake-on-LAN", "⏰ Wake-on-LAN",
            "حزمة إيقاظ لجهاز على شبكتك بعنوان MAC بتاعه",
            "Magic packet to a device on your LAN by its MAC address",
            async () =>
            {
                string? macText = AskText(
                    "عنوان MAC للجهاز (مثال AA:BB:CC:DD:EE:FF):",
                    "Device MAC address (e.g. AA:BB:CC:DD:EE:FF):",
                    CompensationSystem.LastWolMac() ?? "");
                if (macText == null) return null;
                if (!CompensationSystem.TryParseMac(macText, out byte[] mac))
                    return L.T("⚠️ عنوان MAC غير صالح (6 أزواج hex).",
                               "⚠️ Invalid MAC address (6 hex pairs).");
                var interfaces = CompensationSystem.LocalLanInterfaces();
                var targets = new List<(string Label, IPAddress Address)>
                {
                    (L.T("بث عام 255.255.255.255", "Global broadcast 255.255.255.255"),
                        IPAddress.Broadcast)
                };
                foreach (var iface in interfaces)
                {
                    var broadcast = CompensationSystem.DirectedBroadcast(iface);
                    targets.Add(($"{iface.Name} — {broadcast}", broadcast));
                }
                int pick = PickOneFromList("ابعت البث على:", "Send broadcast via:",
                    targets.Select(t => t.Label).ToList());
                if (pick < 0) return L.Cancelled;
                if (!Confirm(
                        $"إرسال حزمة إيقاظ لـ{macText.Trim()} على {targets[pick].Address}؟\nالجهاز لازم يكون مفعّل Wake-on-LAN في BIOS وكارت الشبكة، وغالباً موصّل بكابل.",
                        $"Send a wake packet to {macText.Trim()} via {targets[pick].Address}?\nThe target needs Wake-on-LAN enabled in BIOS/NIC and usually a wired connection."))
                    return L.Cancelled;
                await CompensationSystem.SendWakeOnLanAsync(
                    mac, targets[pick].Address);
                CompensationSystem.RememberWolMac(macText.Trim());
                return L.T(
                    "✅ الحزمة اتبعتت (3 مرات على منفذ 9 و7). مفيش تأكيد وصول في بروتوكول WoL؛ لو الجهاز مصحيش، راجع إعداد BIOS وكارت الشبكة ووصلة الكابل.",
                    "✅ Packet sent (3x on ports 9 and 7). WoL has no delivery confirmation; if the device stays asleep, check BIOS/NIC settings and the cable.");
            }),

        Tool("📶 مراقب فقد واهتزاز Ping", "📶 Ping loss & jitter monitor",
            "قياس جودة الاتصال: فقد واهتزاز، مش مجرد متوسط",
            "Connection quality: loss and jitter, not just an average",
            async () =>
            {
                string? host = AskText("الهدف (موقع أو IP):",
                    "Target (host or IP):", "8.8.8.8");
                if (host == null) return null;
                if (!NetworkTools.IsValidHost(host))
                    return L.T("⚠️ عنوان غير صالح.", "⚠️ Invalid host.");
                int pick = PickOneFromList("عدد المحاولات:", "Probe count:",
                    new List<string> { "20", "40", "60" });
                if (pick < 0) return L.Cancelled;
                int count = new[] { 20, 40, 60 }[pick];
                Log(L.T($"بنقيس {count} محاولة على {host}...",
                        $"Probing {host} {count} times..."));
                return await CompensationSystem.PingMonitorAsync(
                    host, count, progress => Log(progress));
            }),

        Tool("🔐 استعلام DNS مشفر DoH", "🔐 DNS-over-HTTPS lookup",
            "سؤال DNS عبر HTTPS لمزود تختاره — من غير تغيير DNS الجهاز",
            "Ask DNS over HTTPS from a provider you pick — system DNS untouched",
            async () =>
            {
                string? domain = AskText("النطاق (مثال example.com):",
                    "Domain (e.g. example.com):", "example.com");
                if (domain == null) return null;
                if (!CompensationSystem.IsValidDomain(domain))
                    return L.T("⚠️ اسم نطاق غير صالح.",
                               "⚠️ Invalid domain name.");
                string[] types = { "A", "AAAA", "CNAME", "MX", "TXT", "NS" };
                int typePick = PickOneFromList("نوع السجل:", "Record type:",
                    types.ToList());
                if (typePick < 0) return L.Cancelled;
                int providerPick = PickOneFromList(
                    "المزود (هيشوف الاستعلام):", "Provider (it will see the query):",
                    new List<string>
                    {
                        CompensationSystem.DohProviderName(0),
                        CompensationSystem.DohProviderName(1)
                    });
                if (providerPick < 0) return L.Cancelled;
                Log(L.Working);
                try
                {
                    return await CompensationSystem.DohQueryAsync(
                        domain.Trim(), types[typePick], providerPick);
                }
                catch (Exception ex)
                {
                    return L.T("⚠️ الاستعلام فشل: ", "⚠️ Query failed: ")
                           + ex.Message;
                }
            }),

        Tool("🪪 فحص شهادة TLS", "🪪 TLS certificate check",
            "شهادة أي موقع: المُصدِر والانتهاء والمتبقي وأخطاء التحقق",
            "Any site's certificate: issuer, expiry, days left, validation errors",
            async () =>
            {
                string? input = AskText(
                    "الموقع والمنفذ (مثال google.com:443):",
                    "Host and port (e.g. google.com:443):", "google.com:443");
                if (input == null) return null;
                string host = input.Trim();
                int port = 443;
                int colon = host.LastIndexOf(':');
                if (colon > 0)
                {
                    if (!int.TryParse(host[(colon + 1)..], out port))
                        return L.T("⚠️ منفذ غير صالح.", "⚠️ Invalid port.");
                    host = host[..colon];
                }
                if (!NetworkTools.IsValidHost(host) || port is < 1 or > 65535)
                    return L.T("⚠️ عنوان أو منفذ غير صالح.",
                               "⚠️ Invalid host or port.");
                Log(L.Working);
                try
                {
                    return await CompensationSystem.TlsCertificateAsync(host, port);
                }
                catch (Exception ex)
                {
                    return L.T("⚠️ الفحص فشل: ", "⚠️ Check failed: ")
                           + ex.Message;
                }
            })
    };

    private List<ToolItem> CompensationSecurityTools() => new()
    {
        Tool("🚫 حجب مواقع عبر Hosts", "🚫 Block sites via hosts",
            "حجب/فك حجب في كتلة دجن بس، مع نسخة احتياطية واسترجاع (مسؤول)",
            "Block/unblock inside the Djn block only, with backup and restore (admin)",
            async () =>
            {
                int pick = PickOneFromList("حجب المواقع:", "Site blocking:",
                    new List<string>
                    {
                        L.T("عرض المحجوب حالياً", "Show currently blocked"),
                        L.T("حجب موقع جديد (مسؤول)", "Block a new site (admin)"),
                        L.T("فك حجب مواقع (مسؤول)", "Unblock sites (admin)"),
                        L.T("استرجاع نسخة احتياطية من hosts (مسؤول)",
                            "Restore a hosts backup (admin)")
                    });
                if (pick < 0) return L.Cancelled;
                if (pick == 0)
                {
                    var blocked = await Task.Run(
                        CompensationSystem.BlockedDomains);
                    return blocked.Count == 0
                        ? L.T("مفيش مواقع محجوبة من دجن حالياً.",
                              "No sites are blocked by Djn right now.")
                        : L.T($"محجوب من دجن ({blocked.Count}):\n",
                              $"Blocked by Djn ({blocked.Count}):\n")
                          + Lines(blocked);
                }
                if (!RequireAdmin()) return null;

                if (pick == 1)
                {
                    string? domain = AskText(
                        "النطاق المراد حجبه (مثال example.com):",
                        "Domain to block (e.g. example.com):");
                    if (domain == null) return null;
                    if (!CompensationSystem.IsValidDomain(domain))
                        return L.T("⚠️ اسم موقع غير صالح. النطاق بس، من غير https أو مسارات.",
                                   "⚠️ Invalid site name. Domain only, no https or paths.");
                    string cleanDomain = domain.Trim().TrimEnd('.')
                        .ToLowerInvariant();
                    string wwwDomain = cleanDomain.StartsWith("www.",
                            StringComparison.Ordinal)
                        ? cleanDomain : "www." + cleanDomain;
                    int scope = PickOneFromList("نطاق الحجب:", "Block scope:",
                        new List<string>
                        {
                            cleanDomain,
                            cleanDomain + " + " + wwwDomain
                        });
                    if (scope < 0) return L.Cancelled;
                    if (!Confirm(
                            $"حجب {domain.Trim()} في ملف hosts؟\nهيتعمل نسخة احتياطية الأول (بنحتفظ بآخر 20 نسخة دجن)، والتعديل جوه كتلة دجن بس. الحجب بيأثر على الجهاز كله وكل المستخدمين.",
                            $"Block {domain.Trim()} in the hosts file?\nA backup is taken first (newest 20 Djn backups are kept) and only the Djn block is edited. Blocking affects the whole PC and all users."))
                        return L.Cancelled;
                    Log(L.Working);
                    return await Task.Run(() =>
                        CompensationSystem.AddBlockedDomain(
                            domain.Trim(), includeWww: scope == 1));
                }

                if (pick == 2)
                {
                    var blocked = CompensationSystem.BlockedDomains();
                    if (blocked.Count == 0)
                        return L.T("مفيش مواقع محجوبة من دجن حالياً.",
                                   "No sites are blocked by Djn right now.");
                    int[] chosen = PickManyFromList(
                        "اختار اللي يتفك حجبه:", "Pick sites to unblock:",
                        blocked);
                    if (chosen.Length == 0) return L.Cancelled;
                    var removing = chosen.Select(i => blocked[i]).ToList();
                    if (!Confirm(
                            $"فك حجب {removing.Count} نطاق؟ هيتعمل نسخة احتياطية الأول.",
                            $"Unblock {removing.Count} domain(s)? A backup is taken first."))
                        return L.Cancelled;
                    Log(L.Working);
                    return await Task.Run(() =>
                        CompensationSystem.RemoveBlockedDomains(removing));
                }

                var backups = CompensationSystem.HostsBackups();
                if (backups.Count == 0)
                    return L.T("مفيش نسخ احتياطية من دجن لملف hosts لسه.",
                               "No Djn hosts backups exist yet.");
                int backupPick = PickOneFromList(
                    "اختار النسخة (الأحدث الأول):",
                    "Pick a backup (newest first):", backups);
                if (backupPick < 0) return L.Cancelled;
                if (!Confirm(
                        $"استرجاع {backups[backupPick]} فوق ملف hosts الحالي؟\nالحالة الحالية هتتحفظ نسخة احتياطية الأول، فالاسترجاع نفسه قابل للتراجع.",
                        $"Restore {backups[backupPick]} over the current hosts file?\nThe current state is backed up first, so the restore is reversible."))
                    return L.Cancelled;
                Log(L.Working);
                return await Task.Run(() =>
                    CompensationSystem.RestoreHostsBackup(backups[backupPick]));
            }),

        Tool("👁️ سجل استخدام الكاميرا والمايك والموقع",
            "👁️ Camera, mic & location usage log",
            "آخر استخدام لكل برنامج من سجل الويندوز — مجمع، مش حالة بس",
            "Last use per app from Windows records — aggregated, not just status",
            () => Heavy(CompensationSystem.PrivacyUsageReport)),

        Tool("🧾 تقرير الجهاز PDF", "🧾 Device report PDF",
            "تقرير PDF جاهز للمشاركة (محتواه إنجليزي/أرقام، والعنوان ثنائي)",
            "Shareable PDF report (English/numbers inside, bilingual title)",
            async () =>
            {
                string? folder = PickFolder(
                    "مكان حفظ تقرير PDF", "Where to save the PDF report");
                if (folder == null) return null;
                if (!Confirm(
                        $"إنشاء تقرير PDF في:\n{folder}\n\nالمحتوى المرسوم إنجليزي وأرقام (الخطوط العربية مش بتتشكل صح في PDF هنا)، وعنوان الملف الوصفي ثنائي اللغة. التقرير فيه اسم الجهاز والبرامج الشغالة، فراجعه قبل ما تبعته لحد.",
                        $"Create the PDF report in:\n{folder}\n\nDrawn content is English and numbers (Arabic shaping is not reliable in this PDF path); the document title metadata is bilingual. It includes the device name and running processes, so review it before sharing."))
                    return L.Cancelled;
                Log(L.Working);
                try
                {
                    string path = await Task.Run(
                        () => CompensationSystem.SaveDevicePdfReport(folder));
                    return L.T($"✅ اتحفظ التقرير: {path}",
                               $"✅ Report saved: {path}");
                }
                catch (Exception ex)
                {
                    return L.T("⚠️ إنشاء PDF فشل: ", "⚠️ PDF creation failed: ")
                           + ex.Message;
                }
            })
    };

    private List<ToolItem> CompensationSystemTools()
    {
        // Local automation rules only run while the app is open; starting
        // the engine at catalog construction covers the whole session.
        // Idempotent, and must never break catalog building.
        try { CompensationSystem.EnsureRuleEngineStarted(); }
        catch { /* engine start is best-effort here */ }

        return new List<ToolItem>
        {
        Tool("🧬 متغيرات بيئة المستخدم", "🧬 User environment variables",
            "عرض/إضافة/تعديل/حذف متغيرات حسابك بس — من غير مسؤول",
            "View/add/edit/delete your account's variables only — no admin",
            async () =>
            {
                await Task.CompletedTask;
                int pick = PickOneFromList("متغيرات البيئة:",
                    "Environment variables:",
                    new List<string>
                    {
                        L.T("عرض الكل", "Show all"),
                        L.T("إضافة أو تعديل", "Add or edit"),
                        L.T("حذف متغير", "Delete a variable")
                    });
                if (pick < 0) return L.Cancelled;
                var vars = CompensationSystem.UserEnvironmentVariables();

                if (pick == 0)
                {
                    if (vars.Count == 0)
                        return L.T("مفيش متغيرات بيئة لحسابك.",
                                   "No user environment variables.");
                    var lines = new List<string>();
                    foreach (var variable in vars)
                    {
                        if (variable.Name.Equals("Path",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            lines.Add($"Path ({variable.Kind}):");
                            foreach (string entry in variable.Value
                                         .Split(';', StringSplitOptions
                                             .RemoveEmptyEntries))
                            {
                                string expanded = Environment
                                    .ExpandEnvironmentVariables(entry.Trim());
                                lines.Add($"  {(Directory.Exists(expanded) ? "✅" : "⚠️")} {entry.Trim()}");
                            }
                        }
                        else
                        {
                            string shown = variable.Value.Length > 160
                                ? variable.Value[..160] + "..."
                                : variable.Value;
                            lines.Add($"{variable.Name} = {shown}");
                        }
                    }
                    lines.Add("");
                    lines.Add(L.T(
                        "ℹ️ ⚠️ جنب مسار PATH معناها المجلد مش موجود دلوقتي (ممكن يكون على قرص مفصول).",
                        "ℹ️ ⚠️ beside a PATH entry means that folder does not exist right now (it may be on a disconnected drive)."));
                    return Lines(lines);
                }

                if (pick == 1)
                {
                    string? name = AskText(
                        "اسم المتغير (مثال MY_HOME):",
                        "Variable name (e.g. MY_HOME):");
                    if (name == null) return null;
                    name = name.Trim();
                    if (!CompensationSystem.IsValidEnvName(name))
                        return L.T("⚠️ اسم غير صالح (حروف وأرقام و_ بس، وميبدأش برقم).",
                                   "⚠️ Invalid name (letters, digits and _ only, not starting with a digit).");
                    string current = vars.FirstOrDefault(v => v.Name.Equals(
                        name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";
                    string? value = AskText(
                        "قيمة المتغير (نص):", "Variable value (text):",
                        current);
                    if (value == null) return null;
                    string warning = name.Equals("Path",
                            StringComparison.OrdinalIgnoreCase)
                        ? L.T("\n⚠️ ده PATH: قيمة غلط ممكن تمنع برامج من الاشتغال. راجعها كويس.",
                              "\n⚠️ This is PATH: a wrong value can stop programs from launching. Check it carefully.")
                        : "";
                    if (!Confirm(
                            $"حفظ {name} = {value}؟{warning}\nالتغيير بيبان في البرامج اللي تتفتح بعد كده، مش الشغالة دلوقتي.",
                            $"Save {name} = {value}?{warning}\nIt applies to programs opened afterwards, not ones already running."))
                        return L.Cancelled;
                    CompensationSystem.SetUserEnvironmentVariable(name, value);
                    return L.T($"✅ اتحفظ {name}. افتح موجه أوامر جديد عشان تشوفه.",
                               $"✅ Saved {name}. Open a new terminal to see it.");
                }

                if (vars.Count == 0)
                    return L.T("مفيش متغيرات بيئة لحسابك.",
                               "No user environment variables.");
                int chosen = PickOneFromList("اختار المتغير اللي هيتحذف:",
                    "Pick the variable to delete:",
                    vars.Select(v => v.Name).ToList());
                if (chosen < 0) return L.Cancelled;
                var target = vars[chosen];
                if (!Confirm(
                        $"حذف {target.Name} نهائياً؟\nقيمته الحالية: {target.Value}\nبرامج معتمدة عليه ممكن تتأثر.",
                        $"Delete {target.Name} permanently?\nCurrent value: {target.Value}\nPrograms relying on it may break."))
                    return L.Cancelled;
                CompensationSystem.DeleteUserEnvironmentVariable(target.Name);
                return L.T($"✅ اتحذف {target.Name}.",
                           $"✅ Deleted {target.Name}.");
            }),

        Tool("🧩 تدقيق ارتباطات الملفات الافتراضية",
            "🧩 Default file-association audit",
            "إيه بيفتح إيه، وتنبيه لو البرنامج الافتراضي اختفى — قراءة بس",
            "What opens what, with warnings for vanished handlers — read-only",
            async () =>
            {
                Log(L.Working);
                string report = await Task.Run(
                    CompensationSystem.FileAssociationAudit);
                SetOutput(report);
                if (Confirm(
                        "فتح إعدادات التطبيقات الافتراضية للتعديل؟",
                        "Open Default apps settings to change anything?"))
                    ProcessRunner.Launch("ms-settings:defaultapps");
                return null;
            }),

        Tool("🖱️ إدخالات دجن في قائمة السياق",
            "🖱️ Djn context-menu entries",
            "إضافة/حذف إدخالات دجن بس في كليك يمين — مفيش لمس لغيرها",
            "Add/remove Djn's own right-click entries only — nothing else touched",
            async () =>
            {
                await Task.CompletedTask;
                var entries = CompensationSystem.ContextMenuEntries();
                int pick = PickOneFromList("قائمة السياق:", "Context menu:",
                    new List<string>
                    {
                        L.T("عرض الحالة", "Show status"),
                        L.T("إضافة إدخالات", "Add entries"),
                        L.T("حذف إدخالات دجن", "Remove Djn entries")
                    });
                if (pick < 0) return L.Cancelled;
                string Label(CompensationSystem.ContextEntry entry) =>
                    $"{L.T(entry.LabelAr, entry.LabelEn)} — {L.T(entry.ScopeAr, entry.ScopeEn)}";

                if (pick == 0)
                {
                    var lines = entries.Select(entry =>
                        $"{(entry.Installed ? "✅" : "⚪")} {Label(entry)}\n    {entry.Command}")
                        .ToList();
                    lines.Add("");
                    lines.Add(L.T(
                        "ℹ️ في ويندوز 11 الإدخالات دي بتظهر تحت «إظهار المزيد من الخيارات».",
                        "ℹ️ On Windows 11 these appear under \"Show more options\"."));
                    return Lines(lines);
                }

                if (pick == 1)
                {
                    var missing = entries.Where(e => !e.Installed).ToList();
                    if (missing.Count == 0)
                        return L.T("كل إدخالات دجن مضافة أصلاً.",
                                   "All Djn entries are already added.");
                    int[] chosen = PickManyFromList(
                        "اختار الإدخالات اللي تتضاف:",
                        "Pick entries to add:",
                        missing.Select(Label).ToList());
                    if (chosen.Length == 0) return L.Cancelled;
                    if (!Confirm(
                            $"إضافة {chosen.Length} إدخال دجن لقائمة كليك يمين لحسابك بس؟",
                            $"Add {chosen.Length} Djn entr(ies) to your account's right-click menu?"))
                        return L.Cancelled;
                    foreach (int index in chosen)
                        CompensationSystem.SetContextEntry(
                            missing[index].Id, install: true);
                    return L.T(
                        "✅ اتضافت. في ويندوز 11 هتلاقيها تحت «إظهار المزيد من الخيارات».",
                        "✅ Added. On Windows 11, find them under \"Show more options\".");
                }

                var installed = entries.Where(e => e.Installed).ToList();
                if (installed.Count == 0)
                    return L.T("مفيش إدخالات دجن مضافة حالياً.",
                               "No Djn entries are currently added.");
                int[] removing = PickManyFromList(
                    "اختار إدخالات دجن اللي تتحذف:",
                    "Pick Djn entries to remove:",
                    installed.Select(Label).ToList());
                if (removing.Length == 0) return L.Cancelled;
                if (!Confirm(
                        $"حذف {removing.Length} إدخال دجن من قائمة السياق؟ إدخالات البرامج التانية مش هتتلمس.",
                        $"Remove {removing.Length} Djn context-menu entr(ies)? Other programs' entries are untouched."))
                    return L.Cancelled;
                var failures = new List<string>();
                foreach (int index in removing)
                {
                    try
                    {
                        CompensationSystem.SetContextEntry(
                            installed[index].Id, install: false);
                    }
                    catch (Exception ex) { failures.Add(ex.Message); }
                }
                return failures.Count == 0
                    ? L.T("✅ اتحذفت إدخالات دجن المختارة.",
                          "✅ Selected Djn entries removed.")
                    : L.T("⚠️ بعض الإدخالات متشالتش:\n",
                          "⚠️ Some entries were not removed:\n")
                      + Lines(failures);
            }),

        Tool("🔤 خطوط المستخدم", "🔤 User fonts",
            "عرض/تثبيت/حذف خطوط حسابك بس (ttf/otf/ttc) — من غير مسؤول",
            "View/install/remove your account's fonts (ttf/otf/ttc) — no admin",
            async () =>
            {
                int pick = PickOneFromList("خطوط المستخدم:", "User fonts:",
                    new List<string>
                    {
                        L.T("عرض خطوطي", "Show my fonts"),
                        L.T("تثبيت خط من ملف", "Install a font file"),
                        L.T("حذف خط", "Remove a font")
                    });
                if (pick < 0) return L.Cancelled;

                if (pick == 0)
                {
                    var fonts = CompensationSystem.UserFonts();
                    if (fonts.Count == 0)
                        return L.T("مفيش خطوط مثبتة لحسابك بس حالياً (خطوط النظام مش بتتعرض هنا).",
                                   "No per-user fonts installed right now (system fonts are not listed here).");
                    return Lines(fonts.Select(font =>
                        $"{(font.Exists ? "✅" : "⚠️")} {font.RegistryName}"
                        + $" — {font.FileName}"
                        + (font.Exists
                            ? $" ({SystemInfo.FormatBytes(font.Size)})"
                            : L.T(" (الملف مفقود)", " (file missing)"))));
                }

                if (pick == 1)
                {
                    string? file = PickFile("اختار ملف الخط",
                        "Pick a font file", "Fonts|*.ttf;*.otf;*.ttc");
                    if (file == null) return null;
                    if (!Confirm(
                            $"تثبيت الخط ده لحسابك بس؟\n{file}",
                            $"Install this font for your account only?\n{file}"))
                        return L.Cancelled;
                    Log(L.Working);
                    return await Task.Run(
                        () => CompensationSystem.InstallUserFont(file));
                }

                var userFonts = CompensationSystem.UserFonts();
                if (userFonts.Count == 0)
                    return L.T("مفيش خطوط مستخدم تتحذف.",
                               "No user fonts to remove.");
                int chosen = PickOneFromList("اختار الخط اللي هيتحذف:",
                    "Pick the font to remove:",
                    userFonts.Select(f => f.RegistryName).ToList());
                if (chosen < 0) return L.Cancelled;
                if (!Confirm(
                        $"حذف خط {userFonts[chosen].RegistryName} من حسابك؟ مستندات بتستخدمه هتظهر بخط بديل.",
                        $"Remove font {userFonts[chosen].RegistryName} from your account? Documents using it will fall back to another font."))
                    return L.Cancelled;
                return await Task.Run(() =>
                    CompensationSystem.RemoveUserFont(
                        userFonts[chosen].RegistryName));
            }),

        Tool("🪟 بروفايلات Windows Update", "🪟 Windows Update profiles",
            "إشعار/تنزيل/جدولة/من غير تعريفات، مع نسخة احتياطية وتراجع (مسؤول)",
            "Notify/download/scheduled/no-drivers, with backup and rollback (admin)",
            async () =>
            {
                int pick = PickOneFromList("بروفايلات التحديث:",
                    "Update profiles:",
                    new List<string>
                    {
                        L.T("عرض السياسة الحالية", "Show current policy"),
                        L.T("تطبيق بروفايل (مسؤول)", "Apply a profile (admin)"),
                        L.T("استرجاع النسخة الاحتياطية (مسؤول)",
                            "Restore the backup (admin)")
                    });
                if (pick < 0) return L.Cancelled;
                if (pick == 0)
                    return await Task.Run(
                        CompensationSystem.CurrentUpdatePolicy);
                if (!RequireAdmin()) return null;

                if (pick == 2)
                {
                    if (!CompensationSystem.HasUpdatePolicyBackup())
                        return L.T("مفيش نسخة احتياطية لسياسة التحديث لسه.",
                                   "No update-policy backup exists yet.");
                    if (!Confirm(
                            "استرجاع سياسة التحديث من النسخة الاحتياطية؟ الحالة الحالية هتبقى هي النسخة الاحتياطية الجديدة.",
                            "Restore the update policy from backup? The current state becomes the new backup."))
                        return L.Cancelled;
                    Log(L.Working);
                    return await Task.Run(
                        CompensationSystem.RestoreUpdatePolicyBackup);
                }

                var profiles = new List<string>
                {
                    L.T("افتراضي الويندوز — شيل سياسات دجن ورجع الطبيعي",
                        "Windows default — remove managed policies"),
                    L.T("إشعار بس — لا تنزيل ولا تثبيت من غير ما توافق",
                        "Notify only — no download or install without you"),
                    L.T("تنزيل تلقائي — التثبيت يستنى موافقتك",
                        "Auto-download — install waits for you"),
                    L.T("تثبيت مجدول — يوم وساعة تختارهم",
                        "Scheduled install — day and hour you pick"),
                    L.T("إشعار بس ومن غير تعريفات — التعريفات يدوياً بس",
                        "Notify only, no driver updates — drivers manually only")
                };
                int profile = PickOneFromList("اختار البروفايل:",
                    "Pick a profile:", profiles);
                if (profile < 0) return L.Cancelled;
                int day = 0, hour = 3;
                if (profile == 3)
                {
                    var days = new List<string>
                    {
                        L.T("كل يوم", "Every day"),
                        L.T("الأحد", "Sunday"), L.T("الاثنين", "Monday"),
                        L.T("الثلاثاء", "Tuesday"), L.T("الأربعاء", "Wednesday"),
                        L.T("الخميس", "Thursday"), L.T("الجمعة", "Friday"),
                        L.T("السبت", "Saturday")
                    };
                    day = PickOneFromList("يوم التثبيت:", "Install day:", days);
                    if (day < 0) return L.Cancelled;
                    string? hourText = AskText(
                        "ساعة التثبيت (0-23):", "Install hour (0-23):", "3");
                    if (!int.TryParse(hourText, out hour)
                        || hour is < 0 or > 23)
                        return L.T("⚠️ ساعة غير صالحة (0-23).",
                                   "⚠️ Invalid hour (0-23).");
                }
                string consequence = profile switch
                {
                    0 => L.T("الويندوز هيرجع يتصرف افتراضياً في التحديثات.",
                             "Windows returns to its default update behavior."),
                    1 => L.T("هتوصلك إشعارات، والتحديثات الأمنية هتستنى موافقتك — متنساهاش.",
                             "You get notified; security updates wait for you — do not forget them."),
                    2 => L.T("التنزيل تلقائي في الخلفية، والتثبيت وإعادة التشغيل بإيدك.",
                             "Downloads happen in the background; install and restart stay manual."),
                    3 => L.T("التثبيت هيحصل في الميعاد المختار، وممكن يعيد التشغيل حسب إعدادات الويندوز.",
                             "Install happens at the chosen slot and may restart per Windows settings."),
                    _ => L.T("زي الإشعار بس، وكمان تعريفات الأجهزة مش هتيجي مع تحديثات الجودة.",
                             "Like notify-only, plus device drivers stop arriving with quality updates.")
                };
                if (!Confirm(
                        $"تطبيق بروفايل «{profiles[profile]}»؟\n{consequence}\nالحالة الحالية هتتحفظ نسخة احتياطية الأول وتقدر تسترجعها.",
                        $"Apply profile \"{profiles[profile]}\"?\n{consequence}\nThe current state is backed up first and can be restored."))
                    return L.Cancelled;
                Log(L.Working);
                return await Task.Run(() =>
                    CompensationSystem.ApplyUpdateProfile(profile, day, hour));
            }),

        Tool("🌙 جدولة الوضع الليلي", "🌙 Schedule night mode",
            "تشغيل/إيقاف الوضع الداكن يومياً بمهام دجن الصامتة",
            "Dark mode on/off daily via Djn silent tasks",
            async () =>
            {
                int pick = PickOneFromList("جدولة الوضع الليلي:",
                    "Night-mode schedule:",
                    new List<string>
                    {
                        L.T("جدولة يومية", "Schedule daily"),
                        L.T("عرض الحالة", "Show status"),
                        L.T("إلغاء الجدولة", "Cancel schedule")
                    });
                if (pick < 0) return L.Cancelled;
                if (pick == 1)
                    return CompensationSystem.NightModeScheduleStatus();
                if (pick == 2)
                {
                    if (!Confirm(
                            "إلغاء مهمتي الوضع الليلي بتوع دجن؟",
                            "Delete Djn's two night-mode tasks?"))
                        return L.Cancelled;
                    return await CompensationSystem.CancelNightModeAsync();
                }
                string? onTime = AskText("تشغيل الوضع الليلي الساعة (HH:mm):",
                    "Night mode on at (HH:mm):", "21:00");
                if (onTime == null) return null;
                string? offTime = AskText("إيقاف الوضع الليلي الساعة (HH:mm):",
                    "Night mode off at (HH:mm):", "07:00");
                if (offTime == null) return null;
                if (!CompensationSystem.TryParseTime(onTime, out string on)
                    || !CompensationSystem.TryParseTime(offTime, out string off)
                    || on == off)
                    return L.T("⚠️ أوقات غير صالحة (HH:mm ومختلفين).",
                               "⚠️ Invalid times (HH:mm and different).");
                if (!Confirm(
                        $"جدولة الوضع الليلي يومياً: تشغيل {on} وإيقاف {off}؟\nهتتعمل مهمتين مجدولتين بيشغّلوا دجن بصمت بمفتاح --night-mode-on/off. بيشتغلوا وانت مسجل دخول، ولو الجهاز نايم الميعاد بيعدي.",
                        $"Schedule night mode daily: on {on}, off {off}?\nTwo scheduled tasks run Djn silently with --night-mode-on/off. They run while you are signed in; a sleeping PC skips the slot."))
                    return L.Cancelled;
                Log(L.Working);
                try
                {
                    return await CompensationSystem.ScheduleNightModeAsync(on, off);
                }
                catch (Exception ex)
                {
                    return L.T("⚠️ الجدولة فشلت: ", "⚠️ Scheduling failed: ")
                           + ex.Message;
                }
            }),

        Tool("🎒 الوضع المحمول Portable", "🎒 Portable mode",
            "علامة جنب البرنامج وإعداداتك جنبه — للفلاشة والتنقل",
            "Marker beside the EXE with settings beside it — for USB use",
            async () =>
            {
                bool enabled = CompensationSystem.PortableMarkerExists();
                string status = L.T(
                    $"الحالة: {(enabled ? "الوضع المحمول مفعّل ✅" : "الوضع العادي")}\nمجلد البرنامج: {CompensationSystem.ExeDirectory}\nقابل للكتابة: {(CompensationSystem.ExeDirectoryWritable() ? "أيوه" : "لا ⚠️")}",
                    $"Status: {(enabled ? "portable mode on ✅" : "normal mode")}\nEXE folder: {CompensationSystem.ExeDirectory}\nWritable: {(CompensationSystem.ExeDirectoryWritable() ? "yes" : "no ⚠️")}");
                Log(status);
                int pick = PickOneFromList("الوضع المحمول:", "Portable mode:",
                    new List<string>
                    {
                        L.T("تفعيل الوضع المحمول", "Enable portable mode"),
                        L.T("إيقاف الوضع المحمول", "Disable portable mode")
                    });
                if (pick < 0) return L.Cancelled;

                if (pick == 0)
                {
                    if (enabled)
                        return L.T("الوضع المحمول مفعّل أصلاً.",
                                   "Portable mode is already on.");
                    bool overwrite = false;
                    if (CompensationSystem.PortableSettingsExists())
                    {
                        int keep = PickOneFromList(
                            "فيه ملف إعدادات جنب البرنامج أصلاً:",
                            "A settings file already sits beside the EXE:",
                            new List<string>
                            {
                                L.T("خليه زي ما هو", "Keep it as is"),
                                L.T("استبدله بإعداداتي الحالية",
                                    "Replace it with my current settings")
                            });
                        if (keep < 0) return L.Cancelled;
                        overwrite = keep == 1;
                    }
                    if (!Confirm(
                            $"تفعيل الوضع المحمول؟\nهتتعمل علامة {CompensationSystem.PortableMarkerName} وملف {CompensationSystem.PortableSettingsName} جنب البرنامج، ومن التشغيل الجاي الإعدادات هتتقرا وتتكتب هناك.",
                            $"Enable portable mode?\nA {CompensationSystem.PortableMarkerName} marker and {CompensationSystem.PortableSettingsName} are placed beside the EXE; from the next launch settings are read/written there."))
                        return L.Cancelled;
                    return await Task.Run(
                        () => CompensationSystem.EnablePortable(overwrite));
                }

                if (!enabled)
                    return L.T("الوضع المحمول مش مفعّل أصلاً.",
                               "Portable mode is not on.");
                int copyPick = PickOneFromList(
                    "إعدادات المحمول الحالية:",
                    "Current portable settings:",
                    new List<string>
                    {
                        L.T("انسخها راجعة لمكانها العادي",
                            "Copy them back to the normal location"),
                        L.T("سيب المكان العادي زي ما هو",
                            "Leave the normal location as is")
                    });
                if (copyPick < 0) return L.Cancelled;
                if (!Confirm(
                        "إيقاف الوضع المحمول؟ العلامة هتتشال، ومن التشغيل الجاي الإعدادات من مكانها العادي.",
                        "Disable portable mode? The marker is removed and settings come from the normal location from the next launch."))
                    return L.Cancelled;
                return await Task.Run(() =>
                    CompensationSystem.DisablePortable(copySettingsBack: copyPick == 0));
            }),

        Tool("🤖 قواعد أتمتة محلية", "🤖 Local automation rules",
            "وقت/بطارية/عملية -> إجراء معروف، طول ما البرنامج مفتوح بس",
            "Time/battery/process -> a known action, only while the app is open",
            async () =>
            {
                await Task.CompletedTask;
                CompensationSystem.EnsureRuleEngineStarted();
                var rules = CompensationSystem.LoadRules();
                int pick = PickOneFromList("قواعد الأتمتة:",
                    "Automation rules:",
                    new List<string>
                    {
                        L.T("عرض القواعد وحالة المحرك",
                            "Show rules and engine status"),
                        L.T("إنشاء قاعدة", "Create a rule"),
                        L.T("تفعيل/تعطيل قاعدة", "Enable/disable a rule"),
                        L.T("حذف قواعد", "Delete rules")
                    });
                if (pick < 0) return L.Cancelled;

                if (pick == 0)
                {
                    var lines = new List<string>
                    {
                        CompensationSystem.RuleEngineStatus(), ""
                    };
                    lines.AddRange(rules.Count == 0
                        ? new[] { L.T("مفيش قواعد لسه.", "No rules yet.") }
                        : rules.Select(CompensationSystem.DescribeRule));
                    lines.Add("");
                    lines.Add(L.T(
                        "ℹ️ القواعد بتشتغل طول ما دجن مفتوح بس، وقاعدة الوقت لو فتحت البرنامج بعد ميعادها بتتنفذ مرة في نفس اليوم.",
                        "ℹ️ Rules run only while Djn is open; a time rule fires once the same day even if you open Djn after its slot."));
                    return Lines(lines);
                }

                if (pick == 1)
                {
                    if (rules.Count >= CompensationSystem.MaxAutomationRules)
                        return L.T($"⚠️ وصلت للحد الأقصى ({CompensationSystem.MaxAutomationRules} قاعدة).",
                                   $"⚠️ Limit reached ({CompensationSystem.MaxAutomationRules} rules).");
                    string? name = AskText("اسم القاعدة:",
                        "Rule name:");
                    if (string.IsNullOrWhiteSpace(name)) return null;
                    int triggerPick = PickOneFromList("المحفز:", "Trigger:",
                        new List<string>
                        {
                            L.T("وقت يومي", "Daily time"),
                            L.T("بطارية تنزل لنسبة", "Battery drops to a percent"),
                            L.T("عملية تشتغل", "A process starts")
                        });
                    if (triggerPick < 0) return L.Cancelled;
                    string trigger = new[] { "time", "battery", "process" }[triggerPick];
                    string? parameter = trigger switch
                    {
                        "time" => AskText("الوقت اليومي (HH:mm):",
                            "Daily time (HH:mm):", "22:00"),
                        "battery" => AskText("نسبة البطارية (5-95):",
                            "Battery percent (5-95):", "20"),
                        _ => AskText("اسم العملية (مثال notepad):",
                            "Process name (e.g. notepad):")
                    };
                    if (parameter == null) return null;
                    parameter = parameter.Trim();
                    int actionPick = PickOneFromList("الإجراء:", "Action:",
                        CompensationSystem.RuleActions
                            .Select(a => L.T(a.Ar, a.En)).ToList());
                    if (actionPick < 0) return L.Cancelled;
                    var rule = new CompensationSystem.AutomationRule
                    {
                        Name = name.Trim(),
                        Trigger = trigger,
                        Parameter = parameter,
                        Action = CompensationSystem.RuleActions[actionPick].Id,
                        Enabled = true
                    };
                    if (!CompensationSystem.IsValidRule(rule))
                        return L.T("⚠️ القاعدة غير صالحة (راجع الاسم والقيمة).",
                                   "⚠️ Invalid rule (check the name and value).");
                    string destructive = rule.Action is "empty-recycle-bin"
                            or "clean-user-temp"
                        ? L.T("\n⚠️ الإجراء ده بيحذف تلقائياً من غير ما يسألك كل مرة.",
                              "\n⚠️ This action deletes automatically without asking each time.")
                        : "";
                    if (!Confirm(
                            $"إنشاء القاعدة دي؟\n{CompensationSystem.DescribeRule(rule)}\nبتشتغل طول ما دجن مفتوح بس.{destructive}",
                            $"Create this rule?\n{CompensationSystem.DescribeRule(rule)}\nIt runs only while Djn is open.{destructive}"))
                        return L.Cancelled;
                    rules.Add(rule);
                    CompensationSystem.SaveRules(rules);
                    CompensationSystem.EnsureRuleEngineStarted();
                    return L.T($"✅ اتعملت القاعدة: {rule.Name}",
                               $"✅ Rule created: {rule.Name}");
                }

                if (rules.Count == 0)
                    return L.T("مفيش قواعد لسه.", "No rules yet.");

                if (pick == 2)
                {
                    int chosen = PickOneFromList(
                        "اختار القاعدة (هيتعكس تفعيلها):",
                        "Pick a rule (its enabled state flips):",
                        rules.Select(CompensationSystem.DescribeRule).ToList());
                    if (chosen < 0) return L.Cancelled;
                    rules[chosen].Enabled = !rules[chosen].Enabled;
                    CompensationSystem.SaveRules(rules);
                    return L.T(
                        $"{(rules[chosen].Enabled ? "🟢 اتفعّلت" : "⚪ اتعطّلت")}: {rules[chosen].Name}",
                        $"{(rules[chosen].Enabled ? "🟢 Enabled" : "⚪ Disabled")}: {rules[chosen].Name}");
                }

                int[] deleting = PickManyFromList(
                    "اختار القواعد اللي تتحذف:", "Pick rules to delete:",
                    rules.Select(CompensationSystem.DescribeRule).ToList());
                if (deleting.Length == 0) return L.Cancelled;
                if (!Confirm($"حذف {deleting.Length} قاعدة؟",
                             $"Delete {deleting.Length} rule(s)?"))
                    return L.Cancelled;
                foreach (int index in deleting.OrderByDescending(i => i))
                    rules.RemoveAt(index);
                CompensationSystem.SaveRules(rules);
                return L.T("✅ اتحذفت القواعد المختارة.",
                           "✅ Selected rules deleted.");
            })
        };
    }
}
