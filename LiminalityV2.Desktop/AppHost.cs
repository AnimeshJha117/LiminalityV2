using System;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using LiminalityV2.App;
using LiminalityV2.Crypto;
using LiminalityV2.Storage;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Collections.Generic;
using LiminalityV2.Network;
using System.Text.Json;

namespace LiminalityV2.Desktop;

public sealed class AppHost : IAsyncDisposable
{
    private const int DefaultPort = 47100;
    // Built-in default so a fresh install works without any setup.
    //Leave empty to run with no relay.
    private const string DefaultRelay = "";

    // Optional file in the data folder
    private static string? ReadRelaySetting(string dataDir)
    {
        var path = Path.Combine(dataDir, "settings.json");
        if (!File.Exists(path)) return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("relay", out var value) ? value.GetString() : null;
        }
        catch (Exception)
        {
            return null; // a broken settings file must never stop the app from starting
        }
    }

    public ChatService Chat { get; }
    public string ListenInfo { get; }
    public string DataDir { get; }
    public string FilesDir { get; }

    private AppHost(ChatService chat, string listenInfo, string dataDir, string filesDir)
    {
        Chat = chat;
        ListenInfo = listenInfo;
        DataDir = dataDir;
        FilesDir = filesDir;
    }

    public static AppHost Create(string[] args, Identity identity)
    {
        var locations = StorageLocations.Resolve(args);
        var dataDir = locations.DataDir;
        var port = int.TryParse(GetArg(args, "--port"), out var p) ? p : DefaultPort;

        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(locations.FilesDir);

        var messages = new MessageStore(Path.Combine(dataDir, "messages.db"));
        messages.Initialize();

        var contacts = new ContactStore(Path.Combine(dataDir, "contacts.db"));
        contacts.Initialize();
        
        var listenAny = string.Equals(GetArg(args, "--listen"), "any", StringComparison.OrdinalIgnoreCase);
        var bindAddress = listenAny ? IPAddress.Any : IPAddress.Loopback;
        var relayArg = GetArg(args, "--relay") ?? ReadRelaySetting(dataDir) ?? (DefaultRelay.Length > 0 ? DefaultRelay : null);
        
        RelayEndpoint.TryParse(relayArg, out var relay); // null when missing or invalid
        
        var relayNote = relayArg is null ? "" : relay is null ? " Relay ignored: use --relay host:port." : $" Relay: {relay}.";
        var files = new FileStore(locations.FilesDir);
        var chat = new ChatService(identity, messages, contacts, port, bindAddress: bindAddress, relay: relay, files: files);
        chat.Start();
        
        var info = listenAny ? $"Listening on port {chat.ListenPort}. Reachable at: {string.Join(", ", GetLanAddresses())}" : $"Listening on port {chat.ListenPort}";
        return new AppHost(chat, info + relayNote, dataDir, locations.FilesDir);
    }

    private static string? GetArg(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
    
    [SupportedOSPlatform("windows")]
    public static IdentityStore OpenIdentityStore(string[] args)
    {
        var dataDir = StorageLocations.Resolve(args).DataDir;
        Directory.CreateDirectory(dataDir);

        return new IdentityStore(Path.Combine(dataDir, "identity.key"), new DpapiKeyProtector());
    }
    
    private static IEnumerable<string> GetLanAddresses() => NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString());

    public ValueTask DisposeAsync() => Chat.DisposeAsync();
}