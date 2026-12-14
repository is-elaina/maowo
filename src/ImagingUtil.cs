using System.IO;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace CatNest
{
    public static class ImagingUtil
    {
        public static Drawing.Bitmap LoadDrawingBitmap(string path)
        {
            try
            {
                return new Drawing.Bitmap(path);
            }
            catch
            {
                using (FileStream input = File.OpenRead(path))
                {
                    BitmapDecoder decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    BmpBitmapEncoder encoder = new BmpBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(decoder.Frames[0]));
                    using (MemoryStream memory = new MemoryStream())
                    {
                        encoder.Save(memory);
                        memory.Position = 0;
                        return new Drawing.Bitmap(memory);
                    }
                }
            }
        }
    }
}
