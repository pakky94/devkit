using System.Net;
using System.Text.Json;

namespace Devkit.Remote;

internal sealed partial class OpenCodeAdapter(HttpClient http) : ISessionComposerProvider
{
    private const int MessagePageSize = 30;
    internal const int ResponseBufferSize = 8 * 1024 * 1024;
    // A single prompt near the request limit can grow slightly when OpenCode wraps it as a message.
    private const int SingleMessageBufferSize = SessionActionEndpoints.MaxPromptRequestBytes + 1024 * 1024;
    internal const string OversizedMessageError = "An OpenCode message exceeds Devkit Remote's transcript size limit.";

    internal async Task<HttpResponseMessage> SendActionAsync(string sessionId, string suffix, HttpMethod method, object? body,
        CancellationToken cancellationToken, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        using var request = new HttpRequestMessage(method, $"/api/session/{Uri.EscapeDataString(sessionId)}/{suffix}");
        if (body is not null) request.Content = JsonContent.Create(body);
        var response = await http.SendAsync(request, completion, cancellationToken);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException("OpenCode action failed.", null, status);
    }

    internal async Task<SessionSnapshot> ReadAsync(string? selectedId, CancellationToken cancellationToken)
    {
        var recentTask = ReadDataAsync<NativeSession[]>("/api/session?limit=30&order=desc&archived=false&parentID=null", cancellationToken);
        var activeTask = ReadDataAsync<Dictionary<string, JsonElement>>("/api/session/active", cancellationToken);
        var selectedTask = selectedId is null ? Task.FromResult<NativeDetails?>(null) : ReadSelectedAsync(selectedId, cancellationToken);
        await Task.WhenAll(recentTask, activeTask, selectedTask);
        var active = await activeTask;
        var recent = (await recentTask).Where(session => IsValidSession(session) && session!.ParentId is null)
            .Select(session => MapSession(session!, active)).ToArray();
        var selected = await selectedTask;
        return new SessionSnapshot(recent, selected is null ? null : new SessionDetails(
            MapSession(selected.Session, active) with { CompletionRules = selected.Session.ParentId is null ? CompletionRules : null },
            selected.Messages, selected.Requests, selected.OlderCursor), selectedId is not null && selected is null,
            selected?.Children ?? [], selected?.ChildrenUnavailable ?? false, selected?.MessagesUnavailable);
    }

    private async Task<NativeDetails?> ReadSelectedAsync(string id, CancellationToken cancellationToken)
    {
        var path = "/api/session/" + Uri.EscapeDataString(id);
        try
        {
            var session = await ReadDataAsync<NativeSession>(path, cancellationToken);
            if (!IsValidSession(session))
                throw new JsonException("OpenCode returned an invalid session.");
            var messages = ReadLatestMessagesAsync(path, cancellationToken);
            var permissions = ReadDataAsync<NativePermission[]>(path + "/permission", cancellationToken);
            var forms = ReadDataAsync<NativeForm[]>(path + "/form", cancellationToken);
            await Task.WhenAll(messages, permissions, forms);
            SessionEntry[] children = [];
            var childrenUnavailable = false;
            try { children = await ReadChildSessionsAsync(id, cancellationToken); }
            catch (Exception error) when (error is HttpRequestException or JsonException or NotSupportedException)
            { childrenUnavailable = true; }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { childrenUnavailable = true; }
            var requests = (await permissions)
                .Select(permission => new InputRequest(permission.Id, "permission", permission.Message ?? permission.Action, permission.Resources))
                .Concat((await forms).Select(MapForm))
                .ToArray();
            var (page, messagesUnavailable) = await messages;
            return new NativeDetails(
                session,
                (page?.Data ?? []).AsEnumerable().Reverse().Select(MapMessage).OfType<ChatMessage>().ToArray(),
                requests,
                page?.Cursor?.Next,
                children,
                childrenUnavailable,
                messagesUnavailable);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    internal async Task<SessionMessagePage?> ReadOlderMessagesAsync(
        string sessionId, string cursor, CancellationToken cancellationToken)
    {
        try
        {
            var path = "/api/session/" + Uri.EscapeDataString(sessionId);
            var page = await ReadMessagePageAsync(path, cursor, cancellationToken);
            return new SessionMessagePage(
                (page.Data ?? []).AsEnumerable().Reverse().Select(MapMessage).OfType<ChatMessage>().ToArray(),
                page.Cursor?.Next);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    internal async Task<WorkspaceSessionPage> ReadWorkspaceSessionsAsync(
        string directory, string? search, string? cursor, CancellationToken cancellationToken)
    {
        var query = cursor is null
            ? $"?limit={MessagePageSize}&order=desc&archived=false&parentID=null&directory={Uri.EscapeDataString(directory)}" +
              (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}")
            : $"?limit={MessagePageSize}&cursor={Uri.EscapeDataString(cursor)}&parentID=null";
        using var response = await http.GetAsync("/api/session" + query, cancellationToken);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<NativeSessionListResponse>(cancellationToken)
            ?? throw new JsonException("OpenCode did not return workspace sessions.");
        var active = await ReadDataAsync<Dictionary<string, JsonElement>>("/api/session/active", cancellationToken);
        return new WorkspaceSessionPage(
            (page.Data ?? []).Where(session => IsValidSession(session) && session!.ParentId is null)
                .Select(session => MapSession(session!, active)).ToArray(),
            page.Cursor?.Next);
    }

    internal async Task<SessionEntry[]> ReadChildSessionsAsync(string parentId, CancellationToken cancellationToken)
    {
        var page = await ReadDataAsync<NativeSession[]>($"/api/session?limit=100&order=desc&archived=false&parentID={Uri.EscapeDataString(parentId)}", cancellationToken);
        if (page.Any(session => !IsValidSession(session)))
            throw new JsonException("OpenCode returned an invalid child session.");
        var active = await ReadDataAsync<Dictionary<string, JsonElement>>("/api/session/active", cancellationToken);
        return page.Where(session => session!.ParentId == parentId).Select(session => MapSession(session!, active)).ToArray();
    }

    internal async Task<(string? Directory, bool IsChild)> ReadSessionScopeAsync(string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            var session = await ReadDataAsync<NativeSession>("/api/session/" + Uri.EscapeDataString(sessionId), cancellationToken);
            if (!IsValidSession(session))
                throw new JsonException("OpenCode returned an invalid session.");
            return (session.Location.Directory, session.ParentId is not null);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound) { return (null, false); }
    }

    internal async Task<SessionEntry> CreateWorkspaceSessionAsync(string directory, CancellationToken cancellationToken, string? id = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/session")
        {
            Content = id is null
                ? JsonContent.Create(new { location = new { directory } })
                : JsonContent.Create(new { id, location = new { directory } })
        };
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<NativeResponse<NativeSession>>(cancellationToken)
            ?? throw new JsonException("OpenCode did not return the created session.");
        if (result.Data is null || string.IsNullOrWhiteSpace(result.Data.Id) ||
            id is not null && (result.Data.Id != id || result.Data.ParentId is not null) ||
            result.Data.Location is null || string.IsNullOrWhiteSpace(result.Data.Location.Directory) ||
            !string.Equals(result.Data.Location.Directory, directory, StringComparison.Ordinal))
            throw new JsonException("OpenCode returned an invalid created session.");
        return new SessionEntry(result.Data.Id, result.Data.Title ?? "Untitled session",
            result.Data.Location.Directory, result.Data.Outcome ?? "idle",
            result.Data.Model is null ? null : new ModelSelection(result.Data.Model.Id, result.Data.Model.ProviderId, result.Data.Model.Variant),
            result.Data.Agent);
    }

    internal async Task<SessionComposerOptions?> ReadComposerOptionsAsync(string sessionId, CancellationToken cancellationToken)
    {
        NativeSession session;
        try
        {
            session = await ReadDataAsync<NativeSession>("/api/session/" + Uri.EscapeDataString(sessionId), cancellationToken);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadComposerOptionsForDirectoryAsync(session.Location.Directory, cancellationToken,
            readDefaultModel: session.Model is null, readDefaultAgent: session.Agent is null);
    }

    internal async Task<SessionComposerOptions> ReadComposerOptionsForDirectoryAsync(
        string directory, CancellationToken cancellationToken, bool readDefaultModel = true, bool readDefaultAgent = true)
    {
        var location = LocationQuery(directory);
        var modelsTask = ReadCatalogAsync<NativeModel>("/api/model" + location, model => model.Enabled, cancellationToken);
        var agentsTask = ReadCatalogAsync<NativeAgent>("/api/agent" + location,
            agent => !agent.Hidden && agent.Mode is "primary" or "all", cancellationToken);
        await Task.WhenAll(modelsTask, agentsTask);

        var defaultModelTask = readDefaultModel
            ? ReadOptionalAsync<NativeResponse<NativeModelRef?>>("/api/model/default" + location, cancellationToken)
            : Task.FromResult<NativeResponse<NativeModelRef?>?>(null);
        var configTask = readDefaultAgent
            ? ReadOptionalAsync<NativeConfigEntry[]>("/api/config" + location, cancellationToken)
            : Task.FromResult<NativeConfigEntry[]?>(null);
        await Task.WhenAll(defaultModelTask, configTask);

        var models = (await modelsTask)
            .Select(model => new ModelOption(
                model.Id,
                model.ModelId,
                model.ProviderId,
                model.Name,
                model.Limit?.Context ?? 0,
                (model.Variants ?? []).Select(variant => variant.Id).ToArray()))
            .ToArray();
        var agents = (await agentsTask)
            .Select(agent => new AgentOption(agent.Id, agent.Name, agent.Mode, agent.Description))
            .ToArray();
        var defaultModel = (await defaultModelTask)?.Data;
        var config = await configTask;
        // OpenCode returns config entries in merge order. The last configured agent wins.
        var configuredAgent = config?.LastOrDefault(entry => entry.Info?.DefaultAgent is not null)?.Info?.DefaultAgent;
        var defaultAgent = config is null ? null :
            agents.FirstOrDefault(agent => agent.Id == configuredAgent) ??
            agents.FirstOrDefault(agent => agent.Id == "build") ??
            agents.FirstOrDefault();
        return new SessionComposerOptions(models, agents,
            defaultModel is null ? null : new ModelSelection(defaultModel.Id, defaultModel.ProviderId, defaultModel.Variant),
            defaultAgent?.Id);
    }

    private async Task<T[]> ReadCatalogAsync<T>(string path, Func<T, bool> selectable, CancellationToken cancellationToken)
    {
        var entries = (await ReadDataAsync<T[]>(path, cancellationToken)).Where(selectable).ToArray();
        // A newly loaded OpenCode location may return empty snapshots while its plugins initialize.
        for (var retry = 0; entries.Length == 0 && retry < 8; retry++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            entries = (await ReadDataAsync<T[]>(path, cancellationToken)).Where(selectable).ToArray();
        }
        return entries;
    }

    private async Task<T?> ReadOptionalAsync<T>(string path, CancellationToken cancellationToken) where T : class
    {
        try
        {
            using var response = await http.GetAsync(path, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or NotSupportedException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    internal async Task<SessionContextUsage?> ReadContextUsageAsync(string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            var usage = await ReadDataAsync<NativeContextUsage>(
                $"/api/experimental/session/{Uri.EscapeDataString(sessionId)}/context/usage", cancellationToken);
            return new SessionContextUsage(
                usage.Window?.Measured ?? 0,
                usage.Window?.Limit ?? 0,
                usage.Cache?.Last?.Input ?? 0,
                usage.Cache?.Last?.CacheRead ?? 0,
                usage.Cache?.Last?.CacheWrite ?? 0);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private async Task<(NativeMessagesResponse? Page, string? Error)> ReadLatestMessagesAsync(
        string path, CancellationToken cancellationToken)
    {
        try { return (await ReadMessagePageAsync(path, null, cancellationToken), null); }
        catch (MessagePageTooLargeException) { return (null, OversizedMessageError); }
    }

    private async Task<NativeMessagesResponse> ReadMessagePageAsync(
        string path, string? cursor, CancellationToken cancellationToken)
    {
        // ResponseHeadersRead bypasses HttpClient's body limit and timeout, so enforce both explicitly.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(http.Timeout);
        var token = deadline.Token;
        var pageStart = cursor is null ? "&order=desc" : $"&cursor={Uri.EscapeDataString(cursor)}";
        for (var limit = MessagePageSize; ; limit /= 2)
        {
            using var response = await http.GetAsync($"{path}/message?limit={limit}{pageStart}", HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            var maxBytes = limit == 1 ? SingleMessageBufferSize : ResponseBufferSize;
            try
            {
                await response.Content.LoadIntoBufferAsync(maxBytes, token);
            }
            catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
            {
                if (limit == 1) throw new MessagePageTooLargeException(error);
                // V2 cursors identify a boundary and direction independently of the requested limit.
                continue;
            }
            return await response.Content.ReadFromJsonAsync<NativeMessagesResponse>(token)
                ?? throw new JsonException("OpenCode did not return session messages.");
        }
    }

    internal sealed class MessagePageTooLargeException(HttpRequestException innerException)
        : HttpRequestException(OversizedMessageError, innerException);

    private async Task<T> ReadDataAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<NativeResponse<T>>(cancellationToken);
        return result is { Data: not null } ? result.Data : throw new JsonException("OpenCode did not return session data.");
    }

    private static SessionEntry MapSession(NativeSession session, Dictionary<string, JsonElement> active) =>
        new(session.Id, session.Title ?? "Untitled session", session.Location.Directory,
            active.ContainsKey(session.Id) ? "running" : session.Outcome ?? "idle",
            session.Model is null ? null : new ModelSelection(session.Model.Id, session.Model.ProviderId, session.Model.Variant),
            session.Agent, session.ParentId);

    private static bool IsValidSession(NativeSession? session) =>
        session is { } && !string.IsNullOrWhiteSpace(session.Id) &&
        session.Location is { } location && !string.IsNullOrWhiteSpace(location.Directory);

    private static ChatMessage? MapMessage(NativeMessage message) => message.Type switch
    {
        "user" => new(
            message.Id,
            "user",
            message.Text ?? string.Join("\n\n", (message.Content ?? []).Where(part => part.Type == "text").Select(part => part.Text)),
            Images: (message.Files ?? [])
                .Where(file => file.Mime?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true &&
                    !string.IsNullOrWhiteSpace(file.Data))
                .Select(file => new ChatImage(file.Name ?? "Image", file.Mime!, $"data:{file.Mime};base64,{file.Data}"))
                .ToArray()),
        "assistant" when message.Content is not null => new(
            message.Id,
            "assistant",
            string.Join("\n\n", message.Content.Where(part => part.Type == "text").Select(part => part.Text)),
            message.Content.Where(part => part.Type == "tool" && part.State is not null)
                .Select(part => MapTool(part))
                .ToArray(),
            Usage: message.Tokens is null ? null : new TokenUsage(
                message.Tokens.Input,
                message.Tokens.Output,
                message.Tokens.Reasoning,
                message.Tokens.Cache.Read,
                message.Tokens.Cache.Write)),
        "compaction" when !string.IsNullOrWhiteSpace(message.Summary) =>
            new(message.Id, "assistant", message.Summary!, Kind: "compaction"),
        _ => null
    };

    private static ToolInvocation MapTool(NativePart part)
    {
        var state = part.State!;
        var output = string.Join("\n", (state.Content ?? [])
            .Select(content => content.Type == "text" ? content.Text : content.Type == "file" ? "[file output]" : null)
            .Where(text => !string.IsNullOrWhiteSpace(text)));
        if (string.IsNullOrWhiteSpace(output) && state.Error is { } error &&
            error.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            output = error.GetRawText();
        return new ToolInvocation(
            SafeText(part.Id, 200) ?? SafeText(part.Name, 200) ?? "tool",
            SafeText(part.Name, 200) ?? "Tool",
            SafeText(state.Status, 40) ?? "unknown",
            SafeText(state.Input?.GetRawText(), 20_000) ?? "{}",
            SafeText(output, 20_000) ?? "");
    }

    private static InputRequest MapForm(NativeForm form) =>
        new(form.Id, "question", SafeText(form.Title, 2000) ?? "Question", [], MapFields(form.Fields, IsQuestionTool(form.Metadata)));

    private static bool IsQuestionTool(JsonElement? metadata) =>
        metadata is { ValueKind: JsonValueKind.Object } value &&
        value.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "question";

    private static QuestionField[] MapFields(NativeFormField[]? fields, bool questionTool) =>
        (fields ?? []).Take(64).Select(field =>
        {
            var type = SafeText(field.Type, 40) ?? "unknown";
            return new QuestionField(
                SafeText(field.Key, 128) ?? "",
                type,
                SafeText(field.Title, 2000),
                SafeText(field.Description, 4000),
                questionTool ? true : field.Required,
                type == "multiselect",
                field.Custom,
                field.Hidden ?? false,
                HasCondition(field.When),
                (field.Options ?? []).Take(100)
                    .Select(option => new QuestionOption(
                        SafeText(option.Value, 500) ?? "",
                        SafeText(option.Label, 1000) ?? "",
                        SafeText(option.Description, 2000)))
                    .ToArray());
        }).ToArray();

    private static string? SafeText(string? value, int maxLength) =>
        value is null ? null : value.Length <= maxLength ? value : value[..maxLength];

    private static bool HasCondition(JsonElement? value) =>
        value is { } element && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) &&
        (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > 0);

    private sealed record NativeResponse<T>(T Data);
    private sealed record NativeMessagesResponse(NativeMessage[]? Data, NativeMessageCursor? Cursor);
    private sealed record NativeSessionListResponse(NativeSession[]? Data, NativeSessionCursor? Cursor);
    private sealed record NativeMessageCursor(string? Previous, string? Next);
    private sealed record NativeSessionCursor(string? Previous, string? Next);
    private sealed record NativeLocation(string Directory);
    private sealed record NativeSession(string Id, string? Title, NativeLocation Location, string? Outcome, NativeModelRef? Model, string? Agent, string? ParentId);
    private sealed record NativeMessage(string Id, string Type, string? Text, NativePart[]? Content, string? Summary, NativeTokenUsage? Tokens, NativeFile[]? Files);
    private sealed record NativeFile(string? Data, string? Mime, string? Name);
    private sealed record NativeTokenUsage(long Input, long Output, long Reasoning, NativeCacheTokens Cache);
    private sealed record NativeCacheTokens(long Read, long Write);
    private sealed record NativeModelRef(string Id, string ProviderId, string? Variant);
    private sealed record NativeModel(string Id, string ModelId, string ProviderId, string Name, bool Enabled, NativeModelLimit? Limit, NativeModelVariant[]? Variants);
    private sealed record NativeModelLimit(long Context);
    private sealed record NativeModelVariant(string Id);
    private sealed record NativeAgent(string Id, string Name, string Mode, string? Description, bool Hidden);
    private sealed record NativeConfigEntry(NativeConfigInfo? Info);
    private sealed record NativeConfigInfo(
        [property: System.Text.Json.Serialization.JsonPropertyName("default_agent")] string? DefaultAgent);
    private sealed record NativeContextUsage(NativeContextWindow? Window, NativeContextCache? Cache);
    private sealed record NativeContextWindow(long Measured, long Limit);
    private sealed record NativeContextCache(NativeContextCacheTokens? Last);
    private sealed record NativeContextCacheTokens(long Input, long CacheRead, long CacheWrite);
    private sealed record NativePart(string Type, string? Text, string? Id, string? Name, NativeToolState? State, string? Mime, string? Url);
    private sealed record NativeToolState(string? Status, JsonElement? Input, NativeToolContent[]? Content, JsonElement? Error);
    private sealed record NativeToolContent(string Type, string? Text);
    private sealed record NativePermission(string Id, string Action, string[] Resources, string? Message);
    private sealed record NativeForm(string Id, string Title, NativeFormField[]? Fields, JsonElement? Metadata);
    private sealed record NativeFormField(string Key, string Type, string? Title, string? Description, bool? Required, bool? Custom, NativeFormOption[]? Options, bool? Hidden, JsonElement? When);
    private sealed record NativeFormOption(string Value, string Label, string? Description);
    private sealed record NativeDetails(NativeSession Session, ChatMessage[] Messages, InputRequest[] Requests, string? OlderCursor, SessionEntry[] Children, bool ChildrenUnavailable, string? MessagesUnavailable);
}

internal sealed record SessionEntry(
    string Id,
    string Title,
    string Directory,
    string Status,
    ModelSelection? Model = null,
    string? Agent = null,
    string? ParentId = null,
    IReadOnlyList<ComposerCompletionRule>? CompletionRules = null);
internal sealed record ToolInvocation(string Id, string Name, string Status, string Input, string Output);
internal sealed record ChatMessage(string Id, string Role, string Text, ToolInvocation[]? Tools = null, string? Kind = null, TokenUsage? Usage = null, ChatImage[]? Images = null);
internal sealed record ChatImage(string Name, string Mime, string Url);
internal sealed record TokenUsage(long Input, long Output, long Reasoning, long CacheRead, long CacheWrite);
internal sealed record ModelSelection(string Id, string ProviderId, string? Variant = null);
internal sealed record ModelOption(string Id, string ModelId, string ProviderId, string Name, long ContextLimit, string[] Variants);
internal sealed record AgentOption(string Id, string Name, string Mode, string? Description);
internal sealed record SessionComposerOptions(ModelOption[] Models, AgentOption[] Agents, ModelSelection? DefaultModel, string? DefaultAgent,
    IReadOnlyList<ComposerCompletionRule>? CompletionRules = null);
internal sealed record SessionContextUsage(long Measured, long Limit, long CacheInput, long CacheRead, long CacheWrite);
internal sealed record InputRequest(string Id, string Kind, string Title, string[] Resources, QuestionField[]? Fields = null);
internal sealed record QuestionField(string Key, string Type, string? Title, string? Description, bool? Required, bool Multiple, bool? Custom, bool Hidden, bool When, QuestionOption[] Options);
internal sealed record QuestionOption(string Value, string Label, string? Description);
internal sealed record SessionDetails(SessionEntry Session, ChatMessage[] Messages, InputRequest[] Requests, string? OlderCursor);
internal sealed record SessionMessagePage(ChatMessage[] Messages, string? OlderCursor);
internal sealed record WorkspaceSessionPage(SessionEntry[] Sessions, string? NextCursor);
internal sealed record SessionSnapshot(SessionEntry[] Sessions, SessionDetails? Selected, bool SelectionUnavailable, SessionEntry[] Children, bool ChildrenUnavailable, string? MessagesUnavailable = null);
