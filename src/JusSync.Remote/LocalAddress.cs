using System.Net;
using System.Net.Sockets;

namespace JusSync.Remote;

public sealed record LocalAddress(IPAddress Ip, int Prefix, Guid Adapter, Guid Network)
{
    public bool InSubnet(IPAddress? remote)
    {
        if (remote is null || remote.AddressFamily != AddressFamily.InterNetwork || Prefix is < 1 or > 32)
            return false;
        uint mask = uint.MaxValue << (32 - Prefix);
        return (ToUint(Ip) & mask) == (ToUint(remote) & mask);
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static uint ToUint(IPAddress address) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
}
