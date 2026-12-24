using System.Net;
using LiminalityV2.Network;

var port = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 47200;

await using var relay = new RelayServer(IPAddress.Any, port);
relay.Start();
Console.WriteLine($"Relay listening on port {relay.Port}.");

var stop = new TaskCompletionSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.TrySetResult(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.TrySetResult();
await stop.Task;