using System.Text;
using Regira.IO.Utilities;

namespace Common.Testing.Utilities;

[TestFixture]
public class FileUtilityEncodingTests
{
    [TestCase(new byte[] { 0xef, 0xbb, 0xbf, 0x61 }, "utf-8")]
    [TestCase(new byte[] { 0xff, 0xfe, 0x61, 0x00 }, "utf-16")]
    [TestCase(new byte[] { 0xfe, 0xff, 0x00, 0x61 }, "utf-16BE")]
    public void GetEncoding_Reads_The_Byte_Order_Mark(byte[] bytes, string expected)
        => Assert.That(bytes.GetEncoding().WebName, Is.EqualTo(expected).IgnoreCase);

    [TestCase("")]
    [TestCase("a")]
    [TestCase("ab")]
    [TestCase("+/v8 is text")]
    public void GetEncoding_Without_A_Byte_Order_Mark_Is_The_Default(string text)
        => Assert.That(Encoding.ASCII.GetBytes(text).GetEncoding(), Is.EqualTo(Encoding.Default));
}
