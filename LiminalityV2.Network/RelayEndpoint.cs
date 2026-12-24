using System.Diagnostics.CodeAnalysis;

namespace LiminalityV2.Network;

public sealed record RelayEndpoint(string Host, int Port)
{
    public static bool TryParse(string? text, [NotNullWhen(true)] out RelayEndpoint? endpoint)
    {
        endpoint = null;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var index = text.LastIndexOf(':');
        if (index <= 0) return false;

        var host = text[..index].Trim();
        if (host.Length == 0) return false;
        if (!int.TryParse(text[(index + 1)..], out var port) || port is < 1 or > 65535) return false;

        endpoint = new RelayEndpoint(host, port);
        return true;
    }

    public override string ToString() => $"{Host}:{Port}";
}