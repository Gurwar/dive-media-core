using System;

namespace Media.Avc
{
    public static class InverseTransform
    {
        internal static readonly int[] ZigZag = {0,1,4,8,5,2,3,6,9,12,13,10,7,11,14,15};
        private static readonly int[,] Scale = {{10,13,16},{11,14,18},{13,16,20},{14,18,23},{16,20,25},{18,23,29}};
        internal static int[] Dequantize(int[] scan, int qp, bool acOnly = false)
        {
            var result = new int[16];
            for (int i = 0; i < scan.Length; i++)
            {
                int position = ZigZag[i + (acOnly ? 1 : 0)]; int x = position & 3, y = position >> 2;
                result[position] = checked(scan[i] * Scale[qp % 6, (x & 1) + (y & 1)] * (1 << (qp / 6)));
            }
            return result;
        }
        internal static int[] LumaDc(int[] scan, int qp)
        {
            var block = new int[16]; for (int i = 0; i < 16; i++) block[ZigZag[i]] = scan[i];
            var transformed = Transform(block, true); int factor = Scale[qp % 6, 0], shift = qp / 6;
            for (int i = 0; i < 16; i++)
            {
                long value = (long)transformed[i] * factor;
                transformed[i] = checked((int)(shift >= 2 ? value << (shift - 2) : (value + (1 << (1 - shift))) >> (2 - shift)));
            }
            return transformed;
        }
        internal static int[] ChromaDc(int[] input, int qp)
        {
            int a = input[0] + input[1], b = input[0] - input[1], c = input[2] + input[3], d = input[2] - input[3];
            var result = new[] { a + c, b + d, a - c, b - d };
            for (int i = 0; i < 4; i++) result[i] = checked((int)(((long)result[i] * Scale[qp % 6, 0] * (1 << (qp / 6))) >> 1));
            return result;
        }
        internal static void Add4x4(byte[] plane, int stride, int x, int y, int[] coefficients)
        {
            var residual = Transform(coefficients, false);
            for (int row = 0; row < 4; row++) for (int col = 0; col < 4; col++)
            {
                int index = (y + row) * stride + x + col;
                plane[index] = (byte)Math.Max(0, Math.Min(255, plane[index] + ((residual[row * 4 + col] + 32) >> 6)));
            }
        }
        private static int[] Transform(int[] block, bool hadamard)
        {
            checked
            {
            var temp = new int[16]; var result = new int[16];
            for (int pass = 0; pass < 2; pass++)
                for (int n = 0; n < 4; n++)
                {
                    var src = pass == 0 ? block : temp; var dst = pass == 0 ? temp : result;
                    int p = pass == 0 ? n * 4 : n, step = pass == 0 ? 1 : 4;
                    int a = src[p] + src[p + 2 * step], b = src[p] - src[p + 2 * step];
                    int c = (hadamard ? src[p + step] : src[p + step] >> 1) - src[p + 3 * step];
                    int d = src[p + step] + (hadamard ? src[p + 3 * step] : src[p + 3 * step] >> 1);
                    dst[p] = checked(a + d); dst[p + step] = checked(b + c); dst[p + 2 * step] = checked(b - c); dst[p + 3 * step] = checked(a - d);
                }
            return result;
            }
        }
    }
}
