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
        var workingDirectory = Environment.CurrentDirectory;
        var commonDirectory = install && !global ? GitCommonDirectory(root) : null;
        var plan = commonDirectory is null
            ? Plan(root, global, install ? ResolveFolders(folders, workingDirectory) : null)
            : PlanProjectInstall(root, folders.Select(folder => FromWorkingDirectory(folder, workingDirectory, root)).ToArray(),
                commonDirectory, hasGit: true);
        if (commonDirectory is null && plan.Count == 0)
            Console.WriteLine($"OfficeIMO is already configured for {Package}.");
        ShowPlan(root, plan);
        if (!dryRun)
            Apply(plan, Path.Combine(root, ".devkit"), commonDirectory);
        return 0;
    }

    internal static bool IsProjectInstalled(string root)
    {
        try
        {
            var (manifest, _) = ReadManifest<Manifest>(FileTarget(root, ManifestPath));
            var target = ProjectConfigPaths.FirstOrDefault(path => manifest?.Assets.ContainsKey(path) == true);
            return target is not null && ReadIfPresent(FileTarget(root, target)) is { } config &&
                OpenCodeJson.Find(config.Text, ServerPath) is not null;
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
        return manifest is not null && ProjectConfigPaths.Any(manifest.Assets.ContainsKey);
    }

    internal static int Describe(string[] options)
    {
        if (options is not ([Name] or [Name, "--json"]))
            return ShowUsage();

        const string description = "OfficeIMO document tools for OpenCode.";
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

    internal static List<Change> PlanProjectInstall(string root, IReadOnlyList<string> folders, string commonDirectory, bool hasGit)
    {
        var plan = Plan(root, global: false, ResolveFolders(folders, root), hasGit);
        var registrationUnchanged = plan.Count == 0;
        PlanSave(plan, commonDirectory, Name, folders);
        if (plan.Count == 0)
            Console.WriteLine($"OfficeIMO is already configured for {Package}.");
        else if (registrationUnchanged)
            Console.WriteLine("Save OfficeIMO folder choices for linked worktrees.");
        return plan;
    }

    internal static void PlanProjectRemoval(string root, List<Change> plan)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        var (config, configText, source, entry) = ReadRegistration(root, global: false, manifest);
        if (manifest is null)
            return;
        if (entry is null)
            throw new IOException("The managed OfficeIMO entry disappeared while planning removal. Rerun devkit init.");

        var target = RelativePath(root, config);
        plan.Add(new Change(config, OpenCodeJson.Remove(source, ServerPath), configText));
        manifest.Assets.Remove(target);
        plan.Add(manifest.Assets.Count == 0
            ? new Change(manifestFile, null, manifestText)
            : ManifestChange(manifestFile, manifest, manifestText));
        Console.WriteLine($"Remove the project OfficeIMO registration from {target}. Local folder choices are retained.");
    }

    internal static void PlanRestore(string root, string commonDirectory, List<Change> plan)
    {
        var manifestFile = FileTarget(root, ManifestPath);
        var (manifest, manifestText) = ReadManifest<Manifest>(manifestFile);
        if (manifest is null)
            return;

        var (config, configText, _, entry) = ReadRegistration(root, global: false, manifest);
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
        var config = manifest is null
            ? configFiles.FirstOrDefault(File.Exists) ?? configFiles[0]
            : configFiles.SingleOrDefault(path => manifest.Assets.ContainsKey(RelativePath(root, path)))
                ?? throw new IOException($"Invalid {name} target in {manifestPath}.");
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
        if (entry is not null && (manifest is null || EntryFingerprint(entry) != manifest.Assets[target]))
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

    private static string EntryFingerprint(string entry)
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
