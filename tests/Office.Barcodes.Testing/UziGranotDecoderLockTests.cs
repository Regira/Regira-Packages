using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using QRCodeDecoderLibrary;

namespace Office.Barcodes.Testing;

[TestFixture]
public class UziGranotDecoderLockTests
{
    // a bottom-up bitmap (negative stride) is refused by the decoder: the bitmap is unlocked again all the same
    [Test]
    public void A_Bottom_Up_Bitmap_Is_Refused_And_Left_Unlocked()
    {
        const int width = 8, height = 8, stride = 24;
        var buffer = Marshal.AllocHGlobal(stride * height);
        try
        {
            using var bitmap = new Bitmap(width, height, -stride, PixelFormat.Format24bppRgb, buffer + stride * (height - 1));
            Assume.That(bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb) is var probe && probe.Stride < 0);
            bitmap.UnlockBits(probe);

            Assert.That(new QRDecoder().ImageDecoder(bitmap), Is.Null);

            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            bitmap.UnlockBits(data);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
