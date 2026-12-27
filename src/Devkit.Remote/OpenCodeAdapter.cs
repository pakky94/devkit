using System.Net;
using System.Text.Json;

namespace Devkit.Remote;

internal sealed class OpenCodeAdapter(HttpClient http)
{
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
            MapSession(selected.Session, active), selected.Messages, selected.Requests), selectedId is not null && selected is null);
    }

    private async Task<NativeDetails?> ReadSelectedAsync(string id, CancellationToken cancellationToken)
    {
        var path = "/api/session/" + Uri.EscapeDataString(id);
        try
        {
            var session = await ReadDataAsync<NativeSession>(path, cancellationToken);
            var messages = ReadDataAsync<NativeMessage[]>(path + "/message?limit=50&order=desc", cancellationToken);
            var permissions = ReadDataAsync<NativePermission[]>(path + "/permission", cancellationToken);
            var forms = ReadDataAsync<NativeForm[]>(path + "/form", cancellationToken);
            await Task.WhenAll(messages, permissions, forms);
            var requests = (await permissions)
                .Select(permission => new InputRequest(permission.Id, "permission", permission.Message ?? permission.Action, permission.Resources))
                .Concat((await forms).Select(form => new InputRequest(form.Id, "question", form.Title, [])))
                .ToArray();
            return new NativeDetails(session, (await messages).Reverse().Select(MapMessage).OfType<ChatMessage>().ToArray(), requests);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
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
        "assistant" when message.Content is not null => new(message.Id, "assistant",
            string.Join("\n\n", message.Content.Where(part => part.Type == "text").Select(part => part.Text))),
        _ => null
    };

    private sealed record NativeResponse<T>(T Data);
    private sealed record NativeLocation(string Directory);
    private sealed record NativeSession(string Id, string? Title, NativeLocation Location, string? Outcome);
    private sealed record NativeMessage(string Id, string Type, string? Text, NativePart[]? Content);
    private sealed record NativePart(string Type, string? Text);
    private sealed record NativePermission(string Id, string Action, string[] Resources, string? Message);
    private sealed record NativeForm(string Id, string Title);
    private sealed record NativeDetails(NativeSession Session, ChatMessage[] Messages, InputRequest[] Requests);
}

internal sealed record SessionEntry(string Id, string Title, string Directory, string Status);
internal sealed record ChatMessage(string Id, string Role, string Text);
internal sealed record InputRequest(string Id, string Kind, string Title, string[] Resources);
internal sealed record SessionDetails(SessionEntry Session, ChatMessage[] Messages, InputRequest[] Requests);
internal sealed record SessionSnapshot(SessionEntry[] Sessions, SessionDetails? Selected, bool SelectionUnavailable);
