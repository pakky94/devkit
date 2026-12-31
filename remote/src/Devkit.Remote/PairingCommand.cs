using System.Net.Http.Json;

namespace Devkit.Remote;

internal static class PairingCommand
{
    internal static async Task<int> IssueCodeAsync()
    {
        var port = Environment.GetEnvironmentVariable("DEVKIT_REMOTE_PORT");
        var address = string.IsNullOrWhiteSpace(port) ? "http://127.0.0.1:5074" : $"http://127.0.0.1:{port}";
        using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/remote/v1/pairing-codes");
            request.Headers.TryAddWithoutValidation("Origin", address);
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Devkit Remote pair: host returned HTTP {(int)response.StatusCode}.");
                return 1;
            }

            var pairing = await response.Content.ReadFromJsonAsync<PairingResponse>();
            if (pairing is null || string.IsNullOrWhiteSpace(pairing.Code) ||
                string.IsNullOrWhiteSpace(pairing.HostFingerprint))
            {
                Console.Error.WriteLine("Devkit Remote is not configured for TLS pairing.");
                return 1;
            }

            Console.WriteLine($"Pairing code (single use; expires {pairing.ExpiresAt:O}):");
            Console.WriteLine(pairing.Code);
            Console.WriteLine($"Host certificate SHA-256: {pairing.HostFingerprint}");
            return 0;
        }
        catch (HttpRequestException)
        {
            Console.Error.WriteLine("Could not reach Devkit Remote on the local host.");
            return 1;
        }
        catch (TaskCanceledException)
        {
            Console.Error.WriteLine("Request to Devkit Remote timed out.");
            return 1;
        }
    }

    private sealed record PairingResponse(string Code, DateTimeOffset ExpiresAt, string? HostFingerprint);
}
