using DirectPrintCloud.Api.Security;

namespace DirectPrintCloud.Api.Services;

public interface IDocumentStorageService
{
    Task<DocumentStreamResult?> OpenVerifiedAsync(string rootPath, string storageKey,
        long expectedLength, string expectedSha256, CancellationToken cancellationToken);
}

public sealed class DocumentStorageService : IDocumentStorageService
{
    internal static string? ResolveContainedPath(string rootPath, string storageKey)
    {
        var fullRoot = Path.GetFullPath(rootPath);
        var path = Path.GetFullPath(Path.Combine(fullRoot, storageKey));
        var relativePath = Path.GetRelativePath(fullRoot, path);
        if (relativePath == "." || Path.IsPathRooted(relativePath) ||
            relativePath == ".." ||
            relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return null;

        return path;
    }

    public async Task<DocumentStreamResult?> OpenVerifiedAsync(string rootPath, string storageKey,
        long expectedLength, string expectedSha256, CancellationToken cancellationToken)
    {
        var path = ResolveContainedPath(rootPath, storageKey);
        if (path is null)
            return null;

        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var actualLength = stream.Length;
            if (actualLength != expectedLength)
                return null;

            var sha = await CryptoHelper.Sha256HexAsync(stream, cancellationToken);
            if (!string.Equals(sha, expectedSha256, StringComparison.OrdinalIgnoreCase))
                return null;

            stream.Position = 0;
            var result = new DocumentStreamResult(stream);
            stream = null;
            return result;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        finally
        {
            if (stream is not null)
                await stream.DisposeAsync();
        }
    }
}
