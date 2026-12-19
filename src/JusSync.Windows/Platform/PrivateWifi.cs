using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using JusSync.Remote;

namespace JusSync.Windows.Platform;

internal static class PrivateWifi
{
    public static LocalAddress? Find(LocalAddress? existing = null)
    {
        var wireless = NetworkInterface.GetAllNetworkInterfaces().Where(nic =>
            nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && nic.OperationalStatus == OperationalStatus.Up)
            .Select(nic => (Nic: nic, Adapter: Guid.TryParse(nic.Id, out Guid id) ? id : Guid.Empty))
            .Where(nic => nic.Adapter != Guid.Empty && (existing == null || nic.Adapter == existing.Adapter))
            .ToDictionary(value => value.Adapter, value => value.Nic);
        if (wireless.Count == 0) return null;

        object? manager = null;
        IConnections? connections = null;
        try
        {
            manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!);
            ((INetworkList)manager!).GetNetworkConnections(out connections);
            while (connections.Next(1, out var connection, out uint fetched) == 0 && fetched != 0)
            {
                INetwork? network = null;
                try
                {
                    connection.GetAdapterId(out Guid adapter);
                    if (!wireless.TryGetValue(adapter, out var nic)) continue;
                    connection.GetNetwork(out network);
                    network.GetCategory(out int category);
                    if (category != 1) continue;
                    network.GetNetworkId(out Guid networkId);
                    if (existing != null && existing.Network != networkId) continue;
                    foreach (var ip in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (!LocalAddress.IsPrivate(ip.Address) || ip.PrefixLength is < 8 or > 30 ||
                            ip.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred) continue;
                        var address = new LocalAddress(ip.Address, ip.PrefixLength, adapter, networkId);
                        if (existing == null || address == existing) return address;
                    }
                }
                finally
                {
                    Release(network);
                    Release(connection);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or NetworkInformationException or InvalidCastException)
        {
            AppFiles.Log($"Verificação Wi-Fi indisponível ({ex.HResult:X8}).");
        }
        finally
        {
            Release(connections);
            Release(manager);
        }
        return null;
    }

    private static void Release(object? value)
    {
        if (value != null) Marshal.ReleaseComObject(value);
    }

    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkList
    {
        void GetNetworks(int flags, out IntPtr networks);
        void GetNetwork(Guid id, out IntPtr network);
        void GetNetworkConnections([MarshalAs(UnmanagedType.Interface)] out IConnections connections);
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnections
    {
        void GetNewEnum(out IntPtr enumerator);
        [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IConnection connection, out uint fetched);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnection
    {
        void GetNetwork([MarshalAs(UnmanagedType.Interface)] out INetwork network);
        void IsConnectedToInternet(out short connected);
        void IsConnected(out short connected);
        void GetConnectivity(out int flags);
        void GetConnectionId(out Guid id);
        void GetAdapterId(out Guid id);
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        void GetName([MarshalAs(UnmanagedType.BStr)] out string name);
        void SetName([MarshalAs(UnmanagedType.BStr)] string name);
        void GetDescription([MarshalAs(UnmanagedType.BStr)] out string description);
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string description);
        void GetNetworkId(out Guid id);
        void GetDomainType(out int domain);
        void GetNetworkConnections(out IntPtr connections);
        void GetTimeCreatedAndConnected(out uint a, out uint b, out uint c, out uint d);
        void IsConnectedToInternet(out short connected);
        void IsConnected(out short connected);
        void GetConnectivity(out int flags);
        void GetCategory(out int category);
    }
}
