using ProcureFlow.Application.Common;
using ProcureFlow.Domain.Common;

namespace ProcureFlow.Infrastructure.Files;

/// <summary>Keeps uploads under random names in a private folder. Nothing here is served directly.</summary>
public sealed class LocalFileStore(string root) : IFileStore
{
    public async Task<string> SaveAsync(byte[] content, CancellationToken ct)
    {
        var name = Guid.NewGuid().ToString("N");
        var key = $"{name[..2]}/{name}";
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content, ct);
        return key;
    }

    public Task<Stream> OpenAsync(string storageKey, CancellationToken ct)
    {
        var path = Resolve(storageKey);
        if (!File.Exists(path)) throw Fail.NotFound("File");
        return Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));
    }

    public Task DeleteAsync(string storageKey, CancellationToken ct)
    {
        File.Delete(Resolve(storageKey));
        return Task.CompletedTask;
    }

    private string Resolve(string key)
    {
        var path = Path.GetFullPath(Path.Combine(root, key));
        if (!path.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Storage key points outside the attachment folder.");
        return path;
    }
}
