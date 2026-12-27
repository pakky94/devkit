using System.Net;
using System.Text.Json;

namespace Devkit.Remote;

internal sealed class OpenCodeAdapter(HttpClient http)
{
    private const int MessagePageSize = 30;

    internal async Task<HttpResponseMessage> SendActionAsync(string sessionId, string suffix, HttpMethod method, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, $"/api/session/{Uri.EscapeDataString(sessionId)}/{suffix}");
        if (body is not null) request.Content = JsonContent.Create(body);
        var response = await http.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException("OpenCode action failed.", null, status);
    }

    internal async Task<SessionSnapshot> ReadAsync(string? selectedId, CancellationToken cancellationToken)
    {
        var recentTask = ReadDataAsync<NativeSession[]>("/api/session?limit=30&order=desc&archived=false", cancellationToken);
        var activeTask = ReadDataAsync<Dictionary<string, JsonElement>>("/api/session/active", cancellationToken);
        var selectedTask = selectedId is null ? Task.FromResult<NativeDetails?>(null) : ReadSelectedAsync(selectedId, cancellationToken);
        await Task.WhenAll(recentTask, activeTask, selectedTask);
        var active = await activeTask;
        var recent = (await recentTask).Select(session => MapSession(session, active)).ToArray();
        var selected = await selectedTask;
        return new SessionSnapshot(recent, selected is null ? null : new SessionDetails(
            MapSession(selected.Session, active), selected.Messages, selected.Requests, selected.OlderCursor), selectedId is not null && selected is null);
    }

    private async Task<NativeDetails?> ReadSelectedAsync(string id, CancellationToken cancellationToken)
    {
        var path = "/api/session/" + Uri.EscapeDataString(id);
        try
        {
            var session = await ReadDataAsync<NativeSession>(path, cancellationToken);
            var messages = ReadMessagePageAsync(path, null, cancellationToken);
            var permissions = ReadDataAsync<NativePermission[]>(path + "/permission", cancellationToken);
            var forms = ReadDataAsync<NativeForm[]>(path + "/form", cancellationToken);
            await Task.WhenAll(messages, permissions, forms);
            var requests = (await permissions)
                .Select(permission => new InputRequest(permission.Id, "permission", permission.Message ?? permission.Action, permission.Resources))
                .Concat((await forms).Select(MapForm))
                .ToArray();
            var page = await messages;
            return new NativeDetails(
                session,
                (page.Data ?? []).AsEnumerable().Reverse().Select(MapMessage).OfType<ChatMessage>().ToArray(),
                requests,
                page.Cursor?.Next);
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

    private async Task<NativeMessagesResponse> ReadMessagePageAsync(
        string path, string? cursor, CancellationToken cancellationToken)
    {
        var query = cursor is null
            ? $"?limit={MessagePageSize}&order=desc"
            : $"?limit={MessagePageSize}&cursor={Uri.EscapeDataString(cursor)}";
        using var response = await http.GetAsync(path + "/message" + query, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NativeMessagesResponse>(cancellationToken)
            ?? throw new JsonException("OpenCode did not return session messages.");
    }

    private async Task<T> ReadDataAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(path, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<NativeResponse<T>>(cancellationToken);
        return result is { Data: not null } ? result.Data : throw new JsonException("OpenCode did not return session data.");
    }

    private static SessionEntry MapSession(NativeSession session, Dictionary<string, JsonElement> active) =>
        new(session.Id, session.Title ?? "Untitled session", session.Location.Directory,
            active.ContainsKey(session.Id) ? "running" : session.Outcome ?? "idle");

    private static ChatMessage? MapMessage(NativeMessage message) => message.Type switch
    {
        "user" when message.Text is not null => new(message.Id, "user", message.Text),
        "assistant" when message.Content is not null => new(
            message.Id,
            "assistant",
            string.Join("\n\n", message.Content.Where(part => part.Type == "text").Select(part => part.Text)),
            message.Content.Where(part => part.Type == "tool" && part.State is not null)
                .Select(part => MapTool(part))
                .ToArray()),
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
        new(form.Id, "question", SafeText(form.Title, 2000) ?? "Question", [], MapFields(form.Fields));

    private static QuestionField[] MapFields(NativeFormField[]? fields) =>
        (fields ?? []).Take(64).Select(field =>
        {
            var type = SafeText(field.Type, 40) ?? "unknown";
            return new QuestionField(
                SafeText(field.Key, 128) ?? "",
                type,
                SafeText(field.Title, 2000),
                SafeText(field.Description, 4000),
                field.Required,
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
    private sealed record NativeMessageCursor(string? Previous, string? Next);
    private sealed record NativeLocation(string Directory);
    private sealed record NativeSession(string Id, string? Title, NativeLocation Location, string? Outcome);
    private sealed record NativeMessage(string Id, string Type, string? Text, NativePart[]? Content, string? Summary);
    private sealed record NativePart(string Type, string? Text, string? Id, string? Name, NativeToolState? State);
    private sealed record NativeToolState(string? Status, JsonElement? Input, NativeToolContent[]? Content, JsonElement? Error);
    private sealed record NativeToolContent(string Type, string? Text);
    private sealed record NativePermission(string Id, string Action, string[] Resources, string? Message);
    private sealed record NativeForm(string Id, string Title, NativeFormField[]? Fields);
    private sealed record NativeFormField(string Key, string Type, string? Title, string? Description, bool? Required, bool? Custom, NativeFormOption[]? Options, bool? Hidden, JsonElement? When);
    private sealed record NativeFormOption(string Value, string Label, string? Description);
    private sealed record NativeDetails(NativeSession Session, ChatMessage[] Messages, InputRequest[] Requests, string? OlderCursor);
}

internal sealed record SessionEntry(string Id, string Title, string Directory, string Status);
internal sealed record ToolInvocation(string Id, string Name, string Status, string Input, string Output);
internal sealed record ChatMessage(string Id, string Role, string Text, ToolInvocation[]? Tools = null, string? Kind = null);
internal sealed record InputRequest(string Id, string Kind, string Title, string[] Resources, QuestionField[]? Fields = null);
internal sealed record QuestionField(string Key, string Type, string? Title, string? Description, bool? Required, bool Multiple, bool? Custom, bool Hidden, bool When, QuestionOption[] Options);
internal sealed record QuestionOption(string Value, string Label, string? Description);
internal sealed record SessionDetails(SessionEntry Session, ChatMessage[] Messages, InputRequest[] Requests, string? OlderCursor);
internal sealed record SessionMessagePage(ChatMessage[] Messages, string? OlderCursor);
internal sealed record SessionSnapshot(SessionEntry[] Sessions, SessionDetails? Selected, bool SelectionUnavailable);
