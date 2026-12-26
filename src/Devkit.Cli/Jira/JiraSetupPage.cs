using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Devkit.Jira;

internal static class JiraSetupPage
{
    internal static async Task<string> OpenAsync(JiraSettings settings, string? name, string? address,
        bool? approve, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
            throw new JiraException("Jira browser setup currently requires Linux Secret Service and xdg-open.");
        if (name is not null && !JiraSettings.ValidName(name))
            throw new JiraException("Connection names use lowercase letters, digits, hyphens, and underscores.");
        var (state, original) = settings.Read();
        var (expected, warning) = settings.ReadExpected();
        name ??= expected.Length == 1 ? expected[0] : null;
        var connection = name is null ? null : state.Find(name);
        address = address is null ? connection?.BaseUrl : JiraSettings.BaseUri(address).AbsoluteUri;
        if (settings.Checkout is null && approve is true)
            throw new JiraException("Open setup inside the checkout you want to approve.");

        using var listener = Listen(out var origin);
        var path = "/" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var browser = Launch(origin + path);
        _ = browser.StandardOutput.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        _ = browser.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellationToken);
        var browserExit = browser.WaitForExitAsync(cancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        using var stopListener = deadline.Token.Register(listener.Stop);

        try
        {
            while (true)
            {
                var pending = listener.GetContextAsync();
                if (!browserExit.IsCompleted)
                    await Task.WhenAny(pending, browserExit);
                if (browserExit.IsCompletedSuccessfully && browser.ExitCode != 0)
                    throw new JiraException("Could not open your browser. Run Jira setup from a local desktop session.");
                var context = await pending.WaitAsync(deadline.Token);
                var request = context.Request;
                if (request.Url?.AbsolutePath != path || request.UserHostName != origin["http://".Length..])
                {
                    context.Response.StatusCode = 404;
                    context.Response.Close();
                    continue;
                }

                if (request.HttpMethod == "GET")
                {
                    await SendAsync(context, Form(settings, state, expected, name, address, approve is true, warning), deadline.Token);
                    continue;
                }
                if (request.HttpMethod != "POST" || request.Headers["Origin"] != origin ||
                    request.ContentType != "application/x-www-form-urlencoded" || request.ContentLength64 is < 1 or > 16384)
                {
                    context.Response.StatusCode = 403;
                    context.Response.Close();
                    continue;
                }

                using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
                var form = ParseForm(await reader.ReadToEndAsync(deadline.Token));
                var submittedName = form.GetValueOrDefault("name") ?? "";
                var submittedAddress = form.GetValueOrDefault("address") ?? "";
                var checkedApproval = form.ContainsKey("approve");
                try
                {
                    var message = await SaveAsync(settings, state, original, submittedName, submittedAddress,
                        form.GetValueOrDefault("pat") ?? "", checkedApproval, form.GetValueOrDefault("action"), deadline.Token);
                    await SendAsync(context, $"<p>{Encode(message)}</p><p>You can close this tab.</p>", deadline.Token);
                    return message;
                }
                catch (Exception error) when (error is JiraException or IOException or UnauthorizedAccessException)
                {
                    var message = error is JiraException ? error.Message : "Could not save settings. Close this tab and reopen setup.";
                    await SendAsync(context, Form(settings, state, expected, submittedName, submittedAddress, approve is true, warning, message),
                        deadline.Token);
                }
            }
        }
        catch (Exception error) when (deadline.IsCancellationRequested &&
            (error is OperationCanceledException or HttpListenerException or ObjectDisposedException))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return "Jira setup expired. Open it again to continue.";
        }
    }

    private static async Task<string> SaveAsync(JiraSettings settings, JiraSettings.State state, ProjectFiles.FileText? original,
        string name, string address, string pat, bool approve, string? action, CancellationToken cancellationToken)
    {
        if (action == "cancel")
            return "Jira setup cancelled.";
        if (!JiraSettings.ValidName(name))
            throw new JiraException("Enter a name using lowercase letters, digits, hyphens, and underscores.");
        var previous = state.Find(name);
        if (action == "revoke")
        {
            if (settings.Checkout is null || previous is null)
                throw new JiraException("Select a saved connection in this checkout to remove its approval.");
            settings.Save(state, original, previous, approved: false);
            return "Jira checkout approval removed.";
        }

        if (action != "save")
            throw new JiraException("Use Test and save to confirm Jira setup.");
        if (approve && settings.Checkout is null)
            throw new JiraException("No checkout was selected.");
        if (string.IsNullOrWhiteSpace(address) && previous is not null)
            address = previous.BaseUrl;
        var baseUri = JiraSettings.BaseUri(address);
        var sameDestination = previous?.BaseUrl == baseUri.AbsoluteUri;
        var hasNewPat = pat.Length != 0;
        if (!sameDestination && !hasNewPat)
            throw new JiraException("Enter a PAT for this Jira URL. Saved PATs aren't reused at new addresses.");
        if (hasNewPat && !JiraApi.ValidToken(pat))
            throw new JiraException("Enter a valid Jira PAT without whitespace.");
        var token = hasNewPat ? pat : await JiraSecrets.ReadAsync(previous!.SecretKey, cancellationToken);
        var account = await new JiraApi(baseUri, token).AccountFingerprintAsync(cancellationToken);
        var sameConnection = sameDestination && previous!.AccountFingerprint == account;
        var replacement = previous is not null && !sameConnection;
        var candidate = new JiraSettings.Connection(name, baseUri.AbsoluteUri, sameConnection ? previous!.Id : Guid.NewGuid(),
            hasNewPat ? Guid.NewGuid() : previous!.Credential, account);
        try
        {
            if (hasNewPat)
                await JiraSecrets.StoreAsync(candidate.SecretKey, token, cancellationToken);
            settings.Save(state, original, candidate, approve && !replacement ? true : null);
        }
        catch
        {
            if (hasNewPat)
                await ClearOldPatAsync(candidate.SecretKey);
            throw;
        }
        if (hasNewPat && previous is not null)
            await ClearOldPatAsync(previous.SecretKey);
        if (replacement)
            return "Jira connection saved. Previous checkout approvals were removed. Reopen setup to approve this URL and account.";
        return approve ? "Jira connection saved and approved for this checkout." : "Jira connection saved.";
    }

    private static async Task ClearOldPatAsync(string key)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await JiraSecrets.ClearAsync(key, deadline.Token); }
        catch (Exception error) when (error is JiraException or IOException or OperationCanceledException) { }
    }

    private static HttpListener Listen(out string origin)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            origin = $"http://127.0.0.1:{((IPEndPoint)socket.LocalEndpoint).Port}";
            socket.Stop();
            var listener = new HttpListener();
            listener.Prefixes.Add(origin + "/");
            try
            {
                listener.Start();
                return listener;
            }
            catch (HttpListenerException)
            {
                listener.Close();
            }
        }
        throw new JiraException("Could not start the local Jira setup page.");
    }

    private static Process Launch(string url)
    {
        var start = new ProcessStartInfo("xdg-open")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true
        };
        start.ArgumentList.Add(url);
        try
        {
            var process = Process.Start(start)!;
            process.StandardInput.Close();
            return process;
        }
        catch (Win32Exception)
        {
            throw new JiraException("Install xdg-open to launch the local Jira setup page.");
        }
    }

    private static Dictionary<string, string> ParseForm(string body)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in body.Split('&'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2)
                fields[WebUtility.UrlDecode(pair[0])] = WebUtility.UrlDecode(pair[1]);
        }
        return fields;
    }

    private static string Form(JiraSettings settings, JiraSettings.State state, string[] expected, string? name, string? address,
        bool suggestApproval, string? warning, string? message = null)
    {
        var options = string.Concat(state.Connections.Select(connection => connection.Name).Concat(expected)
            .Distinct().Order(StringComparer.Ordinal).Select(value => $"<option value=\"{Encode(value)}\"></option>"));
        var approvedIds = settings.Approved(state);
        var saved = string.Concat(state.Connections.OrderBy(connection => connection.Name, StringComparer.Ordinal)
            .Select(connection => $"<li><strong>{Encode(connection.Name)}</strong> — {Encode(connection.BaseUrl)}" +
                $"{(approvedIds.Contains(connection.Id) ? " (approved here)" : "")}</li>"));
        var checkout = settings.Checkout is null ? "<p>Saved connections are available to approve in individual checkouts.</p>" : $"""
            <p>Checkout: <code>{Encode(settings.Checkout)}</code></p>
            {(suggestApproval ? "<p>The setup draft requests approval for this checkout.</p>" : "")}
            <label><input type="checkbox" name="approve"> Approve this connection for this checkout</label>
            """;
        var revoke = settings.Checkout is null ? "" : """<button name="action" value="revoke" formnovalidate>Remove checkout approval</button>""";
        return $"""
            {(warning is null ? "" : $"<p>{Encode(warning)}</p>")}
            <p>{Encode(message)}</p>
            <h2>Saved connections</h2>
            {(saved.Length == 0 ? "<p>No Jira connections saved yet.</p>" : $"<ul>{saved}</ul>")}
            <form method="post" autocomplete="off">
              <p><label>Connection name <input name="name" list="connections" value="{Encode(name)}" required maxlength="63"></label></p>
              <datalist id="connections">{options}</datalist>
              <p><label>Jira base URL <input name="address" type="url" value="{Encode(address)}" maxlength="2048"></label></p>
              <p><label>Personal access token <input name="pat" type="password" maxlength="4096" autocomplete="off"></label></p>
              <p>Leave the URL and PAT blank to use the destination listed above for a saved connection.
                Changing a saved URL requires a new PAT. Changing the URL or account, or verifying a saved connection
                for the first time, removes prior approvals. Reopen setup to approve the updated connection.</p>
              {checkout}
              <p><button name="action" value="save">Test and save</button> {revoke}
                <button name="action" value="cancel" formnovalidate>Cancel</button></p>
            </form>
            """;
    }

    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? "");

    private static async Task SendAsync(HttpListenerContext context, string body, CancellationToken cancellationToken)
    {
        using var response = context.Response;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["Content-Security-Policy"] = "default-src 'none'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
        // A no-referrer policy causes Chromium form POSTs to send Origin: null.
        response.Headers["Referrer-Policy"] = "same-origin";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        var content = Encoding.UTF8.GetBytes($"<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><title>Devkit Jira setup</title><h1>Devkit Jira setup</h1>{body}</html>");
        response.ContentLength64 = content.Length;
        try { await response.OutputStream.WriteAsync(content, cancellationToken); }
        catch (HttpListenerException) { } // The browser may close after submitting.
    }
}
