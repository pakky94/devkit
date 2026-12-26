using System.Text.Json;

namespace Devkit.Cli.Tests;

public sealed class JiraMcpTests
{
    [Fact]
    public async Task BundledServerExposesReadToolsAndRejectsAnUnapprovedConnection()
    {
        using var workspace = new CliWorkspace();
        using var process = workspace.Start(workspace.Root, "mcp", "serve", "jira");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var initialization = await CallAsync(1, "initialize", new
            {
                protocolVersion = "2025-11-25",
                capabilities = new { },
                clientInfo = new { name = "devkit-test", version = "1" }
            });
            Assert.Equal(1, initialization.RootElement.GetProperty("id").GetInt32());
            await SendAsync(new { jsonrpc = "2.0", method = "notifications/initialized" });

            using var list = await CallAsync(2, "tools/list", new { });
            var tools = list.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
            Assert.Equal(["get_issue", "list_comments", "list_connections", "open_setup", "search_issues"],
                tools.Select(tool => tool.GetProperty("name").GetString()!).Order(StringComparer.Ordinal).ToArray());
            var setup = tools.Single(tool => tool.GetProperty("name").GetString() == "open_setup");
            var setupProperties = setup.GetProperty("inputSchema").GetProperty("properties");
            Assert.Equal(["approveCheckout", "baseUrl", "name"],
                setupProperties.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray());

            using var read = await CallAsync(3, "tools/call", new
            {
                name = "get_issue",
                arguments = new { key = "OPS-42", connection = "client-a" }
            });
            var result = read.RootElement.GetProperty("result");
            Assert.True(result.GetProperty("isError").GetBoolean());
            Assert.Contains("No Jira connections are approved", result.GetProperty("content")[0].GetProperty("text").GetString());
        }
        finally
        {
            process.StandardInput.Close();
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await process.WaitForExitAsync(shutdown.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            }
        }

        async Task<JsonDocument> CallAsync(int id, string method, object parameters)
        {
            await SendAsync(new { jsonrpc = "2.0", id, method, @params = parameters });
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            Assert.NotNull(line);
            return JsonDocument.Parse(line);
        }

        async Task SendAsync(object message)
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
        }
    }
}
