using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using DirectPrintCloud.WindowsCredentialStore;

if (args.Length < 4)
{
    return 2;
}

var mode = args[0];
var directory = args[1];
var sid = args[2];
var primary = args[3];
var store = new WindowsCredentialFileStore(
    new WindowsCredentialFileStoreOptions(directory, primary, sid));

switch (mode)
{
    case "hold":
    {
        await using var session = await store.OpenSessionAsync();
        using var ready = EventWaitHandle.OpenExisting(args[4]);
        using var release = EventWaitHandle.OpenExisting(args[5]);
        ready.Set();
        return release.WaitOne(TimeSpan.FromSeconds(30)) ? 0 : 10;
    }
    case "write":
    {
        await using var session = await store.OpenSessionAsync();
        var value = Encoding.UTF8.GetBytes(args[4]);
        await session.RecoverAtomicWriteAsync(primary);
        var existing = await session.ReadAsync(primary);
        if (existing is null)
        {
            await session.CreateAsync(primary, value);
        }
        else
        {
            CryptographicOperations.ZeroMemory(existing);
            await session.ReplaceAsync(primary, value, preserveBackup: false);
        }

        CryptographicOperations.ZeroMemory(value);
        return 0;
    }
    case "write-signaled":
    {
        using var started = EventWaitHandle.OpenExisting(args[4]);
        using var completed = EventWaitHandle.OpenExisting(args[5]);
        started.Set();
        await using var session = await store.OpenSessionAsync();
        var value = Encoding.UTF8.GetBytes(args[6]);
        await session.RecoverAtomicWriteAsync(primary);
        var existing = await session.ReadAsync(primary);
        if (existing is null)
        {
            await session.CreateAsync(primary, value);
        }
        else
        {
            CryptographicOperations.ZeroMemory(existing);
            await session.ReplaceAsync(primary, value, preserveBackup: false);
        }

        CryptographicOperations.ZeroMemory(value);
        completed.Set();
        return 0;
    }
    case "write-gated":
    {
        using var started = EventWaitHandle.OpenExisting(args[4]);
        using var gate = EventWaitHandle.OpenExisting(args[5]);
        using var completed = EventWaitHandle.OpenExisting(args[6]);
        started.Set();
        if (!gate.WaitOne(TimeSpan.FromSeconds(10)))
        {
            return 13;
        }

        await using var session = await store.OpenSessionAsync();
        var value = Encoding.UTF8.GetBytes(args[7]);
        await session.RecoverAtomicWriteAsync(primary);
        var existing = await session.ReadAsync(primary);
        if (existing is null)
        {
            await session.CreateAsync(primary, value);
        }
        else
        {
            CryptographicOperations.ZeroMemory(existing);
            await session.ReplaceAsync(primary, value, preserveBackup: false);
        }

        CryptographicOperations.ZeroMemory(value);
        completed.Set();
        return 0;
    }
    case "recover-hash":
    {
        await using var session = await store.OpenSessionAsync();
        await session.RecoverAtomicWriteAsync(primary);
        var value = await session.ReadAsync(primary);
        if (value is null)
        {
            return 11;
        }

        var hash = Convert.ToHexString(SHA256.HashData(value));
        CryptographicOperations.ZeroMemory(value);
        await File.WriteAllTextAsync(args[4], hash);
        return 0;
    }
    case "interrupted-replace":
    {
        using var ready = EventWaitHandle.OpenExisting(args[5]);
        using var continueEvent = EventWaitHandle.OpenExisting(args[6]);
        var point = Enum.Parse<WindowsCredentialStoreFaultPoint>(args[4], ignoreCase: true);
        var options = new WindowsCredentialFileStoreOptions(directory, primary, sid);
        var faultingStore = new WindowsCredentialFileStore(options, reached =>
        {
            if (reached != point)
            {
                return;
            }

            ready.Set();
            if (!continueEvent.WaitOne(TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException("Test synchronization timed out.");
            }
        });

        await using var session = await faultingStore.OpenSessionAsync();
        var replacement = Encoding.UTF8.GetBytes(args[7]);
        await session.ReplaceAsync(primary, replacement, preserveBackup: true);
        CryptographicOperations.ZeroMemory(replacement);
        return 0;
    }
    default:
        return 12;
}
