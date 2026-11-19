using System.Net;

namespace Cue.Infrastructure.Llm;

/// <summary>Allows only loopback endpoints so no LLM traffic can leave the machine.</summary>
public static class LoopbackGuard
{
    public static void EnsureLoopback(Uri endpoint)
    {
        var host = endpoint.Host.Trim('[', ']');
        var isLoopback = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));

        if (!isLoopback)
        {
            throw new ArgumentException($"LLM endpoint host '{endpoint.Host}' is not loopback.", nameof(endpoint));
        }
    }
}
