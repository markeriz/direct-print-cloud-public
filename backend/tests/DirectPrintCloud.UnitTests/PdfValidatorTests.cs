using DirectPrintCloud.Api.Controllers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Text;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class PdfValidatorTests
{
    [TestMethod]
    public void Rejects_TextFile()
    {
        var data = Encoding.ASCII.GetBytes("not a pdf");
        Assert.IsFalse(PdfValidator.IsValid(data, out _, out _));
    }

    [TestMethod]
    public void Accepts_MinimalPdfMarkers()
    {
        var data = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\n%%EOF");
        Assert.IsTrue(PdfValidator.IsValid(data, out _, out _));
    }

    [TestMethod]
    public void Rejects_EncryptedPdf()
    {
        var data = Encoding.ASCII.GetBytes("%PDF-1.7\n/Encrypt\n%%EOF");
        Assert.IsFalse(PdfValidator.IsValid(data, out _, out _));
    }
}
