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
using LiminalityV2.Desktop.Models;
using LiminalityV2.Desktop.Services;

namespace LiminalityV2.Desktop;

public sealed class AppHost : IAsyncDisposable
{
    private const int DefaultPort = 47100;
    public string ActiveRelayAddress { get; }
    public NetworkSettings NetworkSettings { get; }
    public bool RelayCommandLineOverride { get; }
    public bool ListenCommandLineOverride { get; }
    public ChatService Chat { get; }
    public string ListenInfo { get; }
    public string DataDir { get; }
    public string FilesDir { get; }

    private AppHost(ChatService chat, string listenInfo, string dataDir, string filesDir, NetworkSettings networkSettings, string activeRelayAddress, bool relayCommandLineOverride, bool listenCommandLineOverride)
    {
        Chat = chat;
        ListenInfo = listenInfo;
        DataDir = dataDir;
        FilesDir = filesDir;
        ActiveRelayAddress = activeRelayAddress;
        NetworkSettings = networkSettings;
        RelayCommandLineOverride = relayCommandLineOverride;
        ListenCommandLineOverride = listenCommandLineOverride;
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
        
        var networkSettings = new NetworkSettingsService(dataDir).Load();

        var relayArgument = GetArg(args, "--relay");
        var listenArgument = GetArg(args, "--listen");

        var relayCommandLineOverride = relayArgument is not null;
        var listenCommandLineOverride = listenArgument is not null;
        var relayArg = relayCommandLineOverride ? relayArgument : networkSettings.Relay;
        var listenAny = listenCommandLineOverride ? string.Equals(listenArgument, "any", StringComparison.OrdinalIgnoreCase)
            : networkSettings.ListenOnAllInterfaces;

        var bindAddress = listenAny ? IPAddress.Any : IPAddress.Loopback;
        RelayEndpoint.TryParse(relayArg, out var relay);

        var relayNote = string.IsNullOrWhiteSpace(relayArg) ? "" : relay is null ? " Relay ignored: enter a valid host:port in Network." : $" Relay: {relay}.";
        var listenNote = listenCommandLineOverride &&
                         !string.Equals(listenArgument, "any", StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(listenArgument, "loopback", StringComparison.OrdinalIgnoreCase) 
            ? " --listen accepts 'any' or 'loopback'; using loopback." : "";
        
        var files = new FileStore(locations.FilesDir);
        var avatars = new AvatarStore(Path.Combine(dataDir, "contacts.db"), Path.Combine(locations.FilesDir, "Avatars"));
        avatars.Initialize();
        var chat = new ChatService(identity, messages, contacts, port, bindAddress: bindAddress, relay: relay, files: files, imageOptimizer: new SkiaImageOptimizer(), avatars: avatars);
        chat.Start();
        
        var info = listenAny ? $"Listening on port {chat.ListenPort}. Reachable at: {string.Join(", ", GetLanAddresses())}" : $"Listening on port {chat.ListenPort}";
        return new AppHost(chat, info + relayNote + listenNote, dataDir, locations.FilesDir, networkSettings,
            relayArg ?? "", relayCommandLineOverride, listenCommandLineOverride);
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