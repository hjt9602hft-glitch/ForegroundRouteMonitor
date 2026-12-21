using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Net.Sockets;

namespace RouteMonitor.Core;

public sealed record RouteRule(string? InterfaceName = null, string? Gateway = null, string? ExitIp = null, string? DisplayName = null, string? ProxyProcess = null, int? ListenPort = null, string? NodeAddress = null, bool? Direct = null);
public sealed record RouteConnection(int ProcessId, string ProcessName, string Protocol, string? LocalAddress, int? LocalPort, string? RemoteAddress, int? RemotePort, uint State = 0, long Activity = 0);
public sealed record InterfaceRoute(string? Name, string? Description, string? Gateway, bool IsVpn);
public sealed record NodeGuess(string? Address, int? Port, int NodeConnections, int OtherConnections, bool Confident);
public sealed class RouteMonitorOptions { public string? RulesPath {get;init;} public Func<int>? ForegroundProcessId {get;init;} public Func<IEnumerable<RouteConnection>>? ConnectionProvider {get;init;} public Func<string?,string?,InterfaceRoute?>? RouteResolver {get;init;} public Func<string, CancellationToken, Task<string?>>? GeoLookup {get;init;} public Func<bool>? IsBusy {get;init;} public TimeSpan PollInterval {get;init;}=TimeSpan.FromMilliseconds(300); public TimeSpan Debounce {get;init;}=TimeSpan.FromMilliseconds(250); }

public static class RouteAlgorithms
{
    public static bool CanInferUdpRoute(RouteConnection c,IEnumerable<RouteConnection> softwareConnections) => c.Protocol=="UDP"&&c.RemoteAddress is null&&IPAddress.TryParse(c.LocalAddress,out var local)&&!local.Equals(IPAddress.Any)&&!local.Equals(IPAddress.IPv6Any)&&!IPAddress.IsLoopback(local)&&softwareConnections.Any(x=>x.ProcessId==c.ProcessId&&x.Protocol=="TCP"&&x.RemoteAddress is not null&&StringComparer.OrdinalIgnoreCase.Equals(x.LocalAddress,c.LocalAddress));
    public static IReadOnlyList<RouteConnection> AssociateLoopback(IEnumerable<RouteConnection> rows, IReadOnlyDictionary<int,string> processNames) { var a=rows.ToArray();var ls=a.Where(x=>x.State==2&&x.LocalPort.HasValue).ToArray();return a.Select(c=>{if(c.Protocol!="TCP"||c.State!=5||!IPAddress.TryParse(c.RemoteAddress,out var ip)||!IPAddress.IsLoopback(ip))return c;var l=ls.FirstOrDefault(x=>x.Protocol=="TCP"&&x.LocalPort==c.RemotePort);return l is null?c:c with{ProcessId=l.ProcessId,ProcessName=processNames.GetValueOrDefault(l.ProcessId,l.ProcessName)};}).ToArray(); }
    public static string NormalizeProcessName(string? process)
    {
        var s = (process ?? "").Trim();
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s.ToLowerInvariant();
    }
    public static bool SameProcessName(string? left, string? right)
    {
        var a = NormalizeProcessName(left);
        var b = NormalizeProcessName(right);
        return a.Length > 0 && a == b;
    }
    public static bool IsKernelProcess(string? process)
    {
        var n = NormalizeProcessName(process);
        return n.Contains("xray") || n.Contains("sing-box");
    }
    public static bool AddressesEqual(string? observed, string? configured)
    {
        if (string.IsNullOrWhiteSpace(observed) || string.IsNullOrWhiteSpace(configured)) return false;
        if (string.Equals(observed, configured, StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(observed, out var a) && IPAddress.TryParse(configured, out var b) && a.Equals(b);
    }
    public static string ProxyDisplay(string? process)
    {
        var n = NormalizeProcessName(process);
        return n is "xray" or "sing-box" ? "v2rayN" : string.IsNullOrWhiteSpace(process) ? "代理" : process!;
    }
    public static string ProxyDecision(RouteRule? nodeRule, bool softwareEvidence, bool hasNodeOutbound, bool hasOtherOutbound, bool confident = true)
    {
        if (!softwareEvidence) return "线路未知";
        if (hasNodeOutbound && !confident) return "代理·v2rayN（分流）";
        if (hasNodeOutbound) return VpnLabel(nodeRule?.DisplayName, null);
        if (nodeRule?.Direct == true) return "直连·本机";
        if (hasOtherOutbound) return "直连·本机";
        return "线路未知";
    }
    public static string ConnectionKey(RouteConnection c) => $"{c.ProcessId}|{c.Protocol}|{c.LocalAddress}|{c.LocalPort}|{c.RemoteAddress}|{c.RemotePort}|{c.State}";
    public static bool IndistinguishableActivity(int nodeNew, int directNew)
    {
        if (nodeNew <= 0 || directNew <= 0) return false;
        var max = Math.Max(nodeNew, directNew);
        var min = Math.Min(nodeNew, directNew);
        return max == 1 || min * 2 >= max;
    }
    public static string ActivityDecision(int newNode, int newDirect, string vpnLabel, string? lastLabel = null)
    {
        if (newNode == 0 && newDirect == 0) return string.IsNullOrWhiteSpace(lastLabel) ? "线路未知" : lastLabel!;
        if (newNode > 0 && newDirect > 0 && IndistinguishableActivity(newNode, newDirect)) return "代理·v2rayN（分流）";
        if (newNode > newDirect) return vpnLabel;
        if (newDirect > newNode) return "直连·本机";
        return "代理·v2rayN（分流）";
    }
    public static string VpnLabel(string? configuredDisplay, string? geoCountry)
    {
        if (!string.IsNullOrWhiteSpace(configuredDisplay)) return configuredDisplay!;
        if (!string.IsNullOrWhiteSpace(geoCountry))
        {
            var country = geoCountry.Trim();
            return country.StartsWith("VPN·", StringComparison.Ordinal) ? country : "VPN·" + country;
        }
        return "VPN·未知地区";
    }
    public static string? LocalizeCountry(string? country, string? countryCode)
    {
        if (!string.IsNullOrWhiteSpace(countryCode) && Countries.TryGetValue(countryCode.Trim(), out var fromCode)) return fromCode;
        if (!string.IsNullOrWhiteSpace(country))
        {
            var name = country.Trim();
            if (Countries.TryGetValue(name, out var mapped)) return mapped;
            return name;
        }
        return null;
    }
    static readonly Dictionary<string, string> Countries = new(StringComparer.OrdinalIgnoreCase)
    {
        ["US"] = "美国", ["United States"] = "美国",
        ["JP"] = "日本", ["Japan"] = "日本",
        ["SG"] = "新加坡", ["Singapore"] = "新加坡",
        ["HK"] = "香港", ["Hong Kong"] = "香港",
        ["TW"] = "台湾", ["Taiwan"] = "台湾",
        ["KR"] = "韩国", ["South Korea"] = "韩国",
        ["DE"] = "德国", ["Germany"] = "德国",
        ["GB"] = "英国", ["United Kingdom"] = "英国",
        ["NL"] = "荷兰", ["Netherlands"] = "荷兰",
        ["FR"] = "法国", ["France"] = "法国",
        ["CA"] = "加拿大", ["Canada"] = "加拿大",
        ["AU"] = "澳大利亚", ["Australia"] = "澳大利亚",
        ["RU"] = "俄罗斯", ["Russia"] = "俄罗斯",
        ["IN"] = "印度", ["India"] = "印度",
        ["CN"] = "中国", ["China"] = "中国"
    };
    public static bool IsPublicUnicast(string? address)
    {
        if (!IPAddress.TryParse(address, out var ip) || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
        if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast) return false;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return true;
        var b = ip.GetAddressBytes();
        if (b[0] == 10 || b[0] == 127 || b[0] >= 224) return false;
        if (b[0] == 169 && b[1] == 254) return false;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
        if (b[0] == 192 && b[1] == 168) return false;
        return true;
    }
    public static NodeGuess IdentifyNode(IEnumerable<RouteConnection> kernelOutbounds, string? configuredNode = null, IReadOnlyDictionary<string, int>? persistence = null)
    {
        var publicOuts = kernelOutbounds.Where(x => x.Protocol == "TCP" && x.State == 5 && IsPublicUnicast(x.RemoteAddress)).ToArray();
        if (!string.IsNullOrWhiteSpace(configuredNode))
        {
            var node = publicOuts.Where(x => AddressesEqual(x.RemoteAddress, configuredNode)).ToArray();
            if (node.Length > 0) return new(node[0].RemoteAddress, node[0].RemotePort, node.Length, publicOuts.Length - node.Length, true);
            return new(null, null, 0, publicOuts.Length, true);
        }
        var groups = publicOuts.GroupBy(x => x.RemoteAddress!, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var ports = g.Select(x => x.RemotePort).Distinct().ToArray();
            return new { Ip = g.Key, Count = g.Count(), FixedPort = ports.Length == 1, Port = ports.Length == 1 ? ports[0] : g.First().RemotePort, Persist = persistence?.GetValueOrDefault(g.Key) ?? 0, Sample = g.First() };
        }).OrderByDescending(x => x.Count).ThenByDescending(x => x.FixedPort).ThenByDescending(x => x.Persist).ToArray();
        if (groups.Length == 0) return new(null, null, 0, 0, true);
        if (groups.Length == 1) return new(groups[0].Ip, groups[0].Port, groups[0].Count, 0, true);
        var top = groups[0];
        var second = groups[1];
        if (top.Count == 1) return new(null, null, 0, publicOuts.Length, true);
        if (second.Count >= 2 && second.Count * 2 >= top.Count) return new(top.Ip, top.Port, top.Count, publicOuts.Length - top.Count, false);
        return new(top.Ip, top.Port, top.Count, publicOuts.Length - top.Count, true);
    }
    public static RouteKind Classify(InterfaceRoute? r, RouteRule? rule) => r is null ? RouteKind.Unknown : (r.IsVpn || IsVpn(rule?.InterfaceName ?? r.Name+" "+r.Description)) ? RouteKind.Vpn : RouteKind.Direct;
    public static RouteConnection? SelectMain(IEnumerable<(RouteConnection Connection,InterfaceRoute? Route)> rows) => rows.OrderByDescending(x=>Score(x.Connection,x.Route)).Select(x=>x.Connection).FirstOrDefault();
    public static int Score(RouteConnection c, InterfaceRoute? r) => (c.Protocol=="TCP"?10:0)+(c.RemotePort==443?30:c.RemotePort==80?12:c.RemotePort==null?5:0)+(r is null?0:10)+Math.Clamp((int)Math.Min(20,c.Activity),0,20);
    public static RouteRule? MatchRule(IReadOnlyDictionary<string,RouteRule> rules, InterfaceRoute? r, string? local) => rules.Values.FirstOrDefault(x=> (!string.IsNullOrWhiteSpace(x.InterfaceName)&&string.Equals(x.InterfaceName,r?.Name,StringComparison.OrdinalIgnoreCase))||(!string.IsNullOrWhiteSpace(x.Gateway)&&string.Equals(x.Gateway,r?.Gateway,StringComparison.OrdinalIgnoreCase))||(!string.IsNullOrWhiteSpace(x.ExitIp)&&string.Equals(x.ExitIp,local,StringComparison.OrdinalIgnoreCase)));
    private static bool IsVpn(string? s) {s=(s??"").ToLowerInvariant();return s.Contains("vpn")||s.Contains("tun")||s.Contains("tap")||s.Contains("wintun")||s.Contains("wireguard")||s.Contains("openvpn");}
}

public sealed class ForegroundRouteMonitor : IRouteMonitor
{
    readonly RouteMonitorOptions o;
    readonly GeoIpCache geo;
    readonly Dictionary<string, int> persist = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> seenClients = new(StringComparer.Ordinal);
    readonly HashSet<string> seenOuts = new(StringComparer.Ordinal);
    RouteSnapshot? lastProxy;
    DateTimeOffset clientActivityUntil = DateTimeOffset.MinValue;
    public ForegroundRouteMonitor():this(new()){}
    public ForegroundRouteMonitor(RouteMonitorOptions options){ o=options; geo=new GeoIpCache(options.GeoLookup); }
    public async IAsyncEnumerable<RouteSnapshot> WatchAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken=default)
    {
        string? signature=null; string? emitted=null; DateTimeOffset changed=DateTimeOffset.MinValue;
        while(true){cancellationToken.ThrowIfCancellationRequested();
            if(o.IsBusy?.Invoke()==true){await Task.Delay(o.PollInterval,cancellationToken).ConfigureAwait(false);continue;}
            var pid=(o.ForegroundProcessId??Native.GetForegroundPid)();string name="";try{name=Process.GetProcessById(pid).ProcessName;}catch{}
            var ids=new HashSet<int>{pid}; if(pid>0)try{foreach(var p in Process.GetProcessesByName(name))ids.Add(p.Id);}catch{}
            var raw=(o.ConnectionProvider??Native.GetConnections)().ToArray();
            var nameCache=new Dictionary<int,string>();
            var all=raw.Select(c=>{
                if(!string.IsNullOrEmpty(c.ProcessName)) return c;
                if(!nameCache.TryGetValue(c.ProcessId,out var resolved))
                {
                    try { resolved=Process.GetProcessById(c.ProcessId).ProcessName; }
                    catch { resolved=""; }
                    nameCache[c.ProcessId]=resolved;
                }
                return resolved.Length==0 ? c : c with { ProcessName=resolved };
            }).ToArray();
            var names=all.GroupBy(c=>c.ProcessId).ToDictionary(g=>g.Key,g=>g.First().ProcessName); var associated=RouteAlgorithms.AssociateLoopback(all,names);
            var owned=all.Where(c=>ids.Contains(c.ProcessId)).ToArray();
            var udp=owned.Where(c=>c.Protocol=="UDP"&&c.RemoteAddress is null).ToArray();
            var rows=owned.Where(c=>Valid(c)&&c.RemoteAddress is not null).Select(c=>(c,(o.RouteResolver??new WindowsRouteResolver().Resolve)(c.RemoteAddress,c.LocalAddress))).ToList();
            foreach(var u in udp.Where(x=>RouteAlgorithms.CanInferUdpRoute(x,owned)))
            {
                var evidence=owned.Where(x=>x.Protocol=="TCP"&&x.RemoteAddress is not null&&StringComparer.OrdinalIgnoreCase.Equals(x.LocalAddress,u.LocalAddress)).Select(x=>(x,(o.RouteResolver??new WindowsRouteResolver().Resolve)(x.RemoteAddress,x.LocalAddress))).ToArray();
                var routes=evidence.Select(x=>x.Item2).Distinct().ToArray();
                if(routes.Length==1&&routes[0] is not null) rows.Add((u,routes[0]));
            }
            var groups=rows.GroupBy(x=>(x.Item2?.Name,x.Item2?.Gateway,x.Item1.RemoteAddress,x.Item1.RemotePort,x.Item1.Protocol)).Select(g=>new{Rows=g.ToArray(),Route=g.First().Item2}).ToArray();
            var choice=groups.SelectMany(g=>g.Rows.Select(x=>(Connection:x.Item1,Route:g.Route,Group:g))).OrderByDescending(x=>RouteAlgorithms.Score(x.Connection,x.Route)).FirstOrDefault();
            var now=DateTimeOffset.Now;RouteSnapshot snapshot;
            if(choice.Connection is null) snapshot=new(now,name,pid,null,null,"Unknown",null,null,null,null,RouteKind.Unknown,"线路未知",null);
            else { var c=choice.Connection; var r=choice.Route; var rule=LoadRule(r,c.LocalAddress); var loop=IPAddress.TryParse(c.RemoteAddress,out var rip)&&IPAddress.IsLoopback(rip); if(loop){ snapshot=DecideProxySnapshot(now,name,pid,c,all,ids); } else { var kind=RouteAlgorithms.Classify(r,rule);var label=rule?.DisplayName??r?.Name??(kind==RouteKind.Vpn?"未知地区":"直连");var display=kind==RouteKind.Vpn?(label.StartsWith("VPN·")?label:"VPN·"+label):label;snapshot=new(now,name,pid,c.RemoteAddress,c.RemotePort,c.Protocol,r?.Name,r?.Description,r?.Gateway,c.LocalAddress,kind,display,null);}}
            var sig=$"{pid}:{snapshot.ProcessName}:{snapshot.RemoteAddress}:{snapshot.RemotePort}:{snapshot.OutboundInterfaceName}:{snapshot.RouteKind}:{snapshot.DisplayName}";
            if(sig!=signature){signature=sig;changed=now;}
            if(now-changed>=o.Debounce && sig!=emitted){emitted=sig;yield return snapshot;}
            await Task.Delay(o.PollInterval,cancellationToken).ConfigureAwait(false);
        }
    }
    static bool Valid(RouteConnection c)=>c.Protocol=="UDP"||(c.Protocol=="TCP"&&c.State==5&&IPAddress.TryParse(c.RemoteAddress,out _));
    RouteSnapshot DecideProxySnapshot(DateTimeOffset now, string name, int pid, RouteConnection client, RouteConnection[] all, HashSet<int> ids)
    {
        var port = client.RemotePort;
        var listener = port is null ? null : all.FirstOrDefault(x => x.Protocol == "TCP" && x.State == 2 && x.LocalPort == port && RouteAlgorithms.IsKernelProcess(x.ProcessName));
        var pr = LoadProxyRule(port, listener);
        var outs = listener is null ? Array.Empty<RouteConnection>() : all.Where(x =>
            x.ProcessId == listener.ProcessId &&
            x.Protocol == "TCP" &&
            x.State == 5 &&
            x.RemoteAddress is not null &&
            IPAddress.TryParse(x.RemoteAddress, out var a) &&
            !IPAddress.IsLoopback(a)).ToArray();
        Remember(outs);
        var guess = RouteAlgorithms.IdentifyNode(outs, pr?.NodeAddress, persist);
        if (guess.Address is not null && string.IsNullOrWhiteSpace(pr?.DisplayName)) geo.Request(guess.Address);
        var geoCountry = guess.Address is null ? null : geo.TryGet(guess.Address);
        var label = RouteAlgorithms.VpnLabel(pr?.DisplayName, geoCountry);
        var proxyClients = port is null ? Array.Empty<RouteConnection>() : all.Where(x =>
            ids.Contains(x.ProcessId) &&
            x.Protocol == "TCP" &&
            x.State == 5 &&
            x.RemotePort == port &&
            IPAddress.TryParse(x.RemoteAddress, out var rip) &&
            IPAddress.IsLoopback(rip)).ToArray();
        var newClients = proxyClients.Where(x => !seenClients.Contains(RouteAlgorithms.ConnectionKey(x))).ToArray();
        var newOuts = outs.Where(x => !seenOuts.Contains(RouteAlgorithms.ConnectionKey(x))).ToArray();
        seenClients.Clear();
        foreach (var x in proxyClients) seenClients.Add(RouteAlgorithms.ConnectionKey(x));
        seenOuts.Clear();
        foreach (var x in outs) seenOuts.Add(RouteAlgorithms.ConnectionKey(x));
        if (newClients.Length > 0)
        {
            var window = o.PollInterval + o.PollInterval;
            if (window < TimeSpan.FromMilliseconds(500)) window = TimeSpan.FromMilliseconds(500);
            if (window > TimeSpan.FromMilliseconds(1000)) window = TimeSpan.FromMilliseconds(1000);
            clientActivityUntil = now + window;
        }
        var related = newClients.Length > 0 || now <= clientActivityUntil;
        var newNode = 0;
        var newDirect = 0;
        if (related)
        {
            foreach (var x in newOuts)
            {
                if (guess.Address is not null && RouteAlgorithms.AddressesEqual(x.RemoteAddress, guess.Address)) newNode++;
                else newDirect++;
            }
        }
        if (newNode == 0 && newDirect == 0 && lastProxy is not null)
        {
            var held = lastProxy with { Timestamp = now, ProcessName = name, ProcessId = pid, LocalAddress = client.LocalAddress };
            lastProxy = held;
            return held;
        }
        var d = RouteAlgorithms.ActivityDecision(newNode, newDirect, label, lastProxy?.DisplayName);
        if (d.StartsWith("VPN·", StringComparison.Ordinal)) d = label;
        var k = d.StartsWith("VPN·", StringComparison.Ordinal) ? RouteKind.Vpn : d.StartsWith("直连", StringComparison.Ordinal) ? RouteKind.Direct : RouteKind.Unknown;
        var shown = d.StartsWith("代理·", StringComparison.Ordinal)
            ? "代理·" + RouteAlgorithms.ProxyDisplay(pr?.ProxyProcess ?? listener?.ProcessName ?? "xray.exe") + "（分流）"
            : d;
        RouteConnection? shownConn = null;
        if (k == RouteKind.Vpn)
            shownConn = newOuts.FirstOrDefault(x => RouteAlgorithms.AddressesEqual(x.RemoteAddress, guess.Address))
                ?? outs.FirstOrDefault(x => RouteAlgorithms.AddressesEqual(x.RemoteAddress, guess.Address));
        else if (k == RouteKind.Direct)
            shownConn = newOuts.FirstOrDefault(x => !RouteAlgorithms.AddressesEqual(x.RemoteAddress, guess.Address))
                ?? outs.FirstOrDefault(x => !RouteAlgorithms.AddressesEqual(x.RemoteAddress, guess.Address));
        var snapshot = new RouteSnapshot(now, name, pid, shownConn?.RemoteAddress ?? (k == RouteKind.Vpn ? guess.Address : null), shownConn?.RemotePort ?? (k == RouteKind.Vpn ? guess.Port : null), shownConn?.Protocol ?? client.Protocol, null, null, null, client.LocalAddress, k, shown, null);
        lastProxy = snapshot;
        return snapshot;
    }
    void Remember(IEnumerable<RouteConnection> outs)
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var remote in outs.Select(x => x.RemoteAddress).Where(RouteAlgorithms.IsPublicUnicast))
        {
            present.Add(remote!);
            persist[remote!] = Math.Min(100, persist.GetValueOrDefault(remote!) + 1);
        }
        foreach (var key in persist.Keys.ToArray())
        {
            if (present.Contains(key)) continue;
            if (--persist[key] <= 0) persist.Remove(key);
        }
    }
    RouteRule? LoadProxyRule(int? port, RouteConnection? listener)
    {
        if (port is null || listener is null || o.RulesPath is null || !File.Exists(o.RulesPath)) return null;
        try
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, RouteRule>>(File.ReadAllText(o.RulesPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            return d.Values.FirstOrDefault(x =>
                x.ListenPort == port &&
                (string.IsNullOrWhiteSpace(x.ProxyProcess) || RouteAlgorithms.SameProcessName(x.ProxyProcess, listener.ProcessName)));
        }
        catch { return null; }
    }
    RouteRule? LoadRule(InterfaceRoute? r,string? local){try{if(o.RulesPath is null||!File.Exists(o.RulesPath))return null;var d=JsonSerializer.Deserialize<Dictionary<string,RouteRule>>(File.ReadAllText(o.RulesPath),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??new();return RouteAlgorithms.MatchRule(d,r,local);}catch{return null;}}
}

internal static class Native
{
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();[DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    internal static int GetForegroundPid(){GetWindowThreadProcessId(GetForegroundWindow(),out var id);return (int)id;}
    internal static IEnumerable<RouteConnection> GetConnections(){if(!OperatingSystem.IsWindows())return Array.Empty<RouteConnection>();return Tcp(false).Concat(Tcp(true)).Concat(Udp(false)).Concat(Udp(true));}
    internal const int TcpRowV4Size = 24, TcpRowV4LocalPortOffset = 8, TcpRowV4RemotePortOffset = 16, TcpRowV4OwnerOffset = 20;
    internal const int TcpRowV6Size = 56, TcpRowV6LocalPortOffset = 20, TcpRowV6RemotePortOffset = 44, TcpRowV6StateOffset = 48, TcpRowV6OwnerOffset = 52;
    static int Port(uint raw) => (ushort)IPAddress.NetworkToHostOrder((short)(raw & 0xFFFF));
    static IEnumerable<RouteConnection> Tcp(bool v6)
    {
        var af = v6 ? 23 : 2; uint size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, (uint)af, 5, 0);
        var b = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetExtendedTcpTable(b, ref size, false, (uint)af, 5, 0) != 0) yield break;
            int count = Marshal.ReadInt32(b), n = v6 ? TcpRowV6Size : TcpRowV4Size;
            for (int i = 0; i < count; i++)
            {
                var p = IntPtr.Add(b, 4 + i * n);
                if (v6)
                {
                    var state = (uint)Marshal.ReadInt32(p, TcpRowV6StateOffset);
                    var owner = (uint)Marshal.ReadInt32(p, TcpRowV6OwnerOffset);
                    yield return new((int)owner, "", "TCP", new IPAddress(Bytes(p, 0, 16)).ToString(), Port((uint)Marshal.ReadInt32(p, TcpRowV6LocalPortOffset)), new IPAddress(Bytes(p, 24, 16)).ToString(), Port((uint)Marshal.ReadInt32(p, TcpRowV6RemotePortOffset)), state);
                }
                else
                {
                    var state = (uint)Marshal.ReadInt32(p);
                    var owner = (uint)Marshal.ReadInt32(p, TcpRowV4OwnerOffset);
                    yield return new((int)owner, "", "TCP", new IPAddress(BitConverter.GetBytes((uint)Marshal.ReadInt32(p, 4))).ToString(), Port((uint)Marshal.ReadInt32(p, TcpRowV4LocalPortOffset)), new IPAddress(BitConverter.GetBytes((uint)Marshal.ReadInt32(p, 12))).ToString(), Port((uint)Marshal.ReadInt32(p, TcpRowV4RemotePortOffset)), state);
                }
            }
        }
        finally { Marshal.FreeHGlobal(b); }
    }
    static IEnumerable<RouteConnection> Udp(bool v6){uint size=0;GetExtendedUdpTable(IntPtr.Zero,ref size,false,(uint)(v6?23:2),1,0);var b=Marshal.AllocHGlobal((int)size);try{if(GetExtendedUdpTable(b,ref size,false,(uint)(v6?23:2),1,0)!=0)yield break;int count=Marshal.ReadInt32(b),n=v6?32:12;for(int i=0;i<count;i++){var p=IntPtr.Add(b,4+i*n);uint port=(uint)Marshal.ReadInt32(p,v6?20:4),owner=(uint)Marshal.ReadInt32(p,v6?24:8);var a=v6?new IPAddress(Bytes(p,4,16)):new IPAddress(BitConverter.GetBytes((uint)Marshal.ReadInt32(p)));yield return new((int)owner,"","UDP",a.ToString(),(int)IPAddress.NetworkToHostOrder((short)port),null,null);}}finally{Marshal.FreeHGlobal(b);}}
    static byte[] Bytes(IntPtr p,int off,int n){var a=new byte[n];Marshal.Copy(IntPtr.Add(p,off),a,0,n);return a;}
    internal static InterfaceRoute? Resolve(string? remote,string? local){if(!IPAddress.TryParse(remote,out var ip)||IPAddress.IsLoopback(ip)||ip.Equals(IPAddress.Any))return null;try{var ni=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x=>x.GetIPProperties().GatewayAddresses.Any(g=>g.Address.AddressFamily==ip.AddressFamily));if(ni is null)return null;var gw=ni.GetIPProperties().GatewayAddresses.FirstOrDefault(g=>g.Address.AddressFamily==ip.AddressFamily)?.Address.ToString();var s=ni.Name+" "+ni.Description;return new(ni.Name,ni.Description,gw,s.Contains("vpn",StringComparison.OrdinalIgnoreCase)||s.Contains("tun",StringComparison.OrdinalIgnoreCase)||s.Contains("tap",StringComparison.OrdinalIgnoreCase)||s.Contains("wireguard",StringComparison.OrdinalIgnoreCase));}catch{return null;}}
    [DllImport("iphlpapi.dll",SetLastError=true)]static extern uint GetExtendedTcpTable(IntPtr p,ref uint size,bool order,uint af,uint cls,uint reserved);
    [DllImport("iphlpapi.dll",SetLastError=true)]static extern uint GetExtendedUdpTable(IntPtr p,ref uint size,bool order,uint af,uint cls,uint reserved);
}

public static class RouteTiming
{
    public static TimeSpan MeasureConnectionTableRead()
    {
        var sw = Stopwatch.StartNew();
        _ = Native.GetConnections().ToArray();
        return sw.Elapsed;
    }
}








