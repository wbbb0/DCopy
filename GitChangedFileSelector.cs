using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace directory_copy;

internal static class GitChangedFileSelector
{
    private static readonly TimeSpan GitCommandTimeout = TimeSpan.FromSeconds(30);

    public static async Task<IReadOnlyList<PackageInput>> CreatePackageInputsAsync(
        IReadOnlyList<string> rawPaths,
        CancellationToken cancellationToken = default)
    {
        var inputs = new List<PackageInput>();
        var repoChanges = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in rawPaths)
        {
            var fullPath = Path.GetFullPath(rawPath);
            var isDirectory = Directory.Exists(fullPath);
            var isFile = File.Exists(fullPath);

            if (!isDirectory && !isFile)
            {
                throw new FileNotFoundException($"路径不存在：{fullPath}", fullPath);
            }

            var gitSearchPath = isDirectory ? fullPath : Path.GetDirectoryName(fullPath);
            if (string.IsNullOrWhiteSpace(gitSearchPath))
            {
                throw new InvalidOperationException($"无法判断 Git 搜索路径：{fullPath}");
            }

            var gitRoot = await FindGitRootAsync(gitSearchPath, cancellationToken);
            if (gitRoot is null)
            {
                throw new InvalidOperationException($"未找到 Git 项目根：{fullPath}");
            }

            if (!repoChanges.TryGetValue(gitRoot, out var changedFiles))
            {
                changedFiles = await GetChangedFilesAsync(gitRoot, cancellationToken);
                repoChanges.Add(gitRoot, changedFiles);
            }

            if (isDirectory)
            {
                var selectedFiles = changedFiles
                    .Where(path => IsPathInsideDirectory(path, fullPath))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (selectedFiles.Count > 0)
                {
                    inputs.Add(PackageInput.FromDirectory(fullPath, selectedFiles));
                }
            }
            else if (changedFiles.Contains(fullPath))
            {
                inputs.Add(PackageInput.FromPath(fullPath));
            }
        }

        if (inputs.Count == 0)
        {
            throw new InvalidOperationException("所选路径下没有 Git 修改或未跟踪文件");
        }

        return inputs;
    }

    private static async Task<string?> FindGitRootAsync(string startPath, CancellationToken cancellationToken)
    {
        var result = await RunGitAsync(startPath, ["rev-parse", "--show-toplevel"], cancellationToken);
        if (result.ExitCode != 0)
        {
            return null;
        }

        var path = result.Output.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return Path.GetFullPath(path);
    }

    private static async Task<HashSet<string>> GetChangedFilesAsync(
        string gitRoot,
        CancellationToken cancellationToken)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AddGitPaths(
            files,
            gitRoot,
            await RunGitAsync(gitRoot, ["diff", "--name-only", "-z"], cancellationToken));
        AddGitPaths(
            files,
            gitRoot,
            await RunGitAsync(gitRoot, ["diff", "--cached", "--name-only", "-z"], cancellationToken));
        AddGitPaths(
            files,
            gitRoot,
            await RunGitAsync(gitRoot, ["ls-files", "--others", "--exclude-standard", "-z"], cancellationToken));

        return files;
    }

    private static void AddGitPaths(HashSet<string> files, string gitRoot, GitResult result)
    {
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"Git 命令失败：{result.Error.Trim()}");
        }

        foreach (var relativePath in result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var normalizedRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
            var fullPath = Path.GetFullPath(Path.Combine(gitRoot, normalizedRelativePath));
            if (File.Exists(fullPath))
            {
                files.Add(fullPath);
            }
        }
    }

    private static async Task<GitResult> RunGitAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                throw new InvalidOperationException("无法启动 git");
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            using var timeoutSource = new CancellationTokenSource(GitCommandTimeout);
            using var waitSource = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeoutSource.Token);

            try
            {
                await process.WaitForExitAsync(waitSource.Token);
            }
            catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested
                                                     && !cancellationToken.IsCancellationRequested)
            {
                await TerminateProcessAsync(process, outputTask, errorTask);
                throw new TimeoutException(
                    $"Git 命令执行超过 {GitCommandTimeout.TotalSeconds:0} 秒：git {string.Join(' ', arguments)}");
            }
            catch (OperationCanceledException)
            {
                await TerminateProcessAsync(process, outputTask, errorTask);
                throw;
            }

            var output = await outputTask;
            var error = await errorTask;
            return new GitResult(process.ExitCode, output, error);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException("未找到 git 命令", ex);
        }
    }

    private static async Task TerminateProcessAsync(
        Process process,
        Task<string> outputTask,
        Task<string> errorTask)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }

        await process.WaitForExitAsync();
        await Task.WhenAll(outputTask, errorTask);
    }

    private static bool IsPathInsideDirectory(string path, string directory)
    {
        var relativePath = Path.GetRelativePath(directory, path);
        return relativePath != "."
            && !relativePath.StartsWith("..", StringComparison.Ordinal)
            && !Path.IsPathRooted(relativePath);
    }

    private sealed record GitResult(int ExitCode, string Output, string Error);
}
