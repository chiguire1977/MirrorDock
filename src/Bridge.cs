using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed class Phone
{
    public string Key, Identity, Model;
    public bool Usb { get { return !Bridge.Address(Key) && !Key.Contains("_adb") && !Key.Contains(":"); } }
    public override string ToString()
    { return Model + (Usb ? "  ·  USB " : "  ·  无线 ") + (Bridge.Address(Key) ? Key : "…" + Key.Substring(Math.Max(0, Key.Length - 8))); }
}
internal sealed class Search
{
    public readonly List<Phone> Phones = new List<Phone>();
    public readonly List<string> Services = new List<string>();
    public Phone Selected;
    public string Message = "没找到手机。请检查 Wi-Fi、手机热点或无线调试，也可以插入数据线。";
}
internal sealed class Bridge
{
    readonly CancellationToken token;
    readonly Stopwatch watch = Stopwatch.StartNew();
    readonly int budget;
    public Bridge(CancellationToken stop, int ms = 12000) { token = stop; budget = ms; }
    int Remaining { get { token.ThrowIfCancellationRequested(); return budget - (int)watch.ElapsedMilliseconds; } }
    string Adb(string args, int ms = 1800, string input = null)
    {
        int limit = Math.Min(ms, Remaining);
        if (limit < 50) return "";
        string s;
        int rc = Host.Run(args, limit, out s, token, input);
        token.ThrowIfCancellationRequested();
        return rc == 0 ? s.Trim() : "";
    }

    public static bool Address(string key)
    {
        if (String.IsNullOrWhiteSpace(key) || !Regex.IsMatch(key, @"^[0-9]{1,3}(\.[0-9]{1,3}){3}:[0-9]{1,5}\z")) return false;
        string[] parts = key.Split(':');
        int port = int.Parse(parts[1]);
        return port > 0 && port < 65536 && parts[0].Split('.').All(x => int.Parse(x) <= 255);
    }
    internal static bool Valid(string s)
    {
        return !String.IsNullOrEmpty(s) && Regex.IsMatch(s, @"^[A-Za-z0-9_][A-Za-z0-9_.:\-]{0,199}\z") &&
               !s.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase);
    }
    public static string Read(string name)
    {
        try {
            if(name=="last_addr.txt"&&File.Exists(Host.Here("last_addr.v23.txt")))name="last_addr.v23.txt";
            if(name=="phone.v21.id"&&File.Exists(Host.Here("phone.v23.id")))name="phone.v23.id";
            return File.ReadAllText(Host.Here(name)).Trim();
        } catch { return ""; }
    }
    public static void Save(string name, string value)
    {
        if(name=="last_addr.txt")name="last_addr.v23.txt";
        if(name=="phone.v21.id")name="phone.v23.id";
        string f = Host.Here(name);
        File.WriteAllText(f + ".new", value, new UTF8Encoding(false));
        if (File.Exists(f)) File.Replace(f + ".new", f, null);
        else File.Move(f + ".new", f);
    }
    public static void Remember(Phone p)
    {
        Save("phone.v21.id", p.Identity);
        if (Address(p.Key)) Save("last_addr.txt", p.Key + Environment.NewLine);
        else if(p.Usb) Save("last_addr.txt","");
    }
    static string Id(string serial)
    {
        using (var h = SHA256.Create())
            return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(serial))).Replace("-", "");
    }
    internal Phone Probe(string key)
    {
        if (!Valid(key)) return null;
        string select = "-s " + key + " ";
        if (Adb(select + "get-state", 1300) != "device") return null;
        string raw = Adb(select + "shell \"echo V21_OK; getprop ro.serialno; getprop ro.product.model\"", 2200);
        string[] lines = raw.Replace("\r", "").Split('\n');
        if (lines.Length < 2 || lines[0].Trim() != "V21_OK") return null;
        string sn = lines[1].Trim();
        if (!Valid(sn) || sn == "unknown" || sn.All(c => c == '0') || sn == "0123456789ABCDEF") sn = "";
        return new Phone { Key = key, Identity = sn == "" ? "" : Id(sn),
            Model = lines.Length > 2 ? lines[2].Trim() : "Android" };
    }
    internal Phone Connect(string addr, bool reset)
    {
        if (!Address(addr)) return null;
        if (reset) Adb("disconnect " + addr, 900); // never reset the global server
        Adb("connect " + addr, 2600);
        for (int n = 0; n < 3 && Remaining > 100; n++)
        {
            var p = Probe(addr);
            if (p != null) return p;
            token.WaitHandle.WaitOne(180);
        }
        return null;
    }
    internal Search Find(string last, string known, bool recovery)
    {
        var r = new Search();
        var states = new Dictionary<string,string>();
        var secure = new HashSet<string>();
        foreach (string row in Adb("devices", 3000).Split('\n'))
        {
            var fields = Regex.Split(row.Trim(), @"\s+");
            if (fields.Length < 2 || !Valid(fields[0]) || fields[0] == "List") continue;
            states[fields[0]] = fields[1];
            if (fields[1] == "unauthorized") r.Message = "手机尚未授权，请在手机上允许此电脑调试。";
            if (fields[1] == "offline") r.Message = "手机处于离线状态。请检查网络和调试授权，然后重试。";
        }
        if (recovery && known == "") { r.Message = "无法核对手机身份，请手动选择设备。"; return r; }
        var keys = states.Keys.OrderBy(k => k == last ? 0 : 1).ToList();
        if (Address(last) && !states.ContainsKey(last)) keys.Insert(0, last);
        foreach (string k in keys)
        {
            string state;
            states.TryGetValue(k, out state);
            if (state == "unauthorized") continue;
            Phone p = state == "device" ? Probe(k) : null;
            if (p == null && k == last && Address(k)) p = Connect(k, state == "offline");
            if (p == null) continue;
            r.Phones.Add(p);
            if (known != "" && p.Identity == known && (recovery || !p.Usb || k == last || !Address(last)))
            { r.Selected = p; return r; }
        }
        // Discovery alone never proves that the device is online or ours.
        foreach (string row in Adb("mdns services", 1400).Split('\n'))
        {
            if (!row.Contains("_adb-tls-connect") && !row.Contains("_adb._tcp")) continue;
            string addr = Regex.Split(row.Trim(), @"\s+").Last();
            if (!Address(addr) || r.Services.Contains(addr) || keys.Contains(addr)) continue;
            r.Services.Add(addr);
            if (row.Contains("_adb-tls-connect")) secure.Add(addr);
        }
        if (known != "" && !r.Phones.Any(p => p.Identity == known))
        {
            foreach (string addr in r.Services.Where(a => secure.Contains(a)).Take(3))
            {
                var p = Connect(addr, false);
                if (p == null) continue;
                r.Phones.Add(p);
                if (p.Identity == known) { r.Selected = p; return r; }
            }
        }
        if (!recovery && known == "" && last == "" && r.Phones.Count == 1 &&
            r.Phones[0].Identity != "" && !r.Phones[0].Usb)
            r.Selected = r.Phones[0];
        if (r.Phones.Count > 0) r.Message = "请选择要投屏的手机。插线时可直接投屏，或点「转无线」。";
        else if (r.Services.Count > 0) r.Message = "发现无线地址，请核对后连接。若尚未配对，请先输入配对地址及配对码。";
        return r;
    }
    internal bool Pair(string addr, string code)
    {
        if (!Address(addr) || !Regex.IsMatch(code, @"^[0-9]{6}\z")) return false;
        return Adb("pair " + addr, 12000, code).Contains("Successfully paired");
    }
    internal Phone Wireless(Phone usb)
    {
        if (!usb.Usb || usb.Identity == "") return null;
        var check = Probe(usb.Key);
        if (check == null || check.Identity != usb.Identity) return null;
        string prefix = "-s " + usb.Key + " ";
        var match = Regex.Match(Adb(prefix + "shell ip -f inet addr show wlan0"), @"inet ([0-9.]+)/");
        var addresses = new List<string>();
        if (match.Success) addresses.Add(match.Groups[1].Value + ":5555");
        foreach (var net in NetworkInterface.GetAllNetworkInterfaces())
            if (net.OperationalStatus == OperationalStatus.Up && net.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                foreach (var g in net.GetIPProperties().GatewayAddresses)
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork) addresses.Add(g.Address + ":5555");
        if (addresses.Count == 0 || !Adb(prefix + "tcpip 5555", 3500).Contains("5555")) return null;
        for (int i = 0; i < 3 && Remaining > 500; i++)
        {
            token.WaitHandle.WaitOne(700);
            foreach (string addr in addresses.Distinct())
            {
                var candidate = Connect(addr, false);
                if (candidate != null && candidate.Identity == usb.Identity) return candidate;
            }
        }
        return null;
    }
}