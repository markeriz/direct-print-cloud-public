using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class PrinterConfigurationTests
{
    [TestMethod]
    public void UpdateConfiguration_PersistsFieldsAndEnablesPrinter()
    {
        var printer = CreatePrinter();
        var agentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        printer.UpdateConfiguration("  Office Printer  ", "  First floor  ", agentId, "  printer-02  ", true, now);

        Assert.AreEqual("Office Printer", printer.Name);
        Assert.AreEqual("First floor", printer.Description);
        Assert.AreEqual(agentId, printer.AgentId);
        Assert.AreEqual("printer-02", printer.ExternalPrinterIdentifier);
        Assert.IsTrue(printer.IsActive);
        Assert.AreEqual(ApprovalStatus.AppApproved, printer.ApprovalStatus);
        Assert.AreEqual(now, printer.LastSeenAtUtc);
    }

    [TestMethod]
    public void UpdateConfiguration_PersistsFieldsAndDisablesPrinter()
    {
        var printer = CreatePrinter();
        var now = DateTimeOffset.UtcNow;

        printer.UpdateConfiguration("Printer", null, null, null, false, now);

        Assert.AreEqual("Printer", printer.Name);
        Assert.IsNull(printer.Description);
        Assert.IsNull(printer.AgentId);
        Assert.IsNull(printer.ExternalPrinterIdentifier);
        Assert.IsFalse(printer.IsActive);
        Assert.AreEqual(ApprovalStatus.Disabled, printer.ApprovalStatus);
        Assert.AreEqual(now, printer.UpdatedAtUtc);
    }

    private static Printer CreatePrinter()
    {
        return new Printer(Guid.NewGuid(), Guid.NewGuid(), "Original", null, null, null);
    }
}
