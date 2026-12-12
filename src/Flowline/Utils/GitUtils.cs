using CliWrap;
using CliWrap.Buffered;
using Flowline.Core;
using Flowline.Core.Console;
using Flowline.Diagnostics;
using Flowline.Utils;
using Spectre.Console;

namespace Flowline;

public static class GitUtils
{
    public static async Task<string> AssertGitInstalledAsync(SubprocessCapture capture, bool verbose = true, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await capture.Apply(
                                  Cli.Wrap("git")
                                  .WithArguments("--version"))
                                  .ExecuteBufferedAsync(cancellationToken);

            // Extract the version from the output (format: "git version X.Y.Z")
            var output = result.StandardOutput.Trim();
            if (output.StartsWith("git version "))
            {
                string gitVersion = output.Substring("git version ".Length);
                AnsiConsole.Console.Info("Git's good");
                if (verbose)
                {
                    AnsiConsole.MarkupLine($"[dim]Git version: {gitVersion}[/]");
                }
                return gitVersion;
            }

            return "Unknown";
        }
        catch (Exception)
        {
            AnsiConsole.Console.Error("Git isn't available. Install it from https://git-scm.com/.");
            Environment.Exit(1);
            return string.Empty; // This line will never be reached due to Environment.Exit
        }
    }

    public static async Task<string?> GetCurrentBranchAsync(SubprocessCapture? capture = null, CancellationToken cancellationToken = default, string? workingDirectory = null)
    {
        try
        {
            var cmd = Cli.Wrap("git");
            if (workingDirectory != null)
                cmd = cmd.WithWorkingDirectory(workingDirectory);

            var finalCmd = cmd.WithArguments("rev-parse --abbrev-ref HEAD")
                              .WithValidation(CommandResultValidation.None);
            var result = await (capture?.Apply(finalCmd, suppressErrors: true) ?? finalCmd)
                              .ExecuteBufferedAsync(cancellationToken);

            if (result.ExitCode != 0) return null;
            var branch = result.StandardOutput.Trim();
            return string.IsNullOrWhiteSpace(branch) ? null : branch == "HEAD" ? "(detached)" : branch;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<(string? remoteName, string? remoteUrl)> GetRemoteUrlAsync(SubprocessCapture capture, CancellationToken cancellationToken = default)
    {
        // Retrieve remote of the current branch and show it
        string? remoteName = null;
        string? remoteUrl = null;
        try
        {
            // Get upstream ref of the current branch (e.g., "origin/main")
            var upstreamResult = await capture.Apply(
                                          Cli.Wrap("git")
                                          .WithArguments("rev-parse --abbrev-ref --symbolic-full-name @{u}")
                                          .WithValidation(CommandResultValidation.None),
                                          suppressErrors: true)
                                          .ExecuteBufferedAsync(cancellationToken);

            var upstream = upstreamResult.ExitCode == 0 ? upstreamResult.StandardOutput.Trim() : null;

            if (!string.IsNullOrWhiteSpace(upstream) && upstream.Contains('/'))
            {
                remoteName = upstream.Split('/')[0].Trim();
            }

            if (!string.IsNullOrWhiteSpace(remoteName))
            {
                var remoteUrlResult = await capture.Apply(
                                               Cli.Wrap("git")
                                               .WithArguments(args => args.Add("remote").Add("get-url").Add(remoteName))
                                               .WithValidation(CommandResultValidation.None),
                                               suppressErrors: true)
                                               .ExecuteBufferedAsync(cancellationToken);

                if (remoteUrlResult.ExitCode == 0)
                    remoteUrl = remoteUrlResult.StandardOutput.Trim();
            }

            // Fallback: try origin
            if (string.IsNullOrWhiteSpace(remoteUrl))
            {
                var originResult = await capture.Apply(
                                        Cli.Wrap("git")
                                        .WithArguments("remote get-url origin")
                                        .WithValidation(CommandResultValidation.None),
                                        suppressErrors: true)
                                        .ExecuteBufferedAsync(cancellationToken);

                if (originResult.ExitCode == 0)
                    remoteUrl = originResult.StandardOutput.Trim();
            }

            // Fallback: first available remote
            if (string.IsNullOrWhiteSpace(remoteUrl))
            {
                var remotesResult = await capture.Apply(
                                         Cli.Wrap("git")
                                         .WithArguments("remote")
                                         .WithValidation(CommandResultValidation.None),
                                         suppressErrors: true)
                                         .ExecuteBufferedAsync(cancellationToken);

                var firstRemote = remotesResult.StandardOutput
                                               .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                               .FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(firstRemote))
                {
                    var firstUrlResult = await capture.Apply(
                                              Cli.Wrap("git")
                                              .WithArguments(args => args.Add("remote").Add("get-url").Add(firstRemote))
                                              .WithValidation(CommandResultValidation.None),
                                              suppressErrors: true)
                                              .ExecuteBufferedAsync(cancellationToken);

                    if (firstUrlResult.ExitCode == 0)
                        remoteUrl = firstUrlResult.StandardOutput.Trim();
                }
            }
        }
        catch (Exception ex)
        {
            AnsiConsole.Console.Error($"Failed to retrieve remote: {Markup.Escape(ex.Message)}");
        }

        return (remoteName, remoteUrl);
    }

    // Relative paths are required for untracked file reporting on some platforms;
    // absolute paths can silently omit untracked entries when the directory is new
    private static (Command Cmd, string[] PathArgs) BuildGitPathCommand(IEnumerable<string> paths, string? workingDirectory)
    {
        var cmd = Cli.Wrap("git");
        if (workingDirectory != null)
            cmd = cmd.WithWorkingDirectory(workingDirectory);

        var pathArgs = paths.Select(path =>
            workingDirectory != null && Path.IsPathRooted(path)
                ? Path.GetRelativePath(workingDirectory, path)
                : path).ToArray();

        return (cmd, pathArgs);
    }

    public static Task<IReadOnlyList<string>> GetUncommittedChangesInPathAsync(string path, string? workingDirectory = null, SubprocessCapture? capture = null, CancellationToken cancellationToken = default) =>
        GetUncommittedChangesInPathAsync([path], workingDirectory, capture, cancellationToken);

    // Single git invocation covering every given path — callers that need to scope both a clean-check and a
    // cache-key to the same explicit path set (e.g. DeployCommand's deployment-input list) must never shell
    // out per-path, since that would let the two scopes drift independently.
    public static async Task<IReadOnlyList<string>> GetUncommittedChangesInPathAsync(IEnumerable<string> paths, string? workingDirectory = null, SubprocessCapture? capture = null, CancellationToken cancellationToken = default)
    {
        var (cmd, pathArgs) = BuildGitPathCommand(paths, workingDirectory);

        var finalCmd = cmd.WithArguments(args =>
        {
            args.Add("status").Add("--porcelain").Add("--");
            foreach (var pathArg in pathArgs) args.Add(pathArg);
        });
        var result = await (capture?.Apply(finalCmd) ?? finalCmd)
                           .ExecuteBufferedAsync(cancellationToken);

        return result.StandardOutput
                     .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                     .Select(line => line[3..]) // porcelain v1: "XY filename" — 2-char status + space
                     .ToList();
    }

    // `-z` keeps names with spaces or non-ASCII unquoted. Non-zero exit throws (default validation),
    // like GetUncommittedChangesInPathAsync.
    // includeUntracked adds new files git doesn't ignore: the set `git add -A` would commit.
    public static async Task<IReadOnlyList<string>> GetTrackedFilesAsync(string path, string workingDirectory, SubprocessCapture? capture = null, CancellationToken cancellationToken = default, bool includeUntracked = false)
    {
        var (cmd, pathArgs) = BuildGitPathCommand([path], workingDirectory);

        var finalCmd = cmd.WithArguments(args =>
        {
            args.Add("ls-files").Add("-z");
            if (includeUntracked) args.Add("--cached").Add("--others").Add("--exclude-standard");
            args.Add("--");
            foreach (var pathArg in pathArgs) args.Add(pathArg);
        });
        var result = await (capture?.Apply(finalCmd) ?? finalCmd)
                           .ExecuteBufferedAsync(cancellationToken);

        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    public static Task<string?> GetLastCommitShaForPathAsync(string path, string? workingDirectory = null, SubprocessCapture? capture = null, CancellationToken cancellationToken = default) =>
        GetLastCommitShaForPathAsync([path], workingDirectory, capture, cancellationToken);

    // Returns the single most-recent commit touching ANY of the given paths (`git log -1 -- path1 path2`
    // already resolves to exactly that) — one process call, so a multi-path cache key always resolves to
    // one SHA.
    public static async Task<string?> GetLastCommitShaForPathAsync(IEnumerable<string> paths, string? workingDirectory = null, SubprocessCapture? capture = null, CancellationToken cancellationToken = default)
    {
        var (cmd, pathArgs) = BuildGitPathCommand(paths, workingDirectory);

        var finalCmd = cmd.WithArguments(args =>
                          {
                              args.Add("log").Add("-1").Add("--format=%H").Add("--");
                              foreach (var pathArg in pathArgs) args.Add(pathArg);
                          })
                          .WithValidation(CommandResultValidation.None);
        var result = await (capture?.Apply(finalCmd, suppressErrors: true) ?? finalCmd)
                           .ExecuteBufferedAsync(cancellationToken);

        return ShaOrNull(result);
    }

    // Null return means "no common history" (git's own exit code 1 for this) — the same shape
    // GetLastCommitShaForPathAsync uses for "no commit touches this path". Callers turn that into their
    // own domain error. Exit 128 (unknown ref, not a repo, ...) is a different failure — an unrelated
    // history and a typo'd ref both landing on "share no common history" sends the reader chasing the
    // wrong problem, so that case throws instead of collapsing to null.
    public static async Task<string?> GetMergeBaseAsync(string refA, string refB, string? workingDirectory = null, SubprocessCapture? capture = null, CancellationToken cancellationToken = default)
    {
        var cmd = Cli.Wrap("git");
        if (workingDirectory != null)
            cmd = cmd.WithWorkingDirectory(workingDirectory);

        var finalCmd = cmd.WithArguments(args => args.Add("merge-base").Add(refA).Add(refB))
                          .WithValidation(CommandResultValidation.None);
        var result = await (capture?.Apply(finalCmd, suppressErrors: true) ?? finalCmd)
                           .ExecuteBufferedAsync(cancellationToken);

        if (result.ExitCode == 1) return null;
        if (result.ExitCode != 0)
            throw new FlowlineException(ExitCode.ValidationFailed,
                $"git couldn't resolve '{refA}' or '{refB}' — {result.StandardError.Trim()}");

        return ShaOrNull(result);
    }

    // A failed git call and an empty answer both read as "no sha"; callers give that its meaning.
    static string? ShaOrNull(BufferedCommandResult result)
    {
        if (result.ExitCode != 0) return null;
        var sha = result.StandardOutput.Trim();
        return string.IsNullOrWhiteSpace(sha) ? null : sha;
    }

    // The repository root at or above startDir, or null when startDir isn't inside one. Walks up, because
    // a Flowline project doesn't have to sit at the repository root — a repo can hold several, each in its
    // own folder — and every one of them is still legitimately "in a Git repo".
    //
    // Both shapes of .git count: a directory in an ordinary clone, and a FILE in a worktree or submodule,
    // where it holds a gitdir: pointer instead. Checking only for a directory rejects both of those.
    internal static string? FindRepositoryRoot(string startDir)
    {
        var dir = startDir;
        while (dir != null)
        {
            var gitPath = Path.Combine(dir, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        return null;
    }

    // Asks git rather than looking for a .git entry: a worktree or submodule .git FILE whose gitdir pointer
    // is stale, or a .git directory that's corrupt, exists on disk but isn't a usable repository — every
    // later git call would then fail as some confusing downstream symptom instead of as the missing
    // prerequisite it is. rev-parse discovers upward the same way FindRepositoryRoot walks up, so a project
    // in a repo subfolder still passes.
    static async Task<bool> IsUsableRepositoryAsync(string rootFolder, SubprocessCapture capture, CancellationToken cancellationToken)
    {
        // Guarded first: CliWrap throws Win32Exception for a missing working directory too, and that would
        // otherwise be reported as a missing git binary.
        if (!Directory.Exists(rootFolder)) return false;

        var cmd = Cli.Wrap("git")
                     .WithWorkingDirectory(rootFolder)
                     .WithArguments(args => args.Add("rev-parse").Add("--git-dir"))
                     .WithValidation(CommandResultValidation.None);
        try
        {
            var result = await capture.Apply(cmd, suppressErrors: true).ExecuteBufferedAsync(cancellationToken);
            return result.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Same failure and same exit code AssertGitInstalledAsync gives for a missing git binary.
            throw new FlowlineException(ExitCode.GeneralError, "Git isn't available. Install it from https://git-scm.com/.");
        }
    }

    public static async Task AssertGitRepoAsync(string rootFolder, SubprocessCapture capture, bool verbose = true, CancellationToken cancellationToken = default)
    {
        if (!await IsUsableRepositoryAsync(rootFolder, capture, cancellationToken))
            // Names the project so the demand for a repository is self-explaining. Reaching here means a
            // .flowline was found at rootFolder (or above it) and selected project mode, which can be a
            // surprise when the caller expected standalone from a bare artifact folder — a Flowline
            // project is not valid outside a repository, so this is the accurate failure either way.
            throw new FlowlineException(ExitCode.ConfigInvalid,
                $"No usable Git repo for the Flowline project at '{rootFolder}'. Run 'git init' or 'git clone' first, or run from outside that project to work standalone. A .git that's there but unreadable — a worktree or submodule pointer to a gitdir that moved — fails the same way.");

        AnsiConsole.Console.Info("You're in a Git repo");

        // Check if remote URL is configured
        (string? remoteName, string? remoteUrl) = await GetRemoteUrlAsync(capture, cancellationToken);
        if (!string.IsNullOrWhiteSpace(remoteUrl))
        {
            if (verbose)
            {
                AnsiConsole.MarkupLineInterpolated($"[dim]Remote URL: [link]{remoteUrl}[/] ({remoteName})[/]");
            }
        }
        else
        {
            AnsiConsole.Console.Warning("No remote configured — run 'git remote add <name> <url>' to set one up.");
        }
    }
}
