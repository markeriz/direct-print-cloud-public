using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class PrintJobStateTests
{
    [TestMethod]
    public void Claim_QueuesJobAndOwnsLease()
    {
        var job = CreateJob();
        var leaseId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        Assert.IsTrue(job.Claim(leaseId, agentId, DateTimeOffset.UtcNow.AddMinutes(10), DateTimeOffset.UtcNow));
        Assert.AreEqual(PrintJobStatus.Claimed, job.Status);
        Assert.AreEqual(leaseId, job.LeaseId);
        Assert.AreEqual(1, job.AttemptCount);
    }

    [TestMethod]
    public void Cancel_IsRejectedOnceSubmitting()
    {
        var job = CreateJob();
        job.Claim(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(10), DateTimeOffset.UtcNow);
        Assert.IsTrue(job.TransitionTo(PrintJobStatus.Downloading, DateTimeOffset.UtcNow));
        Assert.IsTrue(job.TransitionTo(PrintJobStatus.Prepared, DateTimeOffset.UtcNow));
        Assert.IsTrue(job.TransitionTo(PrintJobStatus.Submitting, DateTimeOffset.UtcNow));
        Assert.IsFalse(job.Cancel(DateTimeOffset.UtcNow));
    }

    [TestMethod]
    public void InvalidTransition_IsRejected()
    {
        var job = CreateJob();
        Assert.IsFalse(job.TransitionTo(PrintJobStatus.SpoolerCompleted, DateTimeOffset.UtcNow));
    }

    private static PrintJob CreateJob()
    {
        return new PrintJob(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "idem-1", 1, "A4", "Portrait", "Mono", "None", 100, DateTimeOffset.UtcNow.AddHours(1));
    }
}
