using System;
using System.IO;

namespace Media.Avc
{
    public static class CavlcDecoder
    {
        /// <summary>Returns coefficients in scan order, not raster order.</summary>
        public static int[] ReadResidualBlock(RbspBitReader bits, int nC, int maximumCoefficients, out int totalCoeff)
        {
            if (bits == null) throw new ArgumentNullException(nameof(bits));
            if (nC < 0 && maximumCoefficients != 4 || nC > 16) throw new ArgumentOutOfRangeException(nameof(nC));
            if (maximumCoefficients != 4 && maximumCoefficients != 15 && maximumCoefficients != 16) throw new ArgumentOutOfRangeException(nameof(maximumCoefficients));
            int token;
            if (maximumCoefficients == 4) token = Vlc(bits, CavlcTables.ChromaTokenLengths, CavlcTables.ChromaTokenBits);
            else if (nC >= 8)
            {
                int code = (int)bits.ReadBits(6); token = code == 3 ? 0 : ((code >> 2) + 1) * 4 + (code & 3);
            }
            else
            {
                int table = nC < 2 ? 0 : nC < 4 ? 1 : 2;
                token = Vlc(bits, CavlcTables.TokenLengths[table], CavlcTables.TokenBits[table]);
            }
            totalCoeff = token >> 2; int trailingOnes = token & 3;
            if (totalCoeff > maximumCoefficients || trailingOnes > totalCoeff) throw new InvalidDataException("Invalid CAVLC coeff_token.");
            var result = new int[maximumCoefficients]; if (totalCoeff == 0) return result;
            var levels = new int[totalCoeff];
            for (int i = 0; i < trailingOnes; i++) levels[i] = bits.ReadFlag() ? -1 : 1;
            int suffixLength = totalCoeff > 10 && trailingOnes < 3 ? 1 : 0;
            for (int i = trailingOnes; i < totalCoeff; i++)
            {
                int prefix = 0;
                while (!bits.ReadFlag()) if (++prefix > 28) throw new InvalidDataException("CAVLC level_prefix exceeds the decode limit.");
                int suffixSize = prefix == 14 && suffixLength == 0 ? 4 : prefix >= 15 ? prefix - 3 : suffixLength;
                long code = ((long)Math.Min(15, prefix) << suffixLength) + bits.ReadBits(suffixSize);
                if (prefix >= 15 && suffixLength == 0) code += 15;
                if (prefix >= 16) code += (1L << (prefix - 3)) - 4096;
                if (i == trailingOnes && trailingOnes < 3) code += 2;
                long level = (code & 1) == 0 ? (code + 2) >> 1 : -(code + 1) >> 1;
                if (level < -32768 || level > 32767) throw new InvalidDataException("CAVLC coefficient exceeds the supported 8-bit decode range.");
                levels[i] = (int)level;
                if (suffixLength == 0) suffixLength = 1;
                if (Math.Abs(level) > (3 << (suffixLength - 1)) && suffixLength < 6) suffixLength++;
            }
            int zeros = 0;
            if (totalCoeff < maximumCoefficients)
                zeros = maximumCoefficients == 4 ? Vlc(bits, CavlcTables.ChromaZeroLengths[totalCoeff - 1], CavlcTables.ChromaZeroBits[totalCoeff - 1]) :
                    Vlc(bits, CavlcTables.ZeroLengths[totalCoeff - 1], CavlcTables.ZeroBits[totalCoeff - 1]);
            if (zeros > maximumCoefficients - totalCoeff) throw new InvalidDataException("CAVLC total_zeros exceeds block capacity.");
            int position = totalCoeff + zeros - 1;
            for (int i = 0; i < totalCoeff; i++)
            {
                result[position] = levels[i];
                int run = 0;
                if (i < totalCoeff - 1 && zeros > 0)
                {
                    int table = Math.Min(zeros, 7) - 1;
                    run = Vlc(bits, CavlcTables.RunLengths[table], CavlcTables.RunBits[table]);
                    if (run > zeros) throw new InvalidDataException("CAVLC run_before exceeds remaining zeros.");
                }
                zeros -= run; position -= run + 1;
            }
            return result;
        }
        private static int Vlc(RbspBitReader bits, int[] lengths, int[] codes)
        {
            int value = 0;
            for (int length = 1; length <= 16; length++)
            {
                value = (value << 1) | (int)bits.ReadBits(1);
                for (int i = 0; i < lengths.Length; i++) if (lengths[i] == length && codes[i] == value) return i;
            }
            throw new InvalidDataException("Invalid CAVLC variable-length code.");
        }
    }
}
