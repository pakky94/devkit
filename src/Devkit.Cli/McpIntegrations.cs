using System.Diagnostics;
using System.Text.Json;
using static ManagedAssets;
using static McpLocalSettings;
using static ProjectFiles;

internal static partial class McpIntegrations
{
    internal const string Usage =
        "devkit mcp install officeimo " + RootOption + " <folder> [" + RootOption + " <folder> ...] [--global] [--dry-run]\n"
        + "  devkit mcp update officeimo [--global] [--dry-run]\n"
        + "  devkit mcp describe <name> [--json]\n"
        + "  devkit mcp settings <name> [--json]\n"
        + "  devkit mcp install jira [--global] [--dry-run]\n"
        + "  devkit mcp update jira [--global] [--dry-run]\n"
        + "  devkit mcp configure jira [--name <name>] [--url <https-url>]";
    internal const string Name = "officeimo";
    private const string RootOption = "--root";
    private const string Package = "OfficeIMO.Tool@4.0.1";
    private const string ManifestPath = ".devkit/mcp.json";
    private const string RootsPath = ".devkit/officeimo/roots";
    private const string IgnorePath = ".devkit/officeimo/.gitignore";
    private const string IgnoreContent = "/roots\n";
    private static readonly string[] ServerPath = ["mcp", "servers", Name];
    private static readonly string[] ProjectConfigPaths = [".opencode/opencode.jsonc", ".opencode/opencode.json", "opencode.jsonc", "opencode.json"];
    private static readonly string[] AllProjectConfigPaths = [.. ProjectConfigPaths, ".mcp.json"];

    internal static int Run(string action, string[] options)
    {
        var install = action == "install";
        var global = false;
        var dryRun = false;
        var folders = new List<string>();
        if (options is not [Name, ..])
            return ShowUsage();
        for (var i = 1; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--global" when !global: global = true; break;
                case "--dry-run" when !dryRun: dryRun = true; break;
                case RootOption when install && i + 1 < options.Length && !options[i + 1].StartsWith("--"):
                    folders.Add(options[++i]);
                    break;
                default: return ShowUsage();
            }
        }
        if (install && folders.Count == 0)
            return ShowUsage();

        var root = global ? GlobalAgents.ConfigRoot() : RequireGitRoot();
        Console.WriteLine($"{(global ? "Global OpenCode configuration" : "Project")}: {root}");
        if (!install && !global && ProjectSetup.McpMode(root, Name) is not ("direct" or "both"))
        {
            Console.WriteLine($"OfficeIMO is not configured for direct use; its current project mode is '{ProjectSetup.McpMode(root, Name)}'.");
            return 0;
        }
        var workingDirectory = Environment.CurrentDirectory;
        var commonDirectory = install && !global ? GitCommonDirectory(root) : null;
        List<Change> plan;
        if (commonDirectory is not null)
            plan = PlanProjectInstall(root, folders.Select(folder => FromWorkingDirectory(folder, workingDirectory, root)).ToArray(),
                commonDirectory, hasGit: true, harnesses: [HarnessSupport.OpenCode]);
        else if (!install && !global)
        {
            var harnesses = ProjectSetup.SavedHarnesses(root);
            plan = harnesses.Contains(HarnessSupport.OpenCode, StringComparer.Ordinal)
                ? Plan(root, global: false, folders: null)
                : [];
            if (harnesses.Any(harness => harness is HarnessSupport.Claude or HarnessSupport.Copilot))
                PlanOtherHarnessRegistration(root, plan,
                    harnesses.Where(harness => harness is HarnessSupport.Claude or HarnessSupport.Copilot).ToArray(),
                    requireInstalled: true);
        }
        else
            plan = Plan(root, global, install ? ResolveFolders(folders, workingDirectory) : null);
        if (install && !global)
            ProjectSetup.PlanMcpDirectInstall(root, plan, Name);
        if (commonDirectory is null && plan.Count == 0)
            Console.WriteLine($"OfficeIMO is already configured for {Package}.");
        ShowPlan(root, plan);
        if (!dryRun)
            Apply(plan, Path.Combine(root, ".devkit"), commonDirectory);
        return 0;
    }

    internal static async Task<int> ServeOfficeImoAsync()
    {
        var root = RequireGitRoot();
        var rootsFile = FileTarget(root, RootsPath);
        if (!File.Exists(rootsFile))
            throw new IOException($"OfficeIMO folder settings are missing at {rootsFile}. Run devkit init again.");
        var roots = File.ReadAllText(rootsFile).TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(roots))
            throw new IOException("OfficeIMO has no configured folders. Run devkit init again.");

        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false };
        foreach (var argument in new[] { "dnx", Package, "--yes", "mcp", "serve", "--stdio" })
            start.ArgumentList.Add(argument);
        start.Environment["OFFICEIMO_MCP_ALLOWED_ROOTS"] = roots;
        using var process = Process.Start(start) ?? throw new IOException("Could not start the OfficeIMO MCP server.");
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    internal static bool IsProjectInstalled(string root)
    {
        try
        {
            var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
            if (manifest is null)
                return false;
            foreach (var target in manifest.Assets.Keys)
            {
                var config = ReadIfPresent(FileTarget(root, target));
                var path = target == ".mcp.json" ? new[] { "mcpServers", Name } : ServerPath;
                if (config is not null && OpenCodeJson.Find(config.Text, path) is not null)
                    return true;
            }
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // A status label should not block unrelated project setup. Selecting OfficeIMO validates its files.
            return false;
        }
    }

    internal static bool IsProjectManaged(string root)
    {
        var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
        return manifest is not null && AllProjectConfigPaths.Any(manifest.Assets.ContainsKey);
    }

    internal static int Describe(string[] options)
    {
        if (options is not ([Name] or [Name, "--json"]))
            return ShowUsage();

        const string description = "OfficeIMO document tools; project init supports OpenCode, Claude Code, and GitHub Copilot.";
        const string folderDescription = "Folders OfficeIMO can access. Supply at least one folder. Repeat the flag to replace the full list. "
            + "Relative paths resolve from the working directory for mcp install; use the checkout root when reusing saved project choices.";
        string[] installArguments = ["mcp", "install", Name];
        string[] settingsArguments = ["mcp", "settings", Name];
        if (options.Length > 1)
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                name = Name,
                description,
                installArguments,
                globalOption = "--global",
                projectSettingsArguments = settingsArguments,
                settings = new[]
                {
                    new
                    {
                        key = "paths", option = RootOption, valueType = "folder",
                        required = true, repeatable = true, description = folderDescription
                    }
                }
            }));
        else
        {
            Console.WriteLine($"{Name}: {description}");
            Console.WriteLine("Standalone mcp install/global setup configures OpenCode; use devkit init for the selected project harnesses.");
            Console.WriteLine($"Install or configure: devkit {string.Join(' ', installArguments)} {RootOption} <folder> [...] [--global] [--dry-run]");
            Console.WriteLine($"Read project settings: devkit {string.Join(' ', settingsArguments)} [--json]");
            Console.WriteLine($"  {RootOption} <folder> (required, repeatable): {folderDescription}");
        }
        return 0;
    }

    internal static int PrintProjectSettings(string[] options)
    {
        if (options is not ([Name] or [Name, "--json"]))
            return ShowUsage();

        var root = RequireGitRoot();
        var (paths, _) = Read(GitCommonDirectory(root), Name);
        var legacyResolvedPaths = paths is null ? LegacyProjectFolders(root) : [];
        if (options.Length > 1)
            Console.WriteLine(JsonSerializer.Serialize(new { paths, legacyResolvedPaths }));
        else if (paths is not null)
        {
            Console.WriteLine("OfficeIMO authorized folders (saved):");
            foreach (var path in paths)
                Console.WriteLine($"  {path}");
        }
        else
        {
            Console.WriteLine("No saved OfficeIMO folder choices for this clone.");
            foreach (var path in legacyResolvedPaths)
                Console.WriteLine($"  Previously resolved folder: {path}");
        }
        return 0;
    }

    internal static string[] LegacyProjectFolders(string root) =>
        ReadIfPresent(FileTarget(root, RootsPath))?.Text.TrimEnd('\r', '\n').Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [];

    internal static string? ProjectRootsProblem(string root)
    {
        var rootsFile = FileTarget(root, RootsPath);
        if (!File.Exists(rootsFile))
            return $"{RootsPath}: runtime folder list is missing; run devkit restore";

        var (paths, _) = Read(GitCommonDirectory(root), Name);
        if (paths is null)
            return "OfficeIMO folder choices are missing from Git metadata; run devkit mcp install officeimo with the complete --root list";

        var expected = ResolveFolders(paths, root);
        var actual = LegacyProjectFolders(root);
        return actual.SequenceEqual(expected, StringComparer.Ordinal)
            ? null
            : $"{RootsPath}: does not match the saved OfficeIMO folder choices; run devkit restore";
    }

    internal static List<Change> PlanProjectInstall(string root, IReadOnlyList<string> folders, string commonDirectory, bool hasGit,
        IReadOnlyList<string> harnesses, bool registerDirect = true)
    {
        if (harnesses.Count == 0 || harnesses.Any(harness => !HarnessSupport.All.Contains(harness, StringComparer.Ordinal)))
            throw new ArgumentException("Select one or more supported harnesses before installing OfficeIMO.");
        var resolved = ResolveFolders(folders, root);
        var hasOpenCode = harnesses.Contains(HarnessSupport.OpenCode, StringComparer.Ordinal);
        var plan = hasOpenCode && registerDirect ? Plan(root, global: false, resolved, hasGit) : [];
        if (!hasOpenCode || !registerDirect)
        {
            if (registerDirect is false)
                PlanProjectRemoval(root, plan);
            PlanRuntimeFolders(plan, root, resolved, global: false, hasGit, createIgnore: true);
            PlanSave(plan, commonDirectory, Name, folders);
        }

        var otherHarnesses = harnesses.Where(harness => harness is HarnessSupport.Claude or HarnessSupport.Copilot).ToArray();
        if (registerDirect && otherHarnesses.Length > 0)
            PlanOtherHarnessRegistration(root, plan, otherHarnesses, requireInstalled: false);

        var registrationUnchanged = plan.Count == 0;
        if (hasOpenCode && registerDirect)
            PlanSave(plan, commonDirectory, Name, folders);
        if (plan.Count == 0)
            Console.WriteLine($"OfficeIMO is already configured for {Package}.");
        else if (registrationUnchanged)
            Console.WriteLine("Save OfficeIMO folder choices for linked worktrees.");
        return plan;
    }

    private static void PlanOtherHarnessRegistration(string root, List<Change> plan, IReadOnlyList<string> harnesses,
        bool requireInstalled)
    {
        const string target = ".mcp.json";
        string[] serverPath = ["mcpServers", Name];
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        var stagedManifestIndex = plan.FindIndex(change => change.File == manifestFile);
        if (stagedManifestIndex >= 0)
            manifest = JsonSerializer.Deserialize<Manifest>(plan[stagedManifestIndex].Content!,
                new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new IOException($"Invalid planned OfficeIMO manifest: {manifestFile}");
        var config = FileTarget(root, target);
        var original = ReadIfPresent(config);
        var staged = plan.FindIndex(change => change.File == config);
        var source = staged >= 0 ? plan[staged].Content! : original?.Text ?? "{}\n";
        var entry = OpenCodeJson.Find(source, serverPath);
        var fingerprint = EntryFingerprint(JsonSerializer.Serialize(new
        {
            type = "stdio",
            command = "devkit",
            args = new[] { "mcp", "serve", Name }
        }));
        if (entry is not null && (manifest is null || !manifest.Assets.TryGetValue(target, out var saved) ||
                                  EntryFingerprint(entry) != saved))
            throw new IOException($"The OfficeIMO entry in {target} is unmanaged or has local edits.");
        if (requireInstalled && (manifest is null || entry is null))
            throw new IOException($"OfficeIMO is not registered for the selected harnesses. Run devkit init with --mcp officeimo.");
        if (entry is null)
        {
            var value = JsonSerializer.Serialize(new
            {
                type = "stdio",
                command = "devkit",
                args = new[] { "mcp", "serve", Name }
            });
            source = OpenCodeJson.Set(source, serverPath, value, original?.Newline ?? "\n");
        }

        manifest ??= new Manifest(1, []);
        manifest.Assets[target] = fingerprint;
        var configChange = new Change(config, source, original);
        if (staged < 0)
            plan.Add(configChange);
        else
            plan[staged] = configChange;
        var manifestChange = ManifestChange(manifestFile, manifest, manifestText);
        if (stagedManifestIndex < 0)
            plan.Add(manifestChange);
        else
            plan[stagedManifestIndex] = manifestChange;
        var supportedHarnesses = string.Join(" and ", harnesses.Select(HarnessSupport.DisplayName));
        Console.WriteLine($"Configure OfficeIMO for {supportedHarnesses} in {target}");
    }

    internal static void PlanProjectRemoval(string root, List<Change> plan)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (manifest is null)
        {
            ReadRegistration(root, global: false, manifest: null);
            var alternativeConfig = FileTarget(root, ".mcp.json");
            if (ReadIfPresent(alternativeConfig) is { } alternative &&
                OpenCodeJson.Find(alternative.Text, ["mcpServers", Name]) is not null)
                throw new IOException("An unmanaged OfficeIMO entry already exists in .mcp.json.");
            return;
        }
        foreach (var target in manifest.Assets.Keys.ToArray())
        {
            var config = FileTarget(root, target);
            var stagedIndex = plan.FindIndex(change => change.File == config);
            var configText = ReadIfPresent(config);
            var source = stagedIndex >= 0 ? plan[stagedIndex].Content! : configText?.Text ?? "{}\n";
            var serverPath = target == ".mcp.json" ? new[] { "mcpServers", Name } : ServerPath;
            var entry = OpenCodeJson.Find(source, serverPath);
            if (entry is null)
                throw new IOException($"The managed OfficeIMO entry disappeared from {target}. Rerun devkit init.");
            var fingerprint = EntryFingerprint(entry);
            if (fingerprint != manifest.Assets[target])
                throw new IOException($"The OfficeIMO entry in {target} is unmanaged or has local edits.");
            var change = new Change(config, OpenCodeJson.Remove(source, serverPath), configText);
            if (stagedIndex < 0)
                plan.Add(change);
            else
                plan[stagedIndex] = change;
            manifest.Assets.Remove(target);
        }
        plan.Add(manifest.Assets.Count == 0
            ? new Change(manifestFile, null, manifestText)
            : ManifestChange(manifestFile, manifest, manifestText));
        Console.WriteLine("Remove project OfficeIMO registrations. Local folder choices are retained.");
    }

    internal static void PlanRestore(string root, string commonDirectory, List<Change> plan)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (manifest is null)
        {
            if (!ProjectSetup.CodeModeServers(root).Contains(Name, StringComparer.Ordinal))
                return;
            var (codeModeFolders, savedChoices) = Read(commonDirectory, Name);
            if (codeModeFolders is null)
            {
                Console.WriteLine("Skip OfficeIMO code-mode: no saved folder choices for this clone. Run devkit init with --mcp officeimo and explicit --root options.");
                return;
            }
            var resolvedCodeModeFolders = ResolveFolders(codeModeFolders, root);
            var beforeCodeMode = plan.Count;
            PlanRuntimeFolders(plan, root, resolvedCodeModeFolders, global: false, hasGit: true, createIgnore: false);
            if (plan.Count > beforeCodeMode)
            {
                CheckUnchanged(plan, commonDirectory, Name, savedChoices);
                foreach (var folder in resolvedCodeModeFolders)
                    Console.WriteLine($"  OfficeIMO code-mode folder: {folder}");
            }
            return;
        }

        string config;
        FileText? configText;
        string? entry;
        if (manifest.Assets.Keys.Any(ProjectConfigPaths.Contains))
        {
            (config, configText, _, entry) = ReadRegistration(root, global: false, manifest);
        }
        else
        {
            config = FileTarget(root, ".mcp.json");
            configText = ReadIfPresent(config);
            entry = configText is null ? null : OpenCodeJson.Find(configText.Text, ["mcpServers", Name]);
        }
        if (entry is null)
            throw new IOException("The managed OfficeIMO entry is missing. Rerun devkit mcp install officeimo to restore it.");
        var (folders, original) = Read(commonDirectory, Name);
        if (folders is null)
        {
            Console.WriteLine("Skip OfficeIMO: no saved folder choices for this clone. Run devkit mcp install officeimo with explicit --root options.");
            return;
        }

        var resolved = ResolveFolders(folders, root);
        var before = plan.Count;
        PlanRuntimeFolders(plan, root, resolved, global: false, hasGit: true, createIgnore: false);
        if (plan.Count == before)
            return;
        CheckUnchanged(plan, commonDirectory, Name, original);
        plan.Add(new Change(manifestFile, null, manifestText, CheckOnly: true));
        plan.Add(new Change(config, null, configText, CheckOnly: true));
        foreach (var folder in resolved)
            Console.WriteLine($"  OfficeIMO folder: {folder}");
    }

    private static List<Change> Plan(string root, bool global, IReadOnlyList<string>? folders, bool hasGit = true)
    {
        var install = folders is not null;
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (!install && manifest is null)
            throw new IOException("OfficeIMO is not managed in this scope. Run devkit mcp install first.");

        var (config, configText, source, entry) = ReadRegistration(root, global, manifest);
        if (!install && entry is null)
            throw new IOException($"The managed OfficeIMO entry is missing from {config}. Rerun install to restore it.");

        var plan = new List<Change>();
        var rootsFile = FileTarget(root, RootsPath);
        if (folders is not null)
        {
            // Removing the project registration leaves its ignored local folder list available for reinstallation.
            if (File.Exists(rootsFile) && manifest is null && (global || !File.Exists(FileTarget(root, IgnorePath))))
                throw new IOException($"An unmanaged OfficeIMO folder list already exists at {rootsFile}.");
            PlanRuntimeFolders(plan, root, folders, global, hasGit, createIgnore: true);
        }

        // Prefix with ./ so the file reference stays relative to the config directory.
        var relativeRoots = RelativePath(Path.GetDirectoryName(config)!, rootsFile);
        var server = JsonSerializer.Serialize(new
        {
            type = "local",
            command = new[] { "dotnet", "dnx", Package, "--yes", "mcp", "serve", "--stdio" },
            environment = new { OFFICEIMO_MCP_ALLOWED_ROOTS = $"{{file:./{relativeRoots}}}" }
        });
        var fingerprint = EntryFingerprint(server);
        if (entry is null || EntryFingerprint(entry) != fingerprint)
            plan.Add(new Change(config, OpenCodeJson.Set(source, ServerPath, server, configText?.Newline ?? "\n"), configText));
        if (plan.Count == 0)
            return plan;
        var target = RelativePath(root, config);
        plan.Add(ManifestChange(manifestFile, new Manifest(1, new() { [target] = fingerprint }), manifestText));
        Console.WriteLine($"Configure {Package} in {target}");
        if (folders is not null)
            foreach (var folder in folders)
                Console.WriteLine($"  OfficeIMO folder: {folder}");
        return plan;
    }

    private static (string Config, FileText? Original, string Source, string? Entry) ReadRegistration(
        string root, bool global, Manifest? manifest, string name = Name, string manifestPath = ManifestPath)
    {
        string[] serverPath = ["mcp", "servers", name];
        string[] legacyServerPath = ["mcp", name];
        string[] candidates = global
            ? ["opencode.jsonc", "opencode.json"]
            : ProjectConfigPaths;
        var configFiles = candidates.Select(path => FileTarget(root, path)).ToArray();
        var managedConfigs = manifest is null
            ? []
            : configFiles.Where(path => manifest.Assets.ContainsKey(RelativePath(root, path))).ToArray();
        if (managedConfigs.Length > 1)
            throw new IOException($"Invalid {name} targets in {manifestPath}.");
        var config = managedConfigs.SingleOrDefault() ?? configFiles.FirstOrDefault(File.Exists) ?? configFiles[0];
        var configText = ReadIfPresent(config);
        var source = configText?.Text ?? "{\n  \"$schema\": \"https://opencode.ai/config.json\"\n}\n";
        var entry = OpenCodeJson.Find(source, serverPath);
        foreach (var file in configFiles)
        {
            var text = file == config ? source : ReadIfPresent(file)?.Text;
            if (text is null)
                continue;
            if (OpenCodeJson.Find(text, legacyServerPath) is not null ||
                (file != config && OpenCodeJson.Find(text, serverPath) is not null))
                throw new IOException($"An unmanaged {(name == Name ? "OfficeIMO" : name)} entry already exists in {file}.");
        }

        var target = RelativePath(root, config);
        if (entry is not null && (manifest is null || !manifest.Assets.TryGetValue(target, out var saved) ||
                                  EntryFingerprint(entry) != saved))
            throw new IOException($"The {(name == Name ? "OfficeIMO" : name)} entry in {config} is unmanaged or has local edits.");
        return (config, configText, source, entry);
    }

    private static void PlanRuntimeFolders(List<Change> plan, string root, IReadOnlyList<string> folders,
        bool global, bool hasGit, bool createIgnore)
    {
        if (!global)
        {
            var ignoreFile = FileTarget(root, IgnorePath);
            var currentIgnore = ReadIfPresent(ignoreFile);
            if (currentIgnore is null && createIgnore)
                plan.Add(new Change(ignoreFile, IgnoreContent));
            else if (currentIgnore is null || NormalizeLines(currentIgnore.Text) != IgnoreContent)
                throw new IOException($"Expected {ignoreFile} to contain only '/roots'.");
            if (hasGit && IsTracked(root, RootsPath))
                throw new IOException($"Cannot store machine-specific folders in {RootsPath}: the file must be untracked.");
        }

        var rootsFile = FileTarget(root, RootsPath);
        var rootsText = ReadIfPresent(rootsFile);
        var roots = string.Join(Path.PathSeparator, folders) + "\n";
        if (rootsText?.Text != roots)
            plan.Add(new Change(rootsFile, roots, rootsText));
    }

    private static string[] ResolveFolders(IReadOnlyList<string> paths, string basePath)
    {
        var folders = paths.Select(path => ResolvePath(path, basePath)).ToArray();
        foreach (var folder in folders)
            if (folder.Contains(Path.PathSeparator) || folder.Contains('\r') || folder.Contains('\n'))
                throw new ArgumentException($"OfficeIMO cannot represent this folder in its root list: {folder}");
        return folders;
    }

    private static bool IsTracked(string root, string target)
    {
        var git = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true };
        git.ArgumentList.Add("ls-files");
        git.ArgumentList.Add("--");
        git.ArgumentList.Add(target);
        using var process = Process.Start(git)!;
        var files = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new IOException($"Could not check whether {target} is tracked by Git.");
        return files.Length > 0;
    }

    private static FileText? ReadIfPresent(string file) => File.Exists(file) ? FileText.Read(file) : null;

    internal static string EntryFingerprint(string entry)
    {
        using var document = JsonDocument.Parse(entry, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return Fingerprint(JsonSerializer.Serialize(document.RootElement));
    }

    private static int ShowUsage()
    {
        Console.Error.WriteLine("Usage:\n  " + Usage);
        return 2;
    }

    private sealed record Manifest(int Schema, Dictionary<string, string> Assets) : IManifest;
}
