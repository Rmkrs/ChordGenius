using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ChordGenius.Core;

/// <summary>
/// Virtual MIDI cables from the MIDI service built into Windows 11, so no driver is needed.
/// We talk to the service the way Microsoft's own SDK does (github.com/microsoft/MIDI, MIT); that SDK
/// is still a preview download. A cable lives until the MIDI service or Windows restarts.
/// </summary>
public static class LoopbackPort
{
    private const string LoopbackTransport = "{942BF02D-93C0-4EA8-B03E-D51156CA75E1}";

    /// <summary>Creates a cable: what is sent to <paramref name="sendName"/> arrives at <paramref name="receiveName"/>.</summary>
    /// <returns>The raw answer of the service.</returns>
    public static string Create(Guid id, string sendName, string receiveName, string uniqueId)
    {
        JsonObject Endpoint(string name, string side) => new()
        {
            ["name"] = name,
            ["description"] = "Created by ChordGenius",
            ["uniqueIdentifier"] = uniqueId + side,
            ["umpOnly"] = false,
        };
        return Update(new JsonObject
        {
            ["create"] = new JsonObject
            {
                [id.ToString("B")] = new JsonObject { ["endpointA"] = Endpoint(sendName, "A"), ["endpointB"] = Endpoint(receiveName, "B") },
            },
        });
    }

    public static string Remove(Guid id) => Update(new JsonObject { ["remove"] = new JsonArray(id.ToString("B")) });

    public static bool Succeeded(string response)
    {
        try { return JsonNode.Parse(response)?["success"]?.GetValue<bool>() == true; }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
    }

    private static string Update(JsonObject section)
    {
        var json = new JsonObject { ["endpointTransportPluginSettings"] = new JsonObject { [LoopbackTransport] = section } }.ToJsonString();
        var transport = (IMidiTransport)new MidiSrvTransport();
        var iid = typeof(IMidiTransportConfigurationManager).GUID;
        transport.Activate(ref iid, out var activated);
        var manager = (IMidiTransportConfigurationManager)activated;
        try
        {
            manager.Initialize(Guid.Empty, 0, 0);
            var hr = manager.UpdateConfiguration(json, out var response);
            var text = response == 0 ? "" : Marshal.PtrToStringUni(response) ?? "";
            if (response != 0) Marshal.FreeCoTaskMem(response);
            return text.Length > 0 ? text : $"{{\"success\":false,\"message\":\"HRESULT 0x{hr:X8}\"}}";
        }
        finally
        {
            manager.Shutdown();
            Marshal.ReleaseComObject(manager);
            Marshal.ReleaseComObject(transport);
        }
    }

    [ComImport, Guid("2BA15E4E-5417-4A66-85B8-2B2260EFBC84")]
    private class MidiSrvTransport;

    [ComImport, Guid("EA264200-3328-49E5-8815-73649A8748BE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMidiTransport
    {
        void Activate(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object activated);
    }

    [ComImport, Guid("F19DD642-1809-4497-9EEE-F230B11BD6FB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMidiTransportConfigurationManager
    {
        void Initialize(in Guid transportId, nint deviceManager, nint serviceConfigurationManager);
        [PreserveSig] int UpdateConfiguration([MarshalAs(UnmanagedType.LPWStr)] string json, out nint response);
        [PreserveSig] int Shutdown();
    }
}
