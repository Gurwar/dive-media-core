using System;
using System.Threading;

namespace Media.Avc
{
    public static class Yuv420Converter
    {
        /// <summary>Cropped RGBA8 output. bottomUp=true is suitable for Unity Texture2D uploads.</summary>
        public static byte[] ToRgba(DecodedPicture picture, bool bottomUp = false, CancellationToken cancellation = default(CancellationToken))
        {
            if (picture == null) throw new ArgumentNullException(nameof(picture));
            double kr, kb;
            switch (picture.MatrixCoefficients)
            {
                case 1: kr = .2126; kb = .0722; break;
                case 2: case 5: case 6: kr = .299; kb = .114; break;
                case 9: kr = .2627; kb = .0593; break;
                default: throw new NotSupportedException("Preview conversion does not support colour matrix " + picture.MatrixCoefficients + ".");
            }
            var result = new byte[checked(picture.Width * picture.Height * 4)]; double kg = 1 - kr - kb;
            for (int row = 0; row < picture.Height; row++)
            {
                cancellation.ThrowIfCancellationRequested(); int sourceY = row + picture.CropTop;
                int outputY = bottomUp ? picture.Height - row - 1 : row;
                for (int col = 0; col < picture.Width; col++)
                {
                    int x = col + picture.CropLeft, c = (sourceY / 2) * (picture.Stride / 2) + x / 2;
                    double y = picture.Y[sourceY * picture.Stride + x], cb = picture.Cb[c] - 128, cr = picture.Cr[c] - 128;
                    if (!picture.FullRange) { y = (y - 16) * (255d / 219); cb *= 255d / 224; cr *= 255d / 224; }
                    int at = (outputY * picture.Width + col) * 4;
                    result[at] = Clip(y + 2 * (1 - kr) * cr);
                    result[at + 1] = Clip(y - 2 * kb * (1 - kb) / kg * cb - 2 * kr * (1 - kr) / kg * cr);
                    result[at + 2] = Clip(y + 2 * (1 - kb) * cb); result[at + 3] = 255;
                }
            }
            return result;
        }
        private static byte Clip(double value) { return (byte)Math.Max(0, Math.Min(255, (int)Math.Round(value))); }
    }
}
