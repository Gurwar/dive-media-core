using System;
using System.IO;

namespace Media.Avc
{
    public static class IntraPrediction
    {
        internal static void Luma4x4(byte[] pixels, int stride, int x, int y, int mode, int[] top, int[] left, int corner, bool hasTop, bool hasLeft, bool hasCorner)
        {
            if (mode < 0 || mode > 8) throw new InvalidDataException("Invalid Intra4x4 prediction mode.");
            if ((mode == 0 || mode == 3 || mode == 7) && !hasTop || (mode == 1 || mode == 8) && !hasLeft ||
                (mode == 4 || mode == 5 || mode == 6) && !(hasTop && hasLeft && hasCorner))
                throw new InvalidDataException("Intra4x4 prediction requires unavailable neighbouring samples.");
            int dc = Dc(top, left, 4, hasTop, hasLeft);
            for (int row = 0; row < 4; row++) for (int col = 0; col < 4; col++)
            {
                int value;
                switch (mode)
                {
                    case 0: value = top[col]; break;
                    case 1: value = left[row]; break;
                    case 2: value = dc; break;
                    case 3:
                        int k = col + row; value = (top[k] + 2 * top[k + 1] + top[Math.Min(k + 2, 7)] + 2) >> 2; break;
                    case 4:
                        int d = col - row; value = (Diagonal(top, left, corner, d - 1) + 2 * Diagonal(top, left, corner, d) + Diagonal(top, left, corner, d + 1) + 2) >> 2; break;
                    case 5: value = VerticalRight(top, left, corner, col, row); break;
                    case 6: value = VerticalRight(left, top, corner, row, col); break;
                    case 7: value = VerticalLeft(top, col, row, 7); break;
                    default: value = VerticalLeft(left, row, col, 3); break;
                }
                pixels[(y + row) * stride + x + col] = (byte)value;
            }
        }
        private static int Diagonal(int[] top, int[] left, int corner, int index) { return index == 0 ? corner : index > 0 ? top[index - 1] : left[-index - 1]; }
        private static int VerticalRight(int[] top, int[] left, int corner, int x, int y)
        {
            int z = 2 * x - y;
            if (z >= 0 && (z & 1) == 0) return (Diagonal(top, left, corner, z / 2) + Diagonal(top, left, corner, z / 2 + 1) + 1) >> 1;
            if (z >= -1) return (Diagonal(top, left, corner, (z - 1) / 2) + 2 * Diagonal(top, left, corner, (z + 1) / 2) + Diagonal(top, left, corner, (z + 3) / 2) + 2) >> 2;
            return (Diagonal(top, left, corner, z) + 2 * Diagonal(top, left, corner, z + 1) + Diagonal(top, left, corner, z + 2) + 2) >> 2;
        }
        private static int VerticalLeft(int[] top, int x, int y, int maximum)
        {
            int k = x + y / 2;
            if ((y & 1) == 0) return (top[Math.Min(k, maximum)] + top[Math.Min(k + 1, maximum)] + 1) >> 1;
            return (top[Math.Min(k, maximum)] + 2 * top[Math.Min(k + 1, maximum)] + top[Math.Min(k + 2, maximum)] + 2) >> 2;
        }
        internal static void Luma16x16(byte[] pixels, int stride, int x, int y, int mode, bool topAvailable, bool leftAvailable, bool cornerAvailable)
        {
            var top = new int[16]; var left = new int[16];
            for (int i = 0; i < 16; i++) { top[i] = topAvailable ? pixels[(y - 1) * stride + x + i] : 128; left[i] = leftAvailable ? pixels[(y + i) * stride + x - 1] : 128; }
            PredictLarge(pixels, stride, x, y, 16, mode, top, left, cornerAvailable ? pixels[(y - 1) * stride + x - 1] : 128, topAvailable, leftAvailable, cornerAvailable, false);
        }
        internal static void Chroma8x8(byte[] pixels, int stride, int x, int y, int mode, bool topAvailable, bool leftAvailable, bool cornerAvailable)
        {
            var top = new int[8]; var left = new int[8];
            for (int i = 0; i < 8; i++) { top[i] = topAvailable ? pixels[(y - 1) * stride + x + i] : 128; left[i] = leftAvailable ? pixels[(y + i) * stride + x - 1] : 128; }
            int standardMode = mode == 0 ? 2 : mode == 1 ? 1 : mode == 2 ? 0 : mode;
            PredictLarge(pixels, stride, x, y, 8, standardMode, top, left, cornerAvailable ? pixels[(y - 1) * stride + x - 1] : 128, topAvailable, leftAvailable, cornerAvailable, true);
        }
        private static void PredictLarge(byte[] pixels, int stride, int x, int y, int size, int mode, int[] top, int[] left, int corner,
            bool hasTop, bool hasLeft, bool hasCorner, bool chroma)
        {
            if (mode < 0 || mode > 3 || mode == 0 && !hasTop || mode == 1 && !hasLeft || mode == 3 && !(hasTop && hasLeft && hasCorner))
                throw new InvalidDataException("Intra prediction requires unavailable neighbouring samples.");
            int a = 0, b = 0, c = 0, midpoint = size / 2 - 1;
            if (mode == 3)
            {
                int h = 0, v = 0;
                for (int i = 1; i <= size / 2; i++)
                {
                    h += i * (top[midpoint + i] - (midpoint - i < 0 ? corner : top[midpoint - i]));
                    v += i * (left[midpoint + i] - (midpoint - i < 0 ? corner : left[midpoint - i]));
                }
                a = 16 * (top[size - 1] + left[size - 1]);
                b = size == 16 ? (5 * h + 32) >> 6 : (17 * h + 16) >> 5;
                c = size == 16 ? (5 * v + 32) >> 6 : (17 * v + 16) >> 5;
            }
            int dc = Dc(top, left, size, hasTop, hasLeft);
            for (int row = 0; row < size; row++) for (int col = 0; col < size; col++)
            {
                int value = mode == 0 ? top[col] : mode == 1 ? left[row] : mode == 3 ? Math.Max(0, Math.Min(255, (a + b * (col - midpoint) + c * (row - midpoint) + 16) >> 5)) : dc;
                if (mode == 2 && chroma)
                {
                    bool useTop = hasTop, useLeft = hasLeft;
                    if (hasTop && hasLeft && col >= 4 && row < 4) useLeft = false;
                    if (hasTop && hasLeft && col < 4 && row >= 4) useTop = false;
                    int sum = 0;
                    for (int i = 0; i < 4; i++) { if (useTop) sum += top[(col / 4) * 4 + i]; if (useLeft) sum += left[(row / 4) * 4 + i]; }
                    value = useTop && useLeft ? (sum + 4) >> 3 : useTop || useLeft ? (sum + 2) >> 2 : 128;
                }
                pixels[(y + row) * stride + x + col] = (byte)value;
            }
        }
        private static int Dc(int[] top, int[] left, int count, bool hasTop, bool hasLeft)
        {
            int sum = 0;
            for (int i = 0; i < count; i++) { if (hasTop) sum += top[i]; if (hasLeft) sum += left[i]; }
            return hasTop && hasLeft ? (sum + count) / (2 * count) : hasTop || hasLeft ? (sum + count / 2) / count : 128;
        }
    }
}
