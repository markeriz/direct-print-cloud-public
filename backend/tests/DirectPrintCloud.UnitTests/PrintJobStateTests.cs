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
        Assert.IsNotNull(job.ActiveAttemptId);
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

    [TestMethod]
    public void ValidLease_IsAcceptedAndExpiredLeaseIsRejected()
    {
        var job = CreateJob();
        var leaseId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Assert.IsTrue(job.Claim(leaseId, agentId, now.AddMinutes(10), now));
        Assert.IsTrue(job.HasValidLease(leaseId, agentId, now.AddMinutes(1)));
        Assert.IsFalse(job.HasValidLease(leaseId, agentId, now.AddMinutes(11)));
        Assert.IsFalse(job.HasValidLease(Guid.NewGuid(), agentId, now));
        Assert.IsFalse(job.HasValidLease(leaseId, Guid.NewGuid(), now));
    }

    [TestMethod]
    public void AttemptLease_RequiresMatchingAttemptLeaseAndAgent()
    {
        var job = CreateJob();
        var leaseId = Guid.NewGuid();
        var attemptId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Assert.IsTrue(job.Claim(leaseId, attemptId, agentId, now.AddMinutes(10), now));
        Assert.IsTrue(job.HasValidAttemptLease(attemptId, leaseId, agentId, now));
        Assert.IsFalse(job.HasValidAttemptLease(Guid.NewGuid(), leaseId, agentId, now));
        Assert.IsFalse(job.HasValidAttemptLease(attemptId, Guid.NewGuid(), agentId, now));
        Assert.IsFalse(job.HasValidAttemptLease(attemptId, leaseId, Guid.NewGuid(), now));
    }

    [TestMethod]
    public void SafeLeaseExpiry_RequeuesAndClearsOwnership()
    {
        var job = CreateJob();
        var now = DateTimeOffset.UtcNow;
        Assert.IsTrue(job.Claim(Guid.NewGuid(), Guid.NewGuid(), now.AddMinutes(10), now));
        Assert.IsTrue(job.RequeueAfterSafeLeaseExpiry(now.AddMinutes(11)));
        Assert.AreEqual(PrintJobStatus.Queued, job.Status);
        Assert.IsNull(job.LeaseId);
        Assert.IsNull(job.AssignedAgentId);
        Assert.IsNull(job.LeaseExpiresAtUtc);
        Assert.IsNull(job.ActiveAttemptId);

        var firstAttemptId = Guid.NewGuid();
        var secondAttemptId = Guid.NewGuid();
        Assert.IsTrue(job.Claim(Guid.NewGuid(), firstAttemptId, Guid.NewGuid(), now.AddMinutes(20), now));
        Assert.IsTrue(job.RequeueAfterSafeLeaseExpiry(now.AddMinutes(21)));
        Assert.IsTrue(job.Claim(Guid.NewGuid(), secondAttemptId, Guid.NewGuid(), now.AddMinutes(30), now));
        Assert.AreNotEqual(firstAttemptId, job.ActiveAttemptId);
    }

    [TestMethod]
    public void SubmissionLeaseExpiry_MarksAmbiguousJobUnknown()
    {
        var job = CreateJob();
        var now = DateTimeOffset.UtcNow;
        job.Claim(Guid.NewGuid(), Guid.NewGuid(), now.AddMinutes(10), now);
        job.TransitionTo(PrintJobStatus.Downloading, now);
        job.TransitionTo(PrintJobStatus.Prepared, now);
        job.TransitionTo(PrintJobStatus.Submitting, now);

        Assert.IsTrue(job.MarkAmbiguousSubmissionUnknown(now.AddMinutes(11)));
        Assert.AreEqual(PrintJobStatus.Unknown, job.Status);
        Assert.IsNull(job.LeaseId);
        Assert.IsNotNull(job.ActiveAttemptId);
        Assert.IsFalse(job.Claim(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), now.AddMinutes(30), now));
    }

    [TestMethod]
    public void RenewLease_IsRejectedAfterSubmissionStarts()
    {
        var job = CreateJob();
        var leaseId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        job.Claim(leaseId, agentId, now.AddMinutes(10), now);
        job.TransitionTo(PrintJobStatus.Downloading, now);
        job.TransitionTo(PrintJobStatus.Prepared, now);
        job.TransitionTo(PrintJobStatus.Submitting, now);
        Assert.IsFalse(job.RenewLease(leaseId, agentId, now.AddMinutes(20), now));
    }

    private static PrintJob CreateJob()
    {
        return new PrintJob(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "idem-1", 1, "A4", "Portrait", "Mono", "None", 100, DateTimeOffset.UtcNow.AddHours(1));
    }
}
