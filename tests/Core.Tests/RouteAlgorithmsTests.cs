using System.Net;
using System.Net.NetworkInformation;
using RouteMonitor.Core;

namespace RouteMonitor.Core.Tests;

public class RouteAlgorithmsTests
{
    [Fact] public void ClassifiesVpnByDescriptionAndUnknownWithoutRoute() { Assert.Equal(RouteKind.Vpn,RouteAlgorithms.Classify(new("wg0","WireGuard tunnel","10.0.0.1",false),null)); Assert.Equal(RouteKind.Unknown,RouteAlgorithms.Classify(null,null)); }
    [Fact] public void SelectsHttpsTcpOverUnconnectedUdp() { var tcp=new RouteConnection(2,"app","TCP","10.0.0.2",1,"8.8.8.8",443,5);var udp=new RouteConnection(2,"app","UDP","10.0.0.2",2,null,null);Assert.Same(tcp,RouteAlgorithms.SelectMain(new[]{(tcp,(InterfaceRoute?)null),(udp,(InterfaceRoute?)null)})); }
    [Fact] public void RuleMatchingRequiresNonNullEvidenceAndUsesExactInterface() { var rules=new Dictionary<string,RouteRule>{{"vpn",new("wg0",null,null,"Japan")}};Assert.Null(RouteAlgorithms.MatchRule(new Dictionary<string,RouteRule>{{"x",new(null,null,null,"wrong")}},null,null));Assert.Equal("Japan",RouteAlgorithms.MatchRule(rules,new("wg0","",null,true),null)?.DisplayName); }
    [Fact] public void LoopbackConnectIsAttributedToListeningProxyPid() { var client=new RouteConnection(1,"v2rayN","TCP","127.0.0.1",50000,"127.0.0.1",18888,5);var listener=new RouteConnection(2,"xray.exe","TCP","127.0.0.1",18888,null,null,2);var got=RouteAlgorithms.AssociateLoopback(new[]{client,listener},new Dictionary<int,string>{{2,"xray.exe"}});Assert.Equal(2,got[0].ProcessId); }
    [Theory][InlineData("xray.exe")][InlineData("sing-box.exe")] public void KernelIsPresentedAsV2rayN(string process)=>Assert.Equal("v2rayN",RouteAlgorithms.ProxyDisplay(process));
    [Fact] public void ProxyClassificationRequiresNodeRuleAndReportsAmbiguousSplit() {
        var us = new RouteRule(DisplayName:"VPN·美国",NodeAddress:"203.0.113.4");
        Assert.Equal("VPN·美国", RouteAlgorithms.ProxyDecision(us, true, true, false));
        Assert.Equal("VPN·美国", RouteAlgorithms.ProxyDecision(us, true, true, true));
        Assert.Equal("直连·本机", RouteAlgorithms.ProxyDecision(new RouteRule(Direct:true), true, false, false));
        Assert.Equal("代理·v2rayN（分流）", RouteAlgorithms.ProxyDecision(us, true, true, true, confident: false));
        Assert.Equal("线路未知", RouteAlgorithms.ProxyDecision(us, false, true, false));
        Assert.Equal("线路未知", RouteAlgorithms.ProxyDecision(us, true, false, false));
        Assert.Equal("直连·本机", RouteAlgorithms.ProxyDecision(us, true, false, true));
    }
    [Fact]
    public void IdentifyNode_PicksDominantPublicIp_EvenWhenDirectOutboundsExist()
    {
        var outs = new[]
        {
            Conn("203.0.113.20", 443), Conn("203.0.113.20", 443), Conn("203.0.113.20", 443),
            Conn("198.51.100.7", 443), Conn("198.51.100.8", 80)
        };
        var guess = RouteAlgorithms.IdentifyNode(outs);
        Assert.Equal("203.0.113.20", guess.Address);
        Assert.Equal(443, guess.Port);
        Assert.True(guess.Confident);
        Assert.Equal(2, guess.OtherConnections);
    }
    [Fact]
    public void IdentifyNode_ScatteredTargetsAreDirect()
    {
        var outs = new[] { Conn("198.51.100.1", 443), Conn("198.51.100.2", 443), Conn("198.51.100.3", 80) };
        var guess = RouteAlgorithms.IdentifyNode(outs);
        Assert.Null(guess.Address);
        Assert.True(guess.Confident);
        Assert.Equal(3, guess.OtherConnections);
        Assert.Equal("直连·本机", RouteAlgorithms.ProxyDecision(null, true, false, true));
    }
    [Fact]
    public void IdentifyNode_CloseCountsAreNotGuessed()
    {
        var outs = new[]
        {
            Conn("203.0.113.20", 443), Conn("203.0.113.20", 443), Conn("203.0.113.20", 443),
            Conn("198.51.100.9", 8443), Conn("198.51.100.9", 8443), Conn("198.51.100.9", 8443)
        };
        var guess = RouteAlgorithms.IdentifyNode(outs);
        Assert.False(guess.Confident);
        Assert.Equal("代理·v2rayN（分流）", RouteAlgorithms.ProxyDecision(null, true, guess.Address is not null, guess.OtherConnections > 0, guess.Confident));
    }
    [Fact]
    public void IdentifyNode_ConfiguredAddressOverridesAutoDetect()
    {
        var outs = new[]
        {
            Conn("198.51.100.7", 443), Conn("198.51.100.7", 443), Conn("198.51.100.7", 443),
            Conn("203.0.113.20", 8443)
        };
        var guess = RouteAlgorithms.IdentifyNode(outs, configuredNode: "203.0.113.20");
        Assert.Equal("203.0.113.20", guess.Address);
        Assert.Equal(8443, guess.Port);
        Assert.True(guess.Confident);
        Assert.Equal(3, guess.OtherConnections);
    }
    static RouteConnection Conn(string remote, int port) => new(2, "xray.exe", "TCP", "10.0.0.2", 40000, remote, port, 5);
    [Theory]
    [InlineData("xray.exe", "Xray")]
    [InlineData("XRAY", "xray.exe")]
    [InlineData("sing-box.EXE", "sing-box")]
    public void ProcessNamesMatchIgnoringCaseAndExe(string left, string right) => Assert.True(RouteAlgorithms.SameProcessName(left, right));
    [Fact]
    public async Task Watch_AutoDetectsSingleKernelOutboundAsNode()
    {
        var snapshot = await WatchProxyAsync(18888, "xray.exe", nodeOutbound: true, directOutbound: false, nodeAddress: null, displayName: null, geo: "美国");
        Assert.Equal("VPN·美国", snapshot.DisplayName);
        Assert.Equal(RouteKind.Vpn, snapshot.RouteKind);
        Assert.Equal("203.0.113.20", snapshot.RemoteAddress);
        Assert.Equal(443, snapshot.RemotePort);
    }
    [Theory]
    [InlineData(10808)]
    [InlineData(10809)]
    public async Task Watch_ShowsVpnName_OnlyWhenKernelHasEstablishedNodeOutbound(int listenPort)
    {
        var snapshot = await WatchProxyAsync(listenPort, "xray.exe", nodeOutbound: true, directOutbound: false);
        Assert.Equal("VPN·美国", snapshot.DisplayName);
        Assert.Equal(RouteKind.Vpn, snapshot.RouteKind);
        Assert.Equal("203.0.113.20", snapshot.RemoteAddress);
    }
    [Fact]
    public async Task Watch_ShowsDirect_WhenKernelHasOnlyDirectOutbound_EvenIfUsNodeConfigured()
    {
        var snapshot = await WatchProxyAsync(10808, "xray.exe", nodeOutbound: false, directOutbound: true);
        Assert.Equal("直连·本机", snapshot.DisplayName);
        Assert.Equal(RouteKind.Direct, snapshot.RouteKind);
    }
    [Fact]
    public async Task Watch_ShowsSplit_WhenNodeAndDirectBothNew()
    {
        var snapshot = await WatchProxyAsync(10808, "xray.exe", nodeOutbound: true, directOutbound: true);
        Assert.Equal("代理·v2rayN（分流）", snapshot.DisplayName);
        Assert.Equal(RouteKind.Unknown, snapshot.RouteKind);
    }
    [Fact]
    public void ActivityDecision_IdleNodePlusNewDirect_IsDirect()
    {
        Assert.Equal("直连·本机", RouteAlgorithms.ActivityDecision(0, 1, "VPN·美国", "VPN·美国"));
    }
    [Fact]
    public void ActivityDecision_NewNodePlusIdleDirect_IsVpn()
    {
        Assert.Equal("VPN·美国", RouteAlgorithms.ActivityDecision(1, 0, "VPN·美国", "直连·本机"));
    }
    [Fact]
    public void ActivityDecision_BothNewIndistinguishable_IsSplit()
    {
        Assert.Equal("代理·v2rayN（分流）", RouteAlgorithms.ActivityDecision(1, 1, "VPN·美国"));
        Assert.Equal("代理·v2rayN（分流）", RouteAlgorithms.ActivityDecision(3, 2, "VPN·美国"));
    }
    [Fact]
    public void ActivityDecision_DominantSideWins()
    {
        Assert.Equal("VPN·美国", RouteAlgorithms.ActivityDecision(3, 1, "VPN·美国"));
        Assert.Equal("直连·本机", RouteAlgorithms.ActivityDecision(1, 3, "VPN·美国"));
    }
    [Fact]
    public void ActivityDecision_NoNewActivity_HoldsLast()
    {
        Assert.Equal("直连·本机", RouteAlgorithms.ActivityDecision(0, 0, "VPN·美国", "直连·本机"));
        Assert.Equal("线路未知", RouteAlgorithms.ActivityDecision(0, 0, "VPN·美国"));
    }
    [Fact]
    public async Task Watch_PausesSamplingWhenBusy()
    {
        var calls = 0;
        var busy = 0;
        var client = new RouteConnection(1, "browser", "TCP", "127.0.0.1", 50000, "127.0.0.1", 10808, 5);
        var listen = new RouteConnection(2, "xray.exe", "TCP", "127.0.0.1", 10808, null, null, 2);
        var node = new RouteConnection(2, "xray.exe", "TCP", "10.0.0.2", 40000, "203.0.113.20", 443, 5);
        var rows = new[] { client, listen, node };
        var path = Path.Combine(Path.GetTempPath(), "frm-rules-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, RouteRule>
        {
            ["v2rayn-us"] = new RouteRule(DisplayName: "VPN·美国", ProxyProcess: "xray.exe", ListenPort: 10808, NodeAddress: "203.0.113.20")
        }));
        try
        {
            using var cts = new CancellationTokenSource(2000);
            var monitor = new ForegroundRouteMonitor(new RouteMonitorOptions
            {
                ForegroundProcessId = () => 1,
                ConnectionProvider = () => { Interlocked.Increment(ref calls); return rows; },
                IsBusy = () => Volatile.Read(ref busy) != 0,
                RouteResolver = (_, _) => null,
                RulesPath = path,
                GeoLookup = (_, _) => Task.FromResult<string?>("美国"),
                Debounce = TimeSpan.Zero,
                PollInterval = TimeSpan.FromMilliseconds(20)
            });
            var run = Task.Run(async () =>
            {
                try { await foreach (var _ in monitor.WatchAsync(cts.Token)) { } }
                catch (OperationCanceledException) { }
            });
            await Task.Delay(80);
            var before = Volatile.Read(ref calls);
            Assert.True(before >= 1);
            Volatile.Write(ref busy, 1);
            await Task.Delay(160);
            var mid = Volatile.Read(ref calls);
            Volatile.Write(ref busy, 0);
            await Task.Delay(80);
            var after = Volatile.Read(ref calls);
            cts.Cancel();
            await run;
            Assert.True(mid - before <= 1, $"busy still sampled before={before} mid={mid}");
            Assert.True(after > mid, $"did not resume after={after} mid={mid}");
        }
        finally { try { File.Delete(path); } catch { } }
    }
    [Fact]
    public async Task Watch_IdleNodePlusNewDirect_IsDirect()
    {
        var client = ProxyClient(10808);
        var listen = ProxyListen(10808);
        var node = KernelOut(40000, "203.0.113.20");
        var direct = KernelOut(40001, "198.51.100.7");
        var got = await WatchTablesAsync([[client, listen, node], [client, listen, node, direct]], minSnapshots: 2);
        Assert.Equal("直连·本机", got[^1].DisplayName);
        Assert.Equal(RouteKind.Direct, got[^1].RouteKind);
    }
    [Fact]
    public async Task Watch_NewNodePlusIdleDirect_IsVpn()
    {
        var client = ProxyClient(10808);
        var listen = ProxyListen(10808);
        var node = KernelOut(40000, "203.0.113.20");
        var direct = KernelOut(40001, "198.51.100.7");
        var got = await WatchTablesAsync([[client, listen, direct], [client, listen, direct, node]], minSnapshots: 2);
        Assert.Equal("VPN·美国", got[^1].DisplayName);
        Assert.Equal(RouteKind.Vpn, got[^1].RouteKind);
        Assert.Equal("203.0.113.20", got[^1].RemoteAddress);
    }
    [Fact]
    public async Task Watch_BothNewInSameWindow_Indistinguishable_IsSplit()
    {
        var client = ProxyClient(10808);
        var listen = ProxyListen(10808);
        var node = KernelOut(40000, "203.0.113.20");
        var direct = KernelOut(40001, "198.51.100.7");
        var got = await WatchTablesAsync([[client, listen], [client, listen, node, direct]], minSnapshots: 2);
        Assert.Equal("代理·v2rayN（分流）", got[^1].DisplayName);
        Assert.Equal(RouteKind.Unknown, got[^1].RouteKind);
    }
    [Fact]
    public async Task Watch_NoNewForegroundTraffic_HoldsLastDirect()
    {
        var client = ProxyClient(10808);
        var listen = ProxyListen(10808);
        var node = KernelOut(40000, "203.0.113.20");
        var direct = KernelOut(40001, "198.51.100.7");
        var got = await WatchTablesAsync(
            [[client, listen, node], [client, listen, node, direct], [client, listen, node, direct]],
            minSnapshots: 2,
            extraPolls: 8);
        Assert.Contains(got, s => s.DisplayName == "直连·本机");
        Assert.Equal("直连·本机", got[^1].DisplayName);
        Assert.DoesNotContain(got.SkipWhile(s => s.DisplayName != "直连·本机").Skip(1), s => s.DisplayName.StartsWith("VPN·", StringComparison.Ordinal));
    }
    [Fact]
    public async Task Watch_MatchesProxyProcess_IgnoringCaseAndExeSuffix()
    {
        var snapshot = await WatchProxyAsync(10809, "Xray", nodeOutbound: true, directOutbound: false, ruleProcess: "xray.exe");
        Assert.Equal("VPN·美国", snapshot.DisplayName);
        Assert.Equal(RouteKind.Vpn, snapshot.RouteKind);
    }
    [Fact]
    public async Task Watch_ManualNodeAddressOverridesBusierAutoCandidate()
    {
        var client = ProxyClient(10808);
        var listen = ProxyListen(10808);
        var extras = new[]
        {
            KernelOut(40002, "198.51.100.7"),
            KernelOut(40003, "198.51.100.7"),
            KernelOut(40004, "198.51.100.7")
        };
        var node = KernelOut(40000, "203.0.113.20");
        var idle = new RouteConnection[] { client, listen }.Concat(extras).ToArray();
        var active = idle.Concat([node]).ToArray();
        var got = await WatchTablesAsync([idle, active], minSnapshots: 2);
        Assert.Equal("VPN·美国", got[^1].DisplayName);
        Assert.Equal("203.0.113.20", got[^1].RemoteAddress);
    }
    [Fact]
    public async Task Watch_ShowsSplit_WhenTwoPublicIpsHaveCloseCounts()
    {
        RouteConnection N(int local, string ip) => new(2, "xray.exe", "TCP", "10.0.0.2", local, ip, 443, 5);
        var extras = new[] { N(40010, "203.0.113.20"), N(40011, "203.0.113.20"), N(40012, "198.51.100.9"), N(40013, "198.51.100.9"), N(40014, "198.51.100.9") };
        var snapshot = await WatchProxyAsync(10808, "xray.exe", nodeOutbound: true, directOutbound: false, nodeAddress: null, displayName: null, extras: extras);
        Assert.Equal("代理·v2rayN（分流）", snapshot.DisplayName);
        Assert.Equal(RouteKind.Unknown, snapshot.RouteKind);
    }
    [Fact]
    public void GeoIpCache_DoesNotRefetchCachedNode()
    {
        var calls = 0;
        var cache = new GeoIpCache((_, _) => { Interlocked.Increment(ref calls); return Task.FromResult<string?>("美国"); });
        cache.Seed("203.0.113.20", "美国");
        cache.Request("203.0.113.20");
        cache.Request("203.0.113.20");
        Assert.Equal("美国", cache.TryGet("203.0.113.20"));
        Assert.Equal(0, calls);
        Assert.Equal(0, cache.RequestCount);
    }
    [Fact]
    public void TcpRowLayoutsMatchWindowsX64Abi()
    {
        Assert.Equal(24, Native.TcpRowV4Size);
        Assert.Equal(8, Native.TcpRowV4LocalPortOffset);
        Assert.Equal(16, Native.TcpRowV4RemotePortOffset);
        Assert.Equal(56, Native.TcpRowV6Size);
        Assert.Equal(20, Native.TcpRowV6LocalPortOffset);
        Assert.Equal(44, Native.TcpRowV6RemotePortOffset);
        Assert.Equal(52, Native.TcpRowV6OwnerOffset);
    }

    static RouteConnection ProxyClient(int listenPort, int localPort = 50000) => new(1, "browser", "TCP", "127.0.0.1", localPort, "127.0.0.1", listenPort, 5);
    static RouteConnection ProxyListen(int listenPort, string process = "xray.exe") => new(2, process, "TCP", "127.0.0.1", listenPort, null, null, 2);
    static RouteConnection KernelOut(int localPort, string remote, string process = "xray.exe") => new(2, process, "TCP", "10.0.0.2", localPort, remote, 443, 5);
    static async Task<RouteSnapshot> WatchProxyAsync(int listenPort, string listenerProcess, bool nodeOutbound, bool directOutbound, string? ruleProcess = "xray.exe", string? nodeAddress = "203.0.113.20", string? displayName = "VPN·美国", string? geo = null, IEnumerable<RouteConnection>? extras = null)
    {
        var connections = new List<RouteConnection> { ProxyClient(listenPort), ProxyListen(listenPort, listenerProcess) };
        if (nodeOutbound) connections.Add(KernelOut(40000, "203.0.113.20", listenerProcess));
        if (directOutbound) connections.Add(KernelOut(40001, "198.51.100.7", listenerProcess));
        if (extras is not null) connections.AddRange(extras);
        var got = await WatchTablesAsync([connections.ToArray()], listenPort, listenerProcess, ruleProcess, nodeAddress, displayName, geo);
        return got[0];
    }
    static async Task<List<RouteSnapshot>> WatchTablesAsync(RouteConnection[][] tables, int listenPort = 10808, string listenerProcess = "xray.exe", string? ruleProcess = "xray.exe", string? nodeAddress = "203.0.113.20", string? displayName = "VPN·美国", string? geo = "美国", int minSnapshots = 1, int extraPolls = 0)
    {
        var n = 0;
        var path = Path.Combine(Path.GetTempPath(), "frm-rules-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, RouteRule>
        {
            ["v2rayn-us"] = new RouteRule(DisplayName: displayName, ProxyProcess: ruleProcess, ListenPort: listenPort, NodeAddress: nodeAddress, Direct: false)
        }));
        try
        {
            using var cts = new CancellationTokenSource(2000);
            var monitor = new ForegroundRouteMonitor(new RouteMonitorOptions
            {
                ForegroundProcessId = () => 1,
                ConnectionProvider = () =>
                {
                    var idx = Math.Min(n, tables.Length - 1);
                    n++;
                    if (extraPolls > 0 && n >= tables.Length + extraPolls) cts.Cancel();
                    return tables[idx];
                },
                RouteResolver = (_, _) => null,
                RulesPath = path,
                GeoLookup = geo is null ? null : (_, _) => Task.FromResult<string?>(geo),
                Debounce = TimeSpan.Zero,
                PollInterval = TimeSpan.FromMilliseconds(10)
            });
            var got = new List<RouteSnapshot>();
            try
            {
                await foreach (var snapshot in monitor.WatchAsync(cts.Token))
                {
                    got.Add(snapshot);
                    if (extraPolls == 0 && n >= tables.Length && got.Count >= minSnapshots) break;
                }
            }
            catch (OperationCanceledException) { }
            if (got.Count == 0) throw new InvalidOperationException("No snapshot");
            return got;
        }
        finally { try { File.Delete(path); } catch { } }
    }
    [Fact] public void InjectedRouteLookupReturnsProvidedInterfaceAndMissingEvidenceIsUnknown() { var resolver=new WindowsRouteResolver(_=>(7,IPAddress.Parse("10.0.0.1")));var first=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>{try{return n.GetIPProperties().GetIPv4Properties()?.Index==7||n.GetIPProperties().GetIPv6Properties()?.Index==7;}catch{return false;}}); if(first is not null) Assert.Equal(first.Name,resolver.Resolve("8.8.8.8")?.Name);var missing=new WindowsRouteResolver(_=>null);Assert.Null(missing.Resolve("8.8.8.8")); }
    [Fact] public void NativeRouteLayoutsMatchWindowsX64Abi() { Assert.Equal(104,WindowsRouteResolver.NativeRouteRowSize);Assert.Equal(8,WindowsRouteResolver.NativeRouteInterfaceIndexOffset);Assert.Equal(48,WindowsRouteResolver.NativeRouteNextHopOffset);Assert.Equal(28,WindowsRouteResolver.NativeSockaddrSize);Assert.Equal(4,WindowsRouteResolver.NativeSockaddrV4AddressOffset);Assert.Equal(8,WindowsRouteResolver.NativeSockaddrV6AddressOffset); }
    [Fact] public void NativeRouteLookupSmokeDoesNotSendPackets() { if(!OperatingSystem.IsWindows())return;var resolver=new WindowsRouteResolver();var route=resolver.Resolve("203.0.113.9");Assert.NotNull(route); }
    [Fact]
    public void Probe_ConnectionTableReadTime()
    {
        if (!OperatingSystem.IsWindows()) return;
        _ = RouteTiming.MeasureConnectionTableRead();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        const int n = 8;
        var max = TimeSpan.Zero;
        for (var i = 0; i < n; i++)
        {
            var one = RouteTiming.MeasureConnectionTableRead();
            if (one > max) max = one;
        }
        sw.Stop();
        var avgMs = sw.Elapsed.TotalMilliseconds / n;
        System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "frm-conn-read-ms.txt"), $"avg={avgMs:0.000};max={max.TotalMilliseconds:0.000}");
        Assert.True(avgMs < 200, $"connection table read too slow: {avgMs:0.00} ms");
    }
    [Fact] public void UdpInferenceRequiresSpecificLocalAddressEvidence() { var tcp=new RouteConnection(1,"app","TCP","192.168.1.4",50000,"203.0.113.8",443,5);Assert.True(RouteAlgorithms.CanInferUdpRoute(new RouteConnection(1,"app","UDP","192.168.1.4",53000,null,null),new[]{tcp}));Assert.False(RouteAlgorithms.CanInferUdpRoute(new RouteConnection(1,"app","UDP","0.0.0.0",53000,null,null),new[]{tcp})); }
}




