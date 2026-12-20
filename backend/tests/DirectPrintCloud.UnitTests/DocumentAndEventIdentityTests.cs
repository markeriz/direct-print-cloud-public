using DirectPrintCloud.Api.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class CryptoIntegrityTests
{
    [TestMethod]
    public async Task Sha256HexAsync_ReturnsExpectedStreamHash()
    {
        await using var stream = new MemoryStream("test-document"u8.ToArray());

        var hash = await CryptoHelper.Sha256HexAsync(stream);

        Assert.AreEqual(CryptoHelper.Sha256Hex("test-document"), hash);
    }

    [TestMethod]
    public async Task Sha256HexAsync_DetectsChangedStreamContent()
    {
        await using var stream = new MemoryStream("changed-document"u8.ToArray());

        var hash = await CryptoHelper.Sha256HexAsync(stream);

        Assert.AreNotEqual(CryptoHelper.Sha256Hex("original-document"), hash);
    }

    [TestMethod]
    public void EventIdentity_IncludesLeaseAndVersion()
    {
        var org = Guid.NewGuid();
        var agent = Guid.NewGuid();
        var job = Guid.NewGuid();
        var leaseA = Guid.NewGuid();
        var leaseB = Guid.NewGuid();
        var attemptId = Guid.NewGuid();

        var first = CryptoHelper.EventIdentitySha256(
            org, agent, job, leaseA, attemptId, "event-1", "DOWNLOADING", "DOWNLOADING");
        var second = CryptoHelper.EventIdentitySha256(
            org, agent, job, leaseB, attemptId, "event-1", "DOWNLOADING", "DOWNLOADING");
        var third = CryptoHelper.EventIdentitySha256(
            org, agent, job, leaseA, Guid.NewGuid(), "event-1", "DOWNLOADING", "DOWNLOADING");

        Assert.AreNotEqual(first, second);
        Assert.AreNotEqual(first, third);
    }

    [TestMethod]
    public void EventIdentity_IsDeterministicAndVersioned()
    {
        var org = Guid.NewGuid();
        var agent = Guid.NewGuid();
        var job = Guid.NewGuid();
        var lease = Guid.NewGuid();
        var attemptId = Guid.NewGuid();

        var first = CryptoHelper.EventIdentitySha256(
            org, agent, job, lease, attemptId, "event-2", "PREPARED", "PREPARED");
        var second = CryptoHelper.EventIdentitySha256(
            org, agent, job, lease, attemptId, "event-2", "PREPARED", "PREPARED");

        Assert.AreEqual(first, second);
    }

    [TestMethod]
    public async Task RealFileStorage_OpenVerified_ReturnsSameValidatedBytes()
    {
        var root = Path.Combine(Path.GetTempPath(), "directprintcloud-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var relative = "documents/test.pdf";
        var full = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var bytes = "verified-pdf"u8.ToArray();
        await File.WriteAllBytesAsync(full, bytes);

        try
        {
            var service = new DirectPrintCloud.Api.Services.DocumentStorageService();
            await using var stream = await service.OpenVerifiedAsync(
                root + Path.DirectorySeparatorChar, relative, bytes.LongLength, DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(bytes),
                CancellationToken.None);
            Assert.IsNotNull(stream);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            CollectionAssert.AreEqual(bytes, memory.ToArray());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task RealFileStorage_RejectsCaseVariantSiblingOnCaseSensitiveFileSystem()
    {
        if (OperatingSystem.IsWindows())
            Assert.Inconclusive("The test requires case-sensitive filesystem paths.");

        var parent = Path.Combine(Path.GetTempPath(), "directprintcloud-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(parent, "storage");
        var sibling = Path.Combine(parent, "STORAGE");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(sibling);
        var bytes = "outside-document"u8.ToArray();
        await File.WriteAllBytesAsync(Path.Combine(sibling, "secret.pdf"), bytes);

        try
        {
            var service = new DirectPrintCloud.Api.Services.DocumentStorageService();
            await using var stream = await service.OpenVerifiedAsync(
                root, Path.Combine("..", "STORAGE", "secret.pdf"), bytes.LongLength,
                CryptoHelper.Sha256Hex(bytes), CancellationToken.None);
            Assert.IsNull(stream);
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    [TestMethod]
    public async Task RealFileStorage_CancellationReleasesOpenedFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "directprintcloud-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var bytes = "verified-pdf"u8.ToArray();
        var path = Path.Combine(root, "test.pdf");
        await File.WriteAllBytesAsync(path, bytes);

        try
        {
            var service = new DirectPrintCloud.Api.Services.DocumentStorageService();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            OperationCanceledException? cancellationException = null;
            try
            {
                await service.OpenVerifiedAsync(
                    root, "test.pdf", bytes.LongLength, CryptoHelper.Sha256Hex(bytes), cancellation.Token);
            }
            catch (OperationCanceledException exception)
            {
                cancellationException = exception;
            }
            Assert.IsNotNull(cancellationException);

            await using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task RealFileStorage_LengthMismatchIsRejected()
    {
        var root = Path.Combine(Path.GetTempPath(), "directprintcloud-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var relative = "documents/test.pdf";
        var full = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, "actual"u8.ToArray());

        try
        {
            var service = new DirectPrintCloud.Api.Services.DocumentStorageService();
            await using var stream = await service.OpenVerifiedAsync(
                root, relative, 100, CryptoHelper.Sha256Hex("actual"), CancellationToken.None);
            Assert.IsNull(stream);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
