using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Utilities;

namespace Drawing.Testing;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class RawPixelUtilityTests
{
    // Array.MaxLength is 2,147,483,591 on every target: the most pixels is a quarter of it, rounded down
    [TestCase(536_870_897, 1, 2_147_483_588)]
    [TestCase(1, 536_870_897, 2_147_483_588)]
    [TestCase(23_170, 23_170, 2_147_395_600)]
    [TestCase(1, 1, 4)]
    public void RequiredLength_Up_To_The_Largest_Array(int width, int height, int expected)
        => Assert.That(RawPixelUtility.RequiredLength(new ImageSize(width, height)), Is.EqualTo(expected));

    [TestCase(536_870_898, 1)]
    [TestCase(1, 536_870_898)]
    [TestCase(23_171, 23_171)]
    public void RequiredLength_One_Pixel_Past_The_Largest_Array_Is_Refused(int width, int height)
    {
        var ex = Assert.Throws<ArgumentException>(() => RawPixelUtility.RequiredLength(new ImageSize(width, height)));
        Assert.That(ex!.ParamName, Is.EqualTo("size"));
    }

    [Test]
    public void The_Message_Reads_The_Same_In_Every_Culture()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("nl-BE");
            var ex = Assert.Throws<ArgumentException>(() => RawPixelUtility.EnsureLength(new byte[4_194_328], new ImageSize(3, 2)));
            Assert.That(ex!.Message, Does.Contain("4,194,328 were given"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }
}
