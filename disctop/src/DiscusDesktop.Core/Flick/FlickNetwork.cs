using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DiscusDesktop.Core.Flick;

/// <summary>An address a phone may connect to. With <c>SubnetOnly</c>, only from the same part of the same network.</summary>
public sealed record FlickLan(IPAddress Address, int Prefix, bool SubnetOnly);

/// <summary>What may be done with an address, going by the kind of network it is on.</summary>
public enum FlickUse { AnyPrivate, SubnetOnly, Blocked, Unknown }

/// <summary>Which of this PC's addresses a phone may use, and from where. A network Windows marks public is left out
/// until it is allowed by name here, and then takes only its own subnet. So does a shared (100.64.0.0/10) address.</summary>
[SupportedOSPlatform("windows")]
public static class FlickNetwork
{
    private static readonly string[] Virtual = ["virtual", "hyper-v", "vpn", "wsl", "tap-", "wintun", "wireguard", "tailscale", "vmware", "virtualbox"];

    /// <summary>The addresses to listen for, those with a gateway first. <c>Blocked</c> names the connected public networks
    /// that would have an address here if they were in <paramref name="allowed"/>. <c>Unknown</c> is true when Windows has
    /// not said yet what kind some network is: nothing is offered there, and it is worth asking again shortly.</summary>
    public static (IReadOnlyList<FlickLan> Lans, IReadOnlyList<Guid> Blocked, IReadOnlyList<Guid> Allowed, bool Unknown) Find(IReadOnlyCollection<Guid> allowed)
    {
        var networks = Networks();
        var unknown = false;
        var found = new List<(FlickLan Lan, bool Gateway)>();
        var blocked = new HashSet<Guid>();
        var used = new HashSet<Guid>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up
                || adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    or NetworkInterfaceType.GigabitEthernet)
                || Virtual.Any(v => adapter.Description.Contains(v, StringComparison.OrdinalIgnoreCase)))
                continue;
            var properties = adapter.GetIPProperties();
            var gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            (Guid Id, bool Public)? network = Guid.TryParse(adapter.Id, out var adapterId) && networks.TryGetValue(adapterId, out var known) ? known : null;
            foreach (var unicast in properties.UnicastAddresses)
            {
                var address = unicast.Address;
                if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)
                    || !(FlickServer.IsPrivate(address) || IsShared(address)))
                    continue;
                var use = Judge(network, address, allowed);
                if (use == FlickUse.Unknown)
                    unknown = true;
                else if (use == FlickUse.Blocked)
                    blocked.Add(network!.Value.Id);
                else
                {
                    if (network!.Value.Public)
                        used.Add(network.Value.Id);
                    found.Add((new FlickLan(address, unicast.PrefixLength, use == FlickUse.SubnetOnly), gateway));
                }
            }
        }
        return ([.. found.OrderByDescending(f => f.Gateway).Select(f => f.Lan)], [.. blocked], [.. used], unknown);
    }

    /// <summary>Only a network Windows calls private or domain is open to any private address. A public one needs the
    /// person's yes, and one Windows says nothing about gets nothing.</summary>
    public static FlickUse Judge((Guid Id, bool Public)? network, IPAddress address, IReadOnlyCollection<Guid> allowed) => network switch
    {
        null => FlickUse.Unknown,
        { Public: true } n => allowed.Contains(n.Id) ? FlickUse.SubnetOnly : FlickUse.Blocked,
        _ => IsShared(address) ? FlickUse.SubnetOnly : FlickUse.AnyPrivate,
    };

    /// <summary>100.64.0.0/10: what carriers and large shared networks hand out. Also used by VPNs such as Tailscale, whose
    /// adapters are left out above.</summary>
    public static bool IsShared(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork
        && address.GetAddressBytes() is [100, >= 64 and < 128, _, _];

    /// <summary>Whether a connection from <paramref name="from"/> to this PC's address <paramref name="to"/> is taken.</summary>
    public static bool Accepts(IReadOnlyList<FlickLan> lans, IPAddress from, IPAddress to)
    {
        if (from.IsIPv4MappedToIPv6)
            from = from.MapToIPv4();
        if (to.IsIPv4MappedToIPv6)
            to = to.MapToIPv4();
        if (IPAddress.IsLoopback(to))
            return IPAddress.IsLoopback(from);
        if (from.AddressFamily != AddressFamily.InterNetwork || lans.FirstOrDefault(l => l.Address.Equals(to)) is not { } lan)
            return false;
        return lan.SubnetOnly ? SameSubnet(from, to, lan.Prefix) : FlickServer.IsPrivate(from);
    }

    private static bool SameSubnet(IPAddress a, IPAddress b, int prefix)
    {
        if (prefix is < 8 or > 32)
            return false; // no believable subnet: take nothing rather than everything
        var mask = uint.MaxValue << (32 - prefix);
        return (Number(a) & mask) == (Number(b) & mask);

        static uint Number(IPAddress address) => BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
    }

    /// <summary>Each connected adapter with its network's id and whether that is public, from Windows' network list.
    /// What cannot be read is left out, and so counts as unknown.</summary>
    private static Dictionary<Guid, (Guid Id, bool Public)> Networks()
    {
        var adapters = new Dictionary<Guid, (Guid, bool)>();
        try
        {
            if (Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")) is not { } type)
                return adapters;
            dynamic manager = Activator.CreateInstance(type)!;
            foreach (dynamic network in manager.GetNetworks(1)) // connected ones
            {
                var category = (int)network.GetCategory(); // 0 public, 1 private, 2 domain
                var id = ((INetwork)(object)network).GetNetworkId();
                foreach (dynamic connection in network.GetNetworkConnections())
                    adapters[((INetworkConnection)(object)connection).GetAdapterId()] = (id, category is not (1 or 2));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // what is missing is offered to nobody
        }
        return adapters;
    }
}

/// <summary>A network, as far as its id (the methods in their COM order).</summary>
[ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetwork
{
    [return: MarshalAs(UnmanagedType.BStr)]
    string GetName();

    void SetName([MarshalAs(UnmanagedType.BStr)] string name);

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetDescription();

    void SetDescription([MarshalAs(UnmanagedType.BStr)] string description);

    Guid GetNetworkId();
}

/// <summary>One connection of a network. Declared here because Windows' automation interface cannot hand a GUID to
/// late-bound calls. The methods are in their COM order, up to the one that is used.</summary>
[ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetworkConnection
{
    [return: MarshalAs(UnmanagedType.IDispatch)]
    object GetNetwork();

    bool IsConnectedToInternet { [return: MarshalAs(UnmanagedType.VariantBool)] get; }

    bool IsConnected { [return: MarshalAs(UnmanagedType.VariantBool)] get; }

    int GetConnectivity();

    Guid GetConnectionId();

    Guid GetAdapterId();
}

/// <summary>Announces the listener as _discus._tcp on the local network, through Windows' own mDNS.</summary>
[SupportedOSPlatform("windows")]
public sealed class FlickAnnouncement : IDisposable
{
    private const uint Pending = 9506; // DNS_REQUEST_PENDING

    [StructLayout(LayoutKind.Sequential)]
    private struct Request
    {
        public uint Version;
        public uint InterfaceIndex;
        public IntPtr Instance;
        public IntPtr Completed;
        public IntPtr Context;
        public IntPtr Credentials;
        public int Unicast;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Completion(uint status, IntPtr context, IntPtr instance);

    // held for the life of the app: Windows may call it after the announcement is gone
    private static readonly Completion Done = (_, _, instance) =>
    {
        if (instance != IntPtr.Zero)
            DnsServiceFreeInstance(instance);
    };

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DnsServiceConstructInstance(string service, string host, in uint ip4, IntPtr ip6,
        ushort port, ushort priority, ushort weight, uint count, string[] keys, string[] values);

    [DllImport("dnsapi.dll")]
    private static extern uint DnsServiceRegister(IntPtr request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    private static extern uint DnsServiceDeRegister(IntPtr request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    private static extern void DnsServiceFreeInstance(IntPtr instance);

    private IntPtr _request;

    public FlickAnnouncement(string name, string id, IPAddress address, int port)
    {
        var label = new string([.. name.Where(c => c != '.' && !char.IsControl(c)).Take(20)]);
        var ip = BitConverter.ToUInt32(address.GetAddressBytes());
        var instance = DnsServiceConstructInstance($"{(label.Length == 0 ? "Discus" : label)}._discus._tcp.local",
            $"{Environment.MachineName}.local", in ip, IntPtr.Zero, (ushort)port, 0, 0, 3, ["v", "id", "name"], ["1", id, name]);
        if (instance == IntPtr.Zero)
            return;
        // the request and its instance stay allocated: the same one takes the announcement back
        var request = Marshal.AllocHGlobal(Marshal.SizeOf<Request>());
        Marshal.StructureToPtr(new Request { Version = 1, Instance = instance, Completed = Marshal.GetFunctionPointerForDelegate(Done) }, request, false);
        if (DnsServiceRegister(request, IntPtr.Zero) == Pending)
            _request = request;
    }

    public void Dispose()
    {
        if (_request != IntPtr.Zero)
            DnsServiceDeRegister(_request, IntPtr.Zero);
        _request = IntPtr.Zero;
    }
}
