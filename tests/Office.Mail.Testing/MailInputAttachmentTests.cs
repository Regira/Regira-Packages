using Regira.Office.Mail.Web;

namespace Office.Mail.Testing;

// An attachment name a client sends is a file name, never a path
[TestFixture]
public class MailInputAttachmentTests
{
    [TestCase("report.pdf", "report.pdf")]
    [TestCase("..\\..\\startup\\evil.bat", "evil.bat")]
    [TestCase("../", "attachment")]
    public void An_Attachment_Name_Is_A_File_Name(string name, string expected)
    {
        var input = new MailInput
        {
            From = new MailInput.Address { Email = "from@example.com" },
            Attachments = [new MailInput.Attachment { FileName = name, Bytes = [1] }]
        };

        var message = input.ToMessageObject();

        Assert.That(message.Attachments!.Single().FileName, Is.EqualTo(expected));
    }
}
