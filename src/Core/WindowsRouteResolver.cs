using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace RouteMonitor.Core;

/// <summary>Resolves an IP destination through the Windows IP Helper routing table.</summary>
public sealed class WindowsRouteResolver
{
    private readonly Func<IPAddress, (uint InterfaceIndex, IPAddress? NextHop)?> lookup;
    public WindowsRouteResolver() : this(LookupNative) { }
    public WindowsRouteResolver(Func<IPAddress, (uint InterfaceIndex, IPAddress? NextHop)?> lookup) => this.lookup = lookup;

    public InterfaceRoute? Resolve(string? remoteAddress, string? localAddress = null)
    {
        if (!IPAddress.TryParse(remoteAddress, out var destination) || IPAddress.IsLoopback(destination)) return null;
        var result = lookup(destination);
        if (result is null) return null;
        var ni = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
        {
            try { return n.GetIPProperties().GetIPv4Properties()?.Index == result.Value.InterfaceIndex || n.GetIPProperties().GetIPv6Properties()?.Index == result.Value.InterfaceIndex; }
            catch { return false; }
        });
        if (ni is null) return null;
        var hop = result.Value.NextHop;
        var gateway = hop is not null && !hop.Equals(IPAddress.Any) && !hop.Equals(IPAddress.IPv6Any) ? hop.ToString() : null;
        var text = ni.Name + " " + ni.Description;
        var vpn = new[] { "vpn", "tun", "tap", "wintun", "wireguard", "openvpn" }.Any(x => text.Contains(x, StringComparison.OrdinalIgnoreCase));
        return new InterfaceRoute(ni.Name, ni.Description, gateway, vpn);
    }

    // Native layout: x64 MIB_IPFORWARD_ROW2 is 104 bytes; InterfaceIndex=8,
    // NextHop=48. SOCKADDR_INET is 28 bytes, with IPv4 address at +4 and IPv6 at +8.
    public static int NativeRouteRowSize => Marshal.SizeOf<MibIpForwardRow2>();
    public static int NativeRouteInterfaceIndexOffset => Marshal.OffsetOf<MibIpForwardRow2>(nameof(MibIpForwardRow2.InterfaceIndex)).ToInt32();
    public static int NativeRouteNextHopOffset => Marshal.OffsetOf<MibIpForwardRow2>(nameof(MibIpForwardRow2.NextHop)).ToInt32();
    public static int NativeSockaddrSize => Marshal.SizeOf<SockaddrInet>();
    public static int NativeSockaddrV4AddressOffset => Marshal.OffsetOf<SockaddrInet>(nameof(SockaddrInet.Ipv4Address)).ToInt32();
    public static int NativeSockaddrV6AddressOffset => Marshal.OffsetOf<SockaddrInet>(nameof(SockaddrInet.Ipv6Low)).ToInt32();

    private static (uint, IPAddress?)? LookupNative(IPAddress destination)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var route = Marshal.AllocHGlobal(Marshal.SizeOf<MibIpForwardRow2>());
        var source = Marshal.AllocHGlobal(Marshal.SizeOf<SockaddrInet>());
        try
        {
            Marshal.StructureToPtr(new MibIpForwardRow2(), route, false);
            Marshal.StructureToPtr(MakeSockaddr(destination), source, false);
            var target = MakeSockaddr(destination);
            var status = GetBestRoute2(IntPtr.Zero, 0, IntPtr.Zero, ref target, 0, route, source);
            if (status != 0) return null;
            var row = Marshal.PtrToStructure<MibIpForwardRow2>(route);
            var next = Marshal.PtrToStructure<SockaddrInet>(IntPtr.Add(route, NativeRouteNextHopOffset));
            return (row.InterfaceIndex, ReadAddress(next));
        }
        finally { Marshal.FreeHGlobal(source); Marshal.FreeHGlobal(route); }
    }

    private static SockaddrInet MakeSockaddr(IPAddress address)
    {
        var s = new SockaddrInet { Family = address.AddressFamily == AddressFamily.InterNetwork ? (ushort)2 : (ushort)23 };
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork) s.Ipv4Address = BitConverter.ToUInt32(bytes);
        else { s.Ipv6Low = BitConverter.ToUInt64(bytes, 0); s.Ipv6High = BitConverter.ToUInt64(bytes, 8); s.ScopeId = checked((uint)address.ScopeId); }
        return s;
    }
    private static IPAddress? ReadAddress(SockaddrInet s) => s.Family switch
    {
        2 => new IPAddress(BitConverter.GetBytes(s.Ipv4Address)),
        23 => new IPAddress(BitConverter.GetBytes(s.Ipv6Low).Concat(BitConverter.GetBytes(s.Ipv6High)).ToArray(), s.ScopeId),
        _ => null
    };

    [StructLayout(LayoutKind.Explicit, Size = 28)] private struct SockaddrInet
    {
        [FieldOffset(0)] public ushort Family;
        [FieldOffset(4)] public uint Ipv4Address;
        [FieldOffset(8)] public ulong Ipv6Low;
        [FieldOffset(16)] public ulong Ipv6High;
        [FieldOffset(24)] public uint ScopeId;
    }
    [StructLayout(LayoutKind.Explicit, Size = 104)] private struct MibIpForwardRow2
    {
        [FieldOffset(8)] public uint InterfaceIndex;
        [FieldOffset(48)] public SockaddrInet NextHop;
    }
    [DllImport("iphlpapi.dll", ExactSpelling = true)] private static extern uint GetBestRoute2(IntPtr interfaceLuid, uint interfaceIndex, IntPtr sourceAddress, ref SockaddrInet destinationAddress, uint addressSortOptions, IntPtr bestRoute, IntPtr bestSourceAddress);
}


