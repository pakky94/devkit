using System.Text;
using System.Text.Json;
using Jint;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static ManagedAssets;
using static ProjectFiles;

internal static class CodeModeMcp
{
    internal const int DefaultTimeoutSeconds = 300;
    internal const int MaximumTimeoutSeconds = 3600;
    // Keep an independent statement ceiling, but leave enough headroom for the
    // wall-clock timeout to be the limiting guard for deliberately busy scripts.
    private const int MaximumStatements = 200_000_000;
    private const int MaximumRecursionDepth = 100;
    private const long MaximumMemoryBytes = 64 * 1024 * 1024;
    private const int MaximumCodeCharacters = 1_000_000;
    private const int MaximumToolCalls = 100;
    private const int MaximumJsonBytes = 4 * 1024 * 1024;
    private const int MaximumConsoleLogCharacters = 32_768;
    private const int MaximumConsoleLogEntryCharacters = 8_192;
    private const string ManifestPath = ".devkit/codemode-mcp.json";
    private static readonly string[] ProjectConfigPaths =
        [".opencode/opencode.jsonc", ".opencode/opencode.json", "opencode.jsonc", "opencode.json"];
    private static readonly string[] ServerPath = ["mcp", "servers", "codemode"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static void PlanRegistration(string root, List<Change> plan, bool enabled)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (!enabled)
        {
            if (manifest is null)
                return;
            foreach (var target in manifest.Assets.Keys.ToArray())
            {
                var disabledConfig = FileTarget(root, target);
                var original = File.Exists(disabledConfig) ? FileText.Read(disabledConfig) : null;
                var stagedIndex = plan.FindIndex(change => change.File == disabledConfig);
                var source = stagedIndex >= 0 ? plan[stagedIndex].Content! : original?.Text ?? "{}\n";
                var entry = OpenCodeJson.Find(source, ServerPath);
                if (entry is null || EntryFingerprint(entry) != manifest.Assets[target])
                    throw new IOException($"The managed code-mode entry in {target} is missing, unmanaged, or has local edits.");
                var change = new Change(disabledConfig, OpenCodeJson.Remove(source, ServerPath), original);
                if (stagedIndex < 0)
                    plan.Add(change);
                else
                    plan[stagedIndex] = change;
            }
            plan.Add(new Change(manifestFile, null, manifestText));
            return;
        }

        var managedConfigs = manifest is null
            ? []
            : ProjectConfigPaths.Where(path => manifest.Assets.ContainsKey(path)).ToArray();
        if (managedConfigs.Length > 1)
            throw new IOException($"Invalid code-mode MCP targets in {ManifestPath}.");
        var targetPath = managedConfigs.SingleOrDefault() ?? ProjectConfigPaths.FirstOrDefault(path => File.Exists(FileTarget(root, path)))
            ?? ProjectConfigPaths[0];
        var config = FileTarget(root, targetPath);
        var originalConfig = File.Exists(config) ? FileText.Read(config) : null;
        var staged = plan.FindIndex(change => change.File == config);
        var sourceText = staged >= 0 ? plan[staged].Content! : originalConfig?.Text ?? "{\n  \"$schema\": \"https://opencode.ai/config.json\"\n}\n";
        var existingEntry = OpenCodeJson.Find(sourceText, ServerPath);
        string[] command = ["devkit", "mcp", "serve", "codemode"];
        var value = JsonSerializer.Serialize(new { type = "local", command, codemode = false });
        var fingerprint = EntryFingerprint(value);
        if (existingEntry is not null &&
            (manifest is null || !manifest.Assets.TryGetValue(targetPath, out var saved) || EntryFingerprint(existingEntry) != saved))
            throw new IOException($"The code-mode entry in {targetPath} is unmanaged or has local edits.");
        if (existingEntry is null || EntryFingerprint(existingEntry) != fingerprint)
        {
            var change = new Change(config,
                OpenCodeJson.Set(sourceText, ServerPath, value, originalConfig?.Newline ?? "\n"), originalConfig);
            if (staged < 0)
                plan.Add(change);
            else
                plan[staged] = change;
        }

        manifest ??= new Manifest(1, []);
        manifest.Assets.Clear();
        manifest.Assets[targetPath] = fingerprint;
        var manifestChange = ManifestChange(manifestFile, manifest, manifestText);
        var stagedManifest = plan.FindIndex(change => change.File == manifestFile);
        if (stagedManifest < 0 && manifestText?.Text != manifestChange.Content)
            plan.Add(manifestChange);
        else if (stagedManifest >= 0 && plan[stagedManifest].Content != manifestChange.Content)
            plan[stagedManifest] = manifestChange;
    }

    private static string EntryFingerprint(string entry)
    {
        using var document = JsonDocument.Parse(entry, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        return Fingerprint(JsonSerializer.Serialize(document.RootElement));
    }

    internal static async Task<int> ServeAsync()
    {
        var root = RequireGitRoot();
        await using var gateway = await McpGateway.ConnectAsync(root, CancellationToken.None);
        var tools = new CodeModeTools(gateway);
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "Devkit Code Mode", Version = "0.1" },
            ServerInstructions = "Use this server's execute tool (codemode_execute in OpenCode) to compose synchronous " +
                "JavaScript calls. Use tools.list({server, query}) " +
                "for compact discovery, tools.list({includeSchema: true}) for full schemas, and " +
                "tools.<server>.<shortToolName>(args) for server-scoped calls. " +
                "console.log(...) entries are returned with the script result. " +
                "Only project-configured code-mode servers are available. Tool side effects and permissions are unchanged. " +
                "Top-level await is not supported. JavaScript has no direct filesystem, network, process, or CLR APIs.",
            ToolCollection = new()
        };
        options.ToolCollection.Add(McpServerTool.Create(tools.Execute));
        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        await server.RunAsync();
        return 0;
    }

    internal sealed class CodeModeTools(McpGateway gateway)
    {
        [McpServerTool(Name = "execute")]
        [System.ComponentModel.Description(
            "Run synchronous JavaScript that can discover MCP tools with tools.list({server, query, includeSchema}), " +
            "call tools with tools.<server>.<shortToolName>(args) or tools.call(server, tool, args), and emit " +
            "debug messages with console.log(...). Returns the script result and captured logs. " +
            "Optional timeoutSeconds defaults to 300 and must be from 1 through 3600.")]
        public async Task<object> Execute(string code, int timeoutSeconds = DefaultTimeoutSeconds,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new McpException("JavaScript code is required.");
            if (code.Length > MaximumCodeCharacters)
                throw new McpException($"JavaScript code must not exceed {MaximumCodeCharacters} characters.");
            if (timeoutSeconds is < 1 or > MaximumTimeoutSeconds)
                throw new McpException($"timeoutSeconds must be between 1 and {MaximumTimeoutSeconds}.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var toolCalls = 0;
            var logs = new List<string>();
            var loggedCharacters = 0;
            var logsTruncated = false;

            string ListTools(string options)
            {
                timeout.Token.ThrowIfCancellationRequested();
                return gateway.ListToolsJson(options);
            }

            string CallTool(string server, string tool, string arguments)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (Interlocked.Increment(ref toolCalls) > MaximumToolCalls)
                    throw new McpException($"Code-mode scripts may call at most {MaximumToolCalls} MCP tools.");
                if (Encoding.UTF8.GetByteCount(arguments) > MaximumJsonBytes)
                    throw new McpException($"MCP tool arguments must not exceed {MaximumJsonBytes} UTF-8 bytes.");
                return InvokeToolCall(
                    () => gateway.CallToolJsonAsync(server, tool, arguments, timeout.Token).GetAwaiter().GetResult(),
                    server, tool);
            }

            void Log(string message)
            {
                if (logsTruncated)
                    return;
                var remaining = MaximumConsoleLogCharacters - loggedCharacters;
                if (remaining <= 0)
                {
                    logsTruncated = true;
                    return;
                }

                var maximumEntry = Math.Min(MaximumConsoleLogEntryCharacters, remaining);
                if (message.Length > maximumEntry)
                {
                    message = message[..Math.Max(0, maximumEntry - 14)] + "… [truncated]";
                    logsTruncated = true;
                }
                logs.Add(message);
                loggedCharacters += message.Length;
                if (loggedCharacters >= MaximumConsoleLogCharacters)
                    logsTruncated = true;
            }

            try
            {
                var engine = new Engine(options => options
                    .TimeoutInterval(TimeSpan.FromSeconds(timeoutSeconds))
                    .CancellationToken(timeout.Token)
                    .LimitRecursion(MaximumRecursionDepth)
                    .MaxStatements(MaximumStatements)
                    .LimitMemory(MaximumMemoryBytes));
                engine.SetValue("__devkitListTools", (Func<string, string>)ListTools);
                engine.SetValue("__devkitCallTool", (Func<string, string, string, string>)CallTool);
                engine.SetValue("__devkitLog", (Action<string>)Log);
                engine.Execute("""
                    const tools = {
                      list: (options = {}) => JSON.parse(__devkitListTools(JSON.stringify(options))),
                      call: (server, name, args = {}) =>
                        JSON.parse(__devkitCallTool(server, name, JSON.stringify(args)))
                    };
                    for (const tool of JSON.parse(__devkitListTools("{}"))) {
                      const prefix = tool.server + "_";
                      const shortName = tool.name.startsWith(prefix)
                        ? tool.name.slice(prefix.length)
                        : tool.name;
                      (tools[tool.server] ??= {})[shortName] = (args = {}) =>
                        JSON.parse(__devkitCallTool(tool.server, tool.name, JSON.stringify(args)));
                    }
                    for (const server of Object.keys(tools)) {
                      if (server !== "list" && server !== "call")
                        Object.freeze(tools[server]);
                    }
                    Object.freeze(tools);
                    const console = Object.freeze({
                      log: (...values) => __devkitLog(values.map(value => {
                        if (typeof value === "string") return value;
                        try {
                          const json = JSON.stringify(value);
                          return json === undefined ? String(value) : json;
                        } catch {
                          return String(value);
                        }
                      }).join(" "))
                    });
                    """);
                var json = engine.Evaluate($"JSON.stringify((function(){{\n{code}\n}})())");
                if (json.IsString() && Encoding.UTF8.GetByteCount(json.AsString()) > MaximumJsonBytes)
                    throw new McpException($"Code-mode result must not exceed {MaximumJsonBytes} UTF-8 bytes.");
                JsonElement? output = null;
                if (json.IsString())
                {
                    using var document = JsonDocument.Parse(json.AsString());
                    output = document.RootElement.Clone();
                }
                return new { result = output, logs, logsTruncated };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new McpException($"Code-mode execution exceeded its {timeoutSeconds}-second timeout.");
            }
            catch (TimeoutException)
            {
                // Tool-originated timeouts are wrapped by InvokeToolCall before
                // crossing the Jint host-function boundary, so this is Jint's
                // own wall-clock guard.
                throw new McpException($"Code-mode execution exceeded its {timeoutSeconds}-second timeout.");
            }
            catch (Exception error) when (error is not McpException and not OperationCanceledException)
            {
                if (timeout.IsCancellationRequested)
                    throw new McpException($"Code-mode execution exceeded its {timeoutSeconds}-second timeout.");
                throw new McpException($"Code-mode execution failed: {error.Message}");
            }
        }

        internal static string InvokeToolCall(Func<string> invoke, string server, string tool)
        {
            try { return invoke(); }
            catch (TimeoutException error)
            {
                // A tool's deadline is not the script's wall-clock deadline.
                // Mark it before it crosses the Jint host-function boundary.
                throw new McpException($"MCP tool '{server}:{tool}' timed out: {error.Message}");
            }
        }
    }

    internal sealed class McpGateway : IAsyncDisposable
    {
        private readonly Dictionary<string, ConnectedServer> servers;

        private McpGateway(Dictionary<string, ConnectedServer> servers) => this.servers = servers;

        internal static async Task<McpGateway> ConnectAsync(string root, CancellationToken cancellationToken)
        {
            var allowed = ProjectSetup.CodeModeServers(root);
            if (allowed.Length == 0)
                throw new IOException("No MCP servers are enabled for code-mode. Configure one with devkit init.");

            var servers = new Dictionary<string, ConnectedServer>(StringComparer.Ordinal);
            try
            {
                foreach (var name in allowed)
                {
                    if (name is not (McpIntegrations.Name or McpIntegrations.JiraName))
                        throw new IOException($"Unsupported code-mode MCP server: {name}");
                    var assembly = typeof(CodeModeMcp).Assembly.Location;
                    var transport = new StdioClientTransport(new StdioClientTransportOptions
                    {
                        Name = $"Devkit {name}",
                        Command = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
                        Arguments = [assembly, "mcp", "serve", name],
                        WorkingDirectory = root,
                        InheritEnvironmentVariables = true
                    });
                    var client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
                    try
                    {
                        var listed = await client.ListToolsAsync(cancellationToken: cancellationToken);
                        servers.Add(name, new ConnectedServer(client, listed.ToDictionary(
                            tool => tool.Name, StringComparer.Ordinal)));
                    }
                    catch
                    {
                        await client.DisposeAsync();
                        throw;
                    }
                }
                return new McpGateway(servers);
            }
            catch
            {
                foreach (var server in servers.Values)
                    await server.Client.DisposeAsync();
                throw;
            }
        }

        internal string ListToolsJson(string optionsJson)
        {
            using var optionsDocument = JsonDocument.Parse(optionsJson);
            if (optionsDocument.RootElement.ValueKind != JsonValueKind.Object)
                throw new McpException("Tool discovery options must be a JSON object.");

            var options = optionsDocument.RootElement;
            var serverFilter = options.TryGetProperty("server", out var serverValue) &&
                serverValue.ValueKind == JsonValueKind.String ? serverValue.GetString() : null;
            var query = options.TryGetProperty("query", out var queryValue) &&
                queryValue.ValueKind == JsonValueKind.String ? queryValue.GetString() : null;
            var includeSchema = options.TryGetProperty("includeSchema", out var schemaValue) &&
                schemaValue.ValueKind == JsonValueKind.True;
            var limit = options.TryGetProperty("limit", out var limitValue) &&
                limitValue.TryGetInt32(out var requestedLimit) ? requestedLimit : 100;
            if (limit is < 1 or > 500)
                throw new McpException("Tool discovery limit must be between 1 and 500.");

            var result = new List<object>();
            foreach (var (serverName, server) in servers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (serverFilter is not null && !string.Equals(serverName, serverFilter, StringComparison.Ordinal))
                    continue;
                foreach (var tool in server.Tools.Values.OrderBy(tool => tool.Name, StringComparer.Ordinal))
                {
                    if (query is not null &&
                        !tool.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                        !tool.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
                        continue;
                    result.Add(includeSchema
                        ? (object)new
                        {
                            server = serverName,
                            name = tool.Name,
                            description = tool.Description,
                            inputSchema = tool.ProtocolTool.InputSchema
                        }
                        : new
                        {
                            server = serverName,
                            name = tool.Name,
                            description = tool.Description
                        });
                    if (result.Count >= limit)
                        break;
                }
                if (result.Count >= limit)
                    break;
            }
            var json = JsonSerializer.Serialize(result, JsonOptions);
            if (Encoding.UTF8.GetByteCount(json) > MaximumJsonBytes)
                throw new McpException($"MCP tool discovery exceeds the {MaximumJsonBytes}-byte code-mode limit.");
            return json;
        }

        internal async Task<string> CallToolJsonAsync(string serverName, string toolName, string argumentsJson,
            CancellationToken cancellationToken)
        {
            if (!servers.TryGetValue(serverName, out var server) || !server.Tools.ContainsKey(toolName))
                throw new McpException($"Tool '{serverName}:{toolName}' is not enabled for code-mode.");

            using var document = JsonDocument.Parse(argumentsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new McpException("Tool arguments must be a JSON object.");
            var arguments = document.RootElement.EnumerateObject()
                .ToDictionary(property => property.Name, property => ToValue(property.Value), StringComparer.Ordinal);
            var result = await server.Client.CallToolAsync(toolName, arguments, cancellationToken: cancellationToken);
            var json = JsonSerializer.Serialize(result, JsonOptions);
            if (Encoding.UTF8.GetByteCount(json) > MaximumJsonBytes)
                throw new McpException($"MCP tool result exceeds the {MaximumJsonBytes}-byte code-mode limit.");
            return json;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var server in servers.Values)
                await server.Client.DisposeAsync();
        }

        private static object? ToValue(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject().ToDictionary(
                property => property.Name, property => ToValue(property.Value), StringComparer.Ordinal),
            JsonValueKind.Array => value.EnumerateArray().Select(ToValue).ToArray(),
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number when value.TryGetInt64(out var integer) => integer,
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => throw new McpException("Unsupported JSON tool argument.")
        };

        private sealed record ConnectedServer(McpClient Client, Dictionary<string, McpClientTool> Tools);
    }

    private sealed record Manifest(int Schema, Dictionary<string, string> Assets) : IManifest;
}
