using System.Runtime.InteropServices;
using System.Text;
using JusSync.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace JusSync.Windows.Platform;

internal sealed class DeviceCatalog
{
    private static readonly PropertyKey ContainerKey = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);

    public static Endpoint[] Read(MMDeviceEnumerator enumerator, DataFlow flow, DeviceState mask) =>
        enumerator.EnumerateAudioEndPoints(flow, mask).Select(device =>
        {
            using (device)
            {
                try
                {
                    string name = device.FriendlyName;
                    string details = $"{name} {device.DeviceFriendlyName} {device.InstanceId} {DeviceParents(device.ID, device.InstanceId)}";
                    string container = device.Properties[ContainerKey]?.Value?.ToString() ?? "";
                    if (container == Guid.Empty.ToString()) container = "";
                    int form = Convert.ToInt32(device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor]?.Value ?? -1);
                    return new Endpoint(device.ID, name, Classify(details, form, flow), device.State == DeviceState.Active, container);
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or FormatException or OverflowException)
                {
                    AppFiles.Error("Ler metadados de saída de áudio", ex);
                    return null;
                }
            }
        }).OfType<Endpoint>().OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal static EndpointKind Classify(string value, int form, DataFlow flow)
    {
        if (Has(value, "VB-Audio", "VB-CABLE", "Jus Sync Virtual Audio", "Virtual Audio Cable", "Virtual Audio Device",
                "Voicemeeter", "BlackHole", "CABLE Input"))
            return EndpointKind.Virtual;
        if (Has(value, "BTHHF", "hands-free", "hands free", "AG audio", "viva-voz"))
            return EndpointKind.HandsFree;
        if (Has(value, "BLUETOOTH", "BTHENUM", "BTHLE", "BTHA2DP", "BthLEAudio", "Echo Dot", "Alexa", "BTH\\"))
            return EndpointKind.Bluetooth;
        if (flow == DataFlow.Render && (form == 9 || Has(value, "HDMI", "Display Audio", "NVIDIA High Definition Audio")))
            return EndpointKind.Hdmi;
        return form is 1 or 3 or 5 ? EndpointKind.Speakers : EndpointKind.Other;
    }

    private static bool Has(string value, params string[] terms) =>
        terms.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static string DeviceParents(string endpoint, string instance)
    {
        if (Locate(out uint node, "SWD\\MMDEVAPI\\" + endpoint, 0) != 0 &&
            Locate(out node, instance, 0) != 0)
            return "";
        var identity = new StringBuilder(200);
        var buffer = new StringBuilder(512);
        for (int level = 0; level < 8; level++)
        {
            buffer.Clear();
            if (DeviceId(node, buffer, buffer.Capacity, 0) == 0) identity.Append(' ').Append(buffer);
            if (GetParent(out node, node, 0) != 0) break;
        }
        return identity.ToString();
    }

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
    private static extern int Locate(out uint node, string deviceId, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", CharSet = CharSet.Unicode)]
    private static extern int DeviceId(uint node, StringBuilder text, int size, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static extern int GetParent(out uint parent, uint node, uint flags);
}

internal sealed class EndpointNotifications(Action changed) : IMMNotificationClient
{
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => changed();
    public void OnDeviceAdded(string deviceId) => changed();
    public void OnDeviceRemoved(string deviceId) => changed();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => changed();

    public void OnPropertyValueChanged(string deviceId, PropertyKey key) => changed();
}
