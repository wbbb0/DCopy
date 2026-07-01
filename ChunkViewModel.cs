using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace directory_copy;

public sealed class ChunkViewModel : INotifyPropertyChanged
{
    private bool _copied;

    internal ChunkViewModel(DcopyChunk chunk, string packageName)
    {
        Chunk = chunk;
        PackageName = packageName;
    }

    internal DcopyChunk Chunk { get; }

    public string PackageName { get; }

    public string Payload => Chunk.Payload;

    public bool Copied
    {
        get => _copied;
        private set
        {
            if (_copied == value)
            {
                return;
            }

            _copied = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CopyButtonText));
        }
    }

    public string IndexText => $"{Chunk.Index}/{Chunk.Total}";

    public string Title => Chunk.Total == 1 ? $"{PackageName} · 完整包" : $"{PackageName} · 分片 {Chunk.Index}";

    public string Detail => $"{FormatBytes(Chunk.Payload.Length)} 文本 · chunk sha256 {Chunk.ChunkSha256[..12]}";

    public string CopyButtonText => Copied ? "已复制" : "复制";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void MarkCopied()
    {
        Copied = true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} {units[unit]}" : $"{value:0.##} {units[unit]}";
    }
}
