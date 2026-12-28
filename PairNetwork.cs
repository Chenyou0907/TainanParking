using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using Windows.Networking.Connectivity;

namespace Parking;

internal record PairNetwork(string Name,IPAddress Address,bool Virtual,bool Preferred,bool Gateway)
{
    static readonly string[] VirtualNames=["ZeroTier","Tailscale","WireGuard","VPN","Virtual","vEthernet",
        "VMware","Hyper-V","TAP-Windows","Wintun","Loopback","Docker","Hamachi","Radmin"];

    internal static bool IsVirtual(NetworkInterfaceType type,string description)=>
        type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp ||
        VirtualNames.Any(word=>description.Contains(word,StringComparison.OrdinalIgnoreCase));

    internal static PairNetwork[] Sort(IEnumerable<PairNetwork> networks)=>networks
        .Where(n=>LinkSession.Local(n.Address) && !IPAddress.IsLoopback(n.Address))
        .OrderBy(n=>n.Virtual).ThenByDescending(n=>n.Preferred).ThenByDescending(n=>n.Gateway)
        .ThenBy(n=>n.Name).DistinctBy(n=>n.Address).ToArray();

    internal static PairNetwork[] Available()
    {
        Guid? primary=null;
        try{primary=NetworkInformation.GetInternetConnectionProfile()?.NetworkAdapter?.NetworkAdapterId;}
        catch{ /* A local network can work without an Internet profile. */ }
        List<PairNetwork> list=[];
        foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(adapter.OperationalStatus!=OperationalStatus.Up)continue;
            try
            {
                var p=adapter.GetIPProperties();
                bool gateway=p.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                bool preferred=Guid.TryParse(adapter.Id,out var id) && id==primary;
                bool special=IsVirtual(adapter.NetworkInterfaceType,adapter.Name+" "+adapter.Description);
                foreach(var ip in p.UnicastAddresses)
                    if(ip.Address.AddressFamily==AddressFamily.InterNetwork &&
                        ip.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred)
                        list.Add(new(adapter.Name,ip.Address,special,preferred,gateway));
            }
            catch(NetworkInformationException){ /* Adapter disconnected during enumeration. */ }
        }
        return Sort(list);
    }
}

// A short code is issued only on the desktop. Never put it in a URL or log.
internal sealed class PairCode
{
    readonly object gate=new();
    string? code;
    DateTime until;
    int attempts;
    internal void Issue(DateTime now,DateTime sessionEnd)
    {
        lock(gate)
        {
            code=RandomNumberGenerator.GetInt32(100_000_000).ToString("D8");
            until=now.AddMinutes(5)<sessionEnd?now.AddMinutes(5):sessionEnd;
            attempts=5;
        }
    }
    internal string? Current(DateTime now)
    {
        lock(gate)return attempts>0 && now<until?code:null;
    }
    internal bool Redeem(string value,DateTime now)
    {
        lock(gate)
        {
            if(code==null || attempts==0 || now>=until)return false;
            attempts--;
            if(!string.Equals(code,value,StringComparison.Ordinal))return false;
            code=null;
            return true;
        }
    }
}
