using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static ProjectFiles;

internal static class ManagedAssets
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal interface IManifest
    {
        int Schema { get; }
        Dictionary<string, string> Assets { get; }
    }

    internal sealed record Change(string File, string? Content, FileText? Original = null, bool CheckOnly = false);
    internal sealed record AssetRename(string OldTarget, string NewTarget, string CompanionTarget);

    internal static (T? Manifest, FileText? Original) ReadManifest<T>(string file) where T : class, IManifest
    {
        if (!File.Exists(file))
            return (null, null);
        var original = FileText.Read(file);
        var manifest = JsonSerializer.Deserialize<T>(original.Text, JsonOptions);
        return manifest is { Schema: 1, Assets: not null }
            ? (manifest, original)
            : throw new IOException($"Invalid or unsupported devkit manifest: {file}");
    }

    internal static Change ManifestChange<T>(string file, T manifest, FileText? original) where T : IManifest =>
        new(file, JsonSerializer.Serialize(manifest, JsonOptions) + "\n", original);

    internal static string AssetContent(string source, bool managedBlock, string? target = null)
    {
        var template = ReadAsset(source);
        if (target is not null)
        {
            if (target.StartsWith(".claude/skills/", StringComparison.Ordinal))
                template = HarnessSupport.AdaptSkillInstructions(template, HarnessSupport.Claude);
            else if (target.StartsWith(".github/skills/", StringComparison.Ordinal))
                template = HarnessSupport.AdaptSkillInstructions(template, HarnessSupport.Copilot);
            else if (target == "CLAUDE.md")
                template = HarnessSupport.AdaptSkillInstructions(template, HarnessSupport.Claude);
            else if (target.StartsWith(".claude/agents/", StringComparison.Ordinal))
                template = HarnessSupport.AdaptAgent(template, HarnessSupport.Claude,
                    Path.GetFileName(target).Replace(".md", "", StringComparison.Ordinal));
            else if (target.StartsWith(".github/agents/", StringComparison.Ordinal))
                template = HarnessSupport.AdaptAgent(template, HarnessSupport.Copilot,
                    Path.GetFileName(target).Replace(".agent.md", "", StringComparison.Ordinal));
        }
        return managedBlock ? InstructionsBlock(template) : template;
    }

    internal static string Fingerprint(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal static (FileText Current, int Start, int Length) ReadInstalled(string file, string fingerprint, bool managedBlock = false)
    {
        if (!File.Exists(file))
            throw new IOException($"Installed file is missing: {file}");
        var current = FileText.Read(file);
        var (start, length) = managedBlock
            ? FindInstructionsBlock(current.Text) ?? throw new IOException($"Managed block is missing: {file}")
            : (0, current.Text.Length);
        if (Fingerprint(NormalizeLines(current.Text.Substring(start, length))) != fingerprint)
            throw new IOException($"Locally edited since installation: {file}");
        return (current, start, length);
    }

    internal static int Refresh<T>(string root, string manifestFile, T manifest, FileText? manifestText, bool dryRun,
        Func<string, (string Source, bool ManagedBlock)> findAsset, AssetRename? rename = null) where T : IManifest
    {
        var plan = new List<Change>();
        var conflicts = false;
        var installedAssets = manifest.Assets.ToArray();
        if (rename is not null && manifest.Assets.ContainsKey(rename.OldTarget))
        {
            try
            {
                PlanRename(root, manifest.Assets, findAsset, rename, plan);
            }
            catch (IOException error)
            {
                Console.Error.WriteLine($"Skip rename {rename.OldTarget} to {rename.NewTarget}: {error.Message}");
                conflicts = true;
            }
            installedAssets = installedAssets.Where(asset =>
                asset.Key != rename.OldTarget && asset.Key != rename.NewTarget && asset.Key != rename.CompanionTarget).ToArray();
        }
        foreach (var (target, installedFingerprint) in installedAssets)
        {
            try
            {
                var (source, managedBlock) = findAsset(target);
                var file = FileTarget(root, target);
                var (current, start, length) = ReadInstalled(file, installedFingerprint, managedBlock);
                var template = AssetContent(source, managedBlock, target);
                var fingerprint = Fingerprint(template);
                if (fingerprint == installedFingerprint)
                    continue;

                var replacement = template.Replace("\n", current.Newline);
                plan.Add(new Change(file, string.Concat(current.Text.AsSpan(0, start), replacement, current.Text.AsSpan(start + length)), current));
                manifest.Assets[target] = fingerprint;
            }
            catch (IOException error)
            {
                Console.Error.WriteLine($"Skip {target}: {error.Message}");
                conflicts = true;
            }
        }
        if (plan.Count > 0)
            plan.Add(ManifestChange(manifestFile, manifest, manifestText));
        ShowPlan(root, plan);
        if (!dryRun)
            Apply(plan);
        return conflicts ? 1 : 0;
    }

    private static void PlanRename(string root, Dictionary<string, string> assets,
        Func<string, (string Source, bool ManagedBlock)> findAsset, AssetRename rename, List<Change> plan)
    {
        var oldFile = FileTarget(root, rename.OldTarget);
        var (oldContent, _, _) = ReadInstalled(oldFile, assets[rename.OldTarget]);
        var newFile = FileTarget(root, rename.NewTarget);
        if (File.Exists(newFile) || assets.ContainsKey(rename.NewTarget))
            throw new IOException($"Destination already exists: {rename.NewTarget}");
        if (!assets.TryGetValue(rename.CompanionTarget, out var companionFingerprint))
            throw new IOException($"Missing managed asset: {rename.CompanionTarget}");

        var companionFile = FileTarget(root, rename.CompanionTarget);
        var (companionSource, managedBlock) = findAsset(rename.CompanionTarget);
        var (companion, start, length) = ReadInstalled(companionFile, companionFingerprint, managedBlock);
        var companionTemplate = AssetContent(companionSource, managedBlock, rename.CompanionTarget);
        var replacement = companionTemplate.Replace("\n", companion.Newline);
        var instructions = string.Concat(companion.Text.AsSpan(0, start), replacement, companion.Text.AsSpan(start + length));
        var (source, newManagedBlock) = findAsset(rename.NewTarget);
        var template = AssetContent(source, newManagedBlock, rename.NewTarget);

        plan.Add(new Change(newFile, template));
        plan.Add(new Change(companionFile, instructions, companion));
        plan.Add(new Change(oldFile, null, oldContent));
        assets.Remove(rename.OldTarget);
        assets.Add(rename.NewTarget, Fingerprint(template));
        assets[rename.CompanionTarget] = Fingerprint(companionTemplate);
    }

    internal static void ShowPlan(string root, List<Change> plan)
    {
        foreach (var change in plan)
        {
            if (change.CheckOnly)
                continue;
            var action = change.Content is null ? "Remove" : change.Original is null ? "Create" : "Update";
            Console.WriteLine($"{action} {RelativePath(root, change.File)}");
        }
    }

    internal static void Apply(List<Change> plan, string? stateDirectory = null, string? sharedDirectory = null)
    {
        if (plan.Count == 0)
            return;
        stateDirectory ??= Path.GetDirectoryName(plan[^1].File)!;
        if (sharedDirectory is null)
            WithLock(stateDirectory, () => ApplyLocked(plan));
        else
            WithLock(sharedDirectory, () => WithLock(stateDirectory, () => ApplyLocked(plan)));
    }

    private static void WithLock(string directory, Action action)
    {
        var lockKey = OperatingSystem.IsWindows() ? directory.ToUpperInvariant() : directory;
        using var writeLock = new Mutex(false, $"Devkit-{Fingerprint(lockKey)}");
        try { writeLock.WaitOne(); }
        catch (AbandonedMutexException) { } // Ownership transfers to this caller.
        try { action(); }
        finally { writeLock.ReleaseMutex(); }
    }

    private static void ApplyLocked(List<Change> plan)
    {
        foreach (var change in plan)
        {
            var current = File.Exists(change.File) ? FileText.Read(change.File) : null;
            if (current != change.Original)
                throw new IOException($"File changed after planning: {change.File}");
        }

        var staged = new List<(Change Change, string Pending, string Backup)>();
        var applied = 0;
        try
        {
            foreach (var change in plan)
            {
                if (change.CheckOnly)
                    continue;
                var directory = Path.GetDirectoryName(change.File)!;
                Directory.CreateDirectory(directory);
                var temp = Path.Combine(directory, $".devkit-{Guid.NewGuid():N}");
                staged.Add((change, temp, temp + ".backup"));
                if (change.Content is null)
                    continue;
                using var stream = new FileStream(temp, FileMode.CreateNew);
                using var writer = change.Original is { } original ? new StreamWriter(stream, original.Encoding) : new StreamWriter(stream);
                writer.Write(change.Content);
            }
            foreach (var (change, pending, backup) in staged)
            {
                if (change.Content is null)
                    File.Move(change.File, backup);
                else if (change.Original is null)
                    File.Move(pending, change.File);
                else
                    File.Replace(pending, change.File, backup);
                applied++;
            }
        }
        catch
        {
            for (var i = applied - 1; i >= 0; i--)
            {
                var (change, _, backup) = staged[i];
                try
                {
                    if (change.Original is null)
                        File.Delete(change.File);
                    else
                        File.Move(backup, change.File, overwrite: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"Could not roll back {change.File}: {error.Message}");
                    if (File.Exists(backup))
                        Console.Error.WriteLine($"Original file saved at {backup}");
                }
            }
            throw;
        }
        finally
        {
            foreach (var (_, pending, backup) in staged)
            {
                DeleteTemporaryFile(pending);
                if (applied == staged.Count)
                    DeleteTemporaryFile(backup);
            }
        }
    }

    private static void DeleteTemporaryFile(string file)
    {
        try { File.Delete(file); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not remove temporary file {file}: {error.Message}");
        }
    }
}
