using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ZstdSharp;

namespace directory_copy;

internal static class DcopyPackageBuilder
{
    private const int CompressionLevel = 22;
    private const int EncodedLineLength = 1024;

    public static DcopyPackage Create(IReadOnlyList<string> rawPaths, int chunkCharLimit)
    {
        var inputs = rawPaths
            .Select(path => Path.GetFullPath(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(PackageInput.FromPath)
            .ToList();

        return Create(inputs, chunkCharLimit);
    }

    public static DcopyPackage Create(IReadOnlyList<PackageInput> inputs, int chunkCharLimit)
    {
        if (chunkCharLimit < 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkCharLimit), "分片大小过小");
        }

        if (inputs.Count == 0)
        {
            throw new InvalidOperationException("没有可用路径");
        }

        ValidateTopLevelNames(inputs);

        using var tarStream = new MemoryStream();
        using (var writer = new TarWriter(tarStream, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var input in inputs)
            {
                WriteInput(writer, input);
            }
        }

        var tarBytes = tarStream.ToArray();
        byte[] compressedBytes;
        using (var compressor = new Compressor(CompressionLevel))
        {
            compressedBytes = compressor.Wrap(tarBytes).ToArray();
        }

        var encoded = Convert.ToBase64String(compressedBytes);
        var id = Guid.NewGuid().ToString("N");
        var archiveSha256 = Sha256Hex(compressedBytes);
        var packageName = CreatePackageName(inputs);
        var createdUtc = DateTimeOffset.UtcNow;
        var total = Math.Max(1, (int)Math.Ceiling(encoded.Length / (double)chunkCharLimit));
        var chunks = new List<DcopyChunk>(total);

        for (var i = 0; i < total; i++)
        {
            var start = i * chunkCharLimit;
            var length = Math.Min(chunkCharLimit, encoded.Length - start);
            var body = encoded.Substring(start, length);
            var chunkSha256 = Sha256Hex(Encoding.UTF8.GetBytes(body));
            var index = i + 1;
            var payload = BuildPayload(
                id,
                packageName,
                index,
                total,
                encoded.Length,
                body.Length,
                chunkSha256,
                archiveSha256,
                createdUtc,
                body);

            chunks.Add(new DcopyChunk(index, total, body.Length, chunkSha256, payload));
        }

        return new DcopyPackage(
            id,
            packageName,
            tarBytes.LongLength,
            compressedBytes.LongLength,
            encoded.Length,
            chunks);
    }

    private static void ValidateTopLevelNames(IReadOnlyList<PackageInput> inputs)
    {
        var duplicates = inputs
            .GroupBy(input => input.TopLevelName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        if (duplicates.Count > 0)
        {
            throw new InvalidOperationException($"顶层名称重复：{string.Join(", ", duplicates)}");
        }
    }

    private static string CreatePackageName(IReadOnlyList<PackageInput> inputs)
    {
        if (inputs.Count == 1)
        {
            return CleanHeaderValue(inputs[0].TopLevelName);
        }

        return $"dcopy-{DateTimeOffset.Now:yyyyMMdd-HHmmss}";
    }

    private static void WriteInput(TarWriter writer, PackageInput input)
    {
        if (input.IsDirectory)
        {
            var root = new DirectoryInfo(input.FullPath);
            WriteDirectoryEntry(writer, input.TopLevelName, root.LastWriteTimeUtc);

            if (input.IncludedFilePaths is not null)
            {
                WriteIncludedFiles(writer, input, root);
                return;
            }

            foreach (var path in EnumerateChildren(root.FullName))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException($"暂不支持符号链接或重解析点：{path}");
                }

                var relativePath = Path.GetRelativePath(root.FullName, path);
                var entryName = NormalizeTarPath($"{input.TopLevelName}/{relativePath}");

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    WriteDirectoryEntry(writer, entryName, Directory.GetLastWriteTimeUtc(path));
                }
                else
                {
                    WriteFileEntry(writer, path, entryName);
                }
            }
        }
        else
        {
            WriteFileEntry(writer, input.FullPath, NormalizeTarPath(input.TopLevelName));
        }
    }

    private static IEnumerable<string> EnumerateChildren(string directory)
    {
        foreach (var child in Directory.EnumerateFileSystemEntries(directory))
        {
            yield return child;

            var attributes = File.GetAttributes(child);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                foreach (var nested in EnumerateChildren(child))
                {
                    yield return nested;
                }
            }
        }
    }

    private static void WriteIncludedFiles(TarWriter writer, PackageInput input, DirectoryInfo root)
    {
        var writtenDirectories = new HashSet<string>(StringComparer.Ordinal);

        foreach (var filePath in input.IncludedFilePaths!.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var relativePath = Path.GetRelativePath(root.FullName, filePath);
            EnsureSafeRelativePath(relativePath, filePath);

            var relativeDirectory = Path.GetDirectoryName(relativePath);
            if (!string.IsNullOrWhiteSpace(relativeDirectory))
            {
                WriteParentDirectories(writer, root.FullName, input.TopLevelName, relativeDirectory, writtenDirectories);
            }

            WriteFileEntry(writer, filePath, NormalizeTarPath($"{input.TopLevelName}/{relativePath}"));
        }
    }

    private static void WriteParentDirectories(
        TarWriter writer,
        string rootPath,
        string topLevelName,
        string relativeDirectory,
        HashSet<string> writtenDirectories)
    {
        var parts = relativeDirectory
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .ToList();

        var current = string.Empty;
        foreach (var part in parts)
        {
            current = string.IsNullOrEmpty(current) ? part : Path.Combine(current, part);
            var tarDirectory = NormalizeTarPath($"{topLevelName}/{current}");
            if (!writtenDirectories.Add(tarDirectory))
            {
                continue;
            }

            var actualDirectory = Path.Combine(rootPath, current);
            var lastWriteTimeUtc = Directory.Exists(actualDirectory)
                ? Directory.GetLastWriteTimeUtc(actualDirectory)
                : DateTime.UtcNow;
            WriteDirectoryEntry(writer, tarDirectory, lastWriteTimeUtc);
        }
    }

    private static void WriteDirectoryEntry(TarWriter writer, string entryName, DateTime lastWriteTimeUtc)
    {
        var normalizedName = NormalizeTarPath(entryName).TrimEnd('/') + "/";
        var entry = new PaxTarEntry(TarEntryType.Directory, normalizedName)
        {
            ModificationTime = new DateTimeOffset(lastWriteTimeUtc, TimeSpan.Zero),
            Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                   UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                   UnixFileMode.OtherRead | UnixFileMode.OtherExecute
        };

        writer.WriteEntry(entry);
    }

    private static void WriteFileEntry(TarWriter writer, string filePath, string entryName)
    {
        var normalizedName = NormalizeTarPath(entryName);
        var fileInfo = new FileInfo(filePath);
        using var fileStream = new FileStream(fileInfo.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        var entry = new PaxTarEntry(TarEntryType.RegularFile, normalizedName)
        {
            DataStream = fileStream,
            ModificationTime = new DateTimeOffset(fileInfo.LastWriteTimeUtc, TimeSpan.Zero),
            Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite |
                   UnixFileMode.GroupRead |
                   UnixFileMode.OtherRead
        };

        writer.WriteEntry(entry);
    }

    private static string NormalizeTarPath(string value)
    {
        var normalized = value.Replace('\\', '/');
        if (normalized.Contains('\r') || normalized.Contains('\n'))
        {
            throw new InvalidOperationException($"路径中包含换行，无法安全打包：{value}");
        }

        if (Path.IsPathRooted(normalized) || normalized.StartsWith("../", StringComparison.Ordinal) || normalized.Contains("/../", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"路径无法安全写入归档：{value}");
        }

        return normalized;
    }

    private static void EnsureSafeRelativePath(string relativePath, string originalPath)
    {
        if (Path.IsPathRooted(relativePath)
            || relativePath == ".."
            || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"路径不在所选目录内：{originalPath}");
        }
    }

    private static string BuildPayload(
        string id,
        string name,
        int index,
        int total,
        int encodedLength,
        int chunkLength,
        string chunkSha256,
        string archiveSha256,
        DateTimeOffset createdUtc,
        string body)
    {
        var builder = new StringBuilder()
            .AppendLine("DCOPY2 chunk")
            .AppendLine($"id: {id}")
            .AppendLine($"name: {CleanHeaderValue(name)}")
            .AppendLine($"index: {index.ToString(CultureInfo.InvariantCulture)}")
            .AppendLine($"total: {total.ToString(CultureInfo.InvariantCulture)}")
            .AppendLine("codec: tar.zstd.base64")
            .AppendLine($"encoded-length: {encodedLength.ToString(CultureInfo.InvariantCulture)}")
            .AppendLine($"chunk-length: {chunkLength.ToString(CultureInfo.InvariantCulture)}")
            .AppendLine($"chunk-sha256: {chunkSha256}")
            .AppendLine($"archive-sha256: {archiveSha256}")
            .AppendLine($"created-utc: {createdUtc:O}")
            .AppendLine("---");

        for (var i = 0; i < body.Length; i += EncodedLineLength)
        {
            var length = Math.Min(EncodedLineLength, body.Length - i);
            builder.Append(body.AsSpan(i, length)).AppendLine();
        }

        return builder.ToString().TrimEnd('\n');
    }

    private static string CleanHeaderValue(string value)
    {
        return value.Replace('\r', ' ').Replace('\n', ' ');
    }

    private static string Sha256Hex(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}

internal sealed record PackageInput(
    string FullPath,
    string TopLevelName,
    bool IsDirectory,
    IReadOnlyList<string>? IncludedFilePaths = null)
{
    public static PackageInput FromPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (File.Exists(fullPath))
        {
            return new PackageInput(fullPath, GetTopLevelName(fullPath), IsDirectory: false);
        }

        if (Directory.Exists(fullPath))
        {
            return new PackageInput(fullPath, GetTopLevelName(fullPath), IsDirectory: true);
        }

        throw new FileNotFoundException($"路径不存在：{fullPath}", fullPath);
    }

    public static PackageInput FromDirectory(string path, IReadOnlyList<string> includedFilePaths)
    {
        var fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"目录不存在：{fullPath}");
        }

        var files = includedFilePaths
            .Select(filePath => Path.GetFullPath(filePath))
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new PackageInput(fullPath, GetTopLevelName(fullPath), IsDirectory: true, files);
    }

    private static string GetTopLevelName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException($"不支持直接打包磁盘根目录：{path}");
        }

        if (name.Contains('\r') || name.Contains('\n'))
        {
            throw new InvalidOperationException($"路径名中包含换行，无法安全打包：{path}");
        }

        return name;
    }
}

internal sealed record DcopyPackage(
    string Id,
    string Name,
    long TarBytes,
    long CompressedBytes,
    int EncodedLength,
    IReadOnlyList<DcopyChunk> Chunks);

internal sealed record DcopyChunk(
    int Index,
    int Total,
    int BodyLength,
    string ChunkSha256,
    string Payload);
