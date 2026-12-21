using System.Buffers.Binary;
using System.Text;

namespace SubDub.Engines;

/// <summary>
/// Sinh token Sec-MS-GEC phiên bản 2 ("&lt;16 hex CS64&gt;-&lt;64 hex SHA256&gt;") mà Edge Read Aloud yêu cầu.
/// Port từ edge_tts/drm.py (edge-tts 7.4.x). SHA-256 ở đây có một tiền tố 57 byte bí mật,
/// được nhúng sẵn dưới dạng trạng thái trung gian; mọi phép tính đều là số học 32-bit không dấu.
/// </summary>
public static class EdgeToken
{
    private const long WinEpochSeconds = 11_644_473_600;

    private static readonly uint[] Sha256Initial =
        [0x6A09E667, 0xBB67AE85, 0x3C6EF372, 0xA54FF53A, 0x510E527F, 0x9B05688C, 0x1F83D9AB, 0x5BE0CD19];

    private static readonly uint[] Sha256State =
        [0xFD9FBEA2, 0x91243CE7, 0xBE499094, 0xCD2E1E0A, 0x6C006F49, 0x04BD35AB, 0xFEB0A7E4, 0x03EFFBD2];

    private static readonly uint[] Sha256Schedule =
    [
        0xEB24BF9E, 0x1558691F, 0xA0C09EE2, 0x0CFA32BA, 0xA622EE8C, 0xD1DD9491, 0xC0DD25A0,
        0xF9E70AB6, 0xF0C31573, 0x7058CE4E, 0x7188E606, 0x00E5AB33, 0xD258B060, 0x72766564,
    ];

    private static readonly uint[] K =
    [
        0x428A2F98, 0x71374491, 0xB5C0FBCF, 0xE9B5DBA5, 0x3956C25B, 0x59F111F1, 0x923F82A4, 0xAB1C5ED5,
        0xD807AA98, 0x12835B01, 0x243185BE, 0x550C7DC3, 0x72BE5D74, 0x80DEB1FE, 0x9BDC06A7, 0xC19BF174,
        0xE49B69C1, 0xEFBE4786, 0x0FC19DC6, 0x240CA1CC, 0x2DE92C6F, 0x4A7484AA, 0x5CB0A9DC, 0x76F988DA,
        0x983E5152, 0xA831C66D, 0xB00327C8, 0xBF597FC7, 0xC6E00BF3, 0xD5A79147, 0x06CA6351, 0x14292967,
        0x27B70A85, 0x2E1B2138, 0x4D2C6DFC, 0x53380D13, 0x650A7354, 0x766A0ABB, 0x81C2C92E, 0x92722C85,
        0xA2BFE8A1, 0xA81A664B, 0xC24B8B70, 0xC76C51A3, 0xD192E819, 0xD6990624, 0xF40E3585, 0x106AA070,
        0x19A4C116, 0x1E376C08, 0x2748774C, 0x34B0BCB5, 0x391C0CB3, 0x4ED8AA4A, 0x5B9CCA4F, 0x682E6FF3,
        0x748F82EE, 0x78A5636F, 0x84C87814, 0x8CC70208, 0x90BEFFFA, 0xA4506CEB, 0xBEF9A3F7, 0xC67178F2,
    ];

    private const uint Sha256Adjustment = 0xC9DC06A7;
    private const uint Sigma0Adjustment = 0x059C0B80;
    private const uint Sigma1Adjustment = 0x000B92C0;

    private static readonly (uint Coef, uint Offset)[] Cs64Coefficients =
    [
        (0xE82E91B1, 0xB32700D0), (0x44DE24C6, 0x88DFF51D), (0x3BEB65BC, 0x29514038), (0xC89C5933, 0xB328CBDF),
        (0x8D1EC211, 0xD405B4D5), (0x314EF5D5, 0x26E55F3C), (0xE92491B1, 0x607801C6), (0xF0A5B9D5, 0x82B2C1FB),
        (0x06064CF3, 0xFA51A3DA), (0xDA79FA60, 0x207CC464), (0xBED20560, 0x3C3C74F3), (0x89F9C9F8, 0xD2D14B61),
        (0x35FA38C6, 0xBB04A2C1), (0xCB49E3C6, 0xC5626167),
    ];

    private const uint Cs64Factor = 0x82893933;
    private const uint Cs64Adjustment0 = 0xF2F90B1A;
    private const uint Cs64Adjustment1 = 0x0B1A0000;

    public static string Generate(string trustedClientToken, double unixTimestamp)
    {
        long secs = (long)Math.Floor(unixTimestamp) + WinEpochSeconds;
        secs -= secs % 300;
        long ticks = secs * 10_000_000;
        var data = Encoding.ASCII.GetBytes($"{ticks}{trustedClientToken}");

        var digest = Sha256Digest(data);
        var (c0, c1) = Cs64Digest(data, digest);
        Span<byte> cs = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(cs, c0);
        BinaryPrimitives.WriteUInt32LittleEndian(cs[4..], c1);
        return $"{Convert.ToHexString(cs)}-{Convert.ToHexString(digest)}";
    }

    // ---------- SHA-256 với tiền tố bí mật ----------

    private static uint Rotr(uint x, int n) => (x >> n) | (x << (32 - n));
    private static uint Rol16(uint x) => (x << 16) | (x >> 16);
    private static uint SmallSigma0(uint x) => Rotr(x, 7) ^ Rotr(x, 18) ^ (x >> 3);
    private static uint SmallSigma1(uint x) => Rotr(x, 17) ^ Rotr(x, 19) ^ (x >> 10);

    private static uint[] Rounds(uint[] state, uint[] w, int firstRound)
    {
        uint a = state[0], b = state[1], c = state[2], d = state[3], e = state[4], f = state[5], g = state[6], h = state[7];
        unchecked
        {
            for (int i = firstRound; i < 64; i++)
            {
                uint k = (firstRound == 14 && i == 14) ? Sha256Adjustment : K[i];
                uint t1 = h + (Rotr(e, 6) ^ Rotr(e, 11) ^ Rotr(e, 25)) + (g ^ (e & (f ^ g))) + k + w[i];
                uint t2 = (Rotr(a, 2) ^ Rotr(a, 13) ^ Rotr(a, 22)) + ((a & b) | (c & (a | b)));
                h = g; g = f; f = e; e = d + t1; d = c; c = b; b = a; a = t1 + t2;
            }
        }
        return [a, b, c, d, e, f, g, h];
    }

    private static void Expand(uint[] w, int firstWord)
    {
        unchecked
        {
            for (int i = firstWord; i < 64; i++)
                w[i] = SmallSigma1(w[i - 2]) + w[i - 7] + SmallSigma0(w[i - 15]) + w[i - 16];
        }
    }

    private static uint[] Sha256Init(ReadOnlySpan<byte> first7)
    {
        var w = new uint[64];
        w[14] = (uint)((first7[0] << 16) | (first7[1] << 8) | first7[2]);
        w[15] = BinaryPrimitives.ReadUInt32BigEndian(first7[3..7]);
        unchecked
        {
            for (int i = 16; i < 30; i++)
            {
                uint v = Sha256Schedule[i - 16];
                if (i - 2 >= 14) v += i == 16 ? SmallSigma1(w[i - 2]) ^ Sigma1Adjustment : SmallSigma1(w[i - 2]);
                if (i - 7 >= 14) v += w[i - 7];
                if (i - 15 >= 14) v += i == 29 ? SmallSigma0(w[i - 15]) ^ Sigma0Adjustment : SmallSigma0(w[i - 15]);
                w[i] = v;
            }
            w[30] = SmallSigma1(w[28]) + w[23] + SmallSigma0(w[15]) + w[14] + Sha256Adjustment - K[14];
        }
        Expand(w, 31);
        var working = Rounds(Sha256State, w, 14);
        var result = new uint[8];
        for (int i = 0; i < 8; i++) result[i] = unchecked(Sha256Initial[i] + working[i]);
        return result;
    }

    private static byte[] Sha256Digest(byte[] data)
    {
        if (data.Length < 7) throw new ArgumentException("Dữ liệu token phải có ít nhất 7 byte");
        long length = 57 + data.Length;
        int zeroPad = (int)(((55 - length) % 64 + 64) % 64);
        var padded = new byte[data.Length - 7 + 1 + zeroPad + 8];
        data.AsSpan(7).CopyTo(padded);
        padded[data.Length - 7] = 0x80;
        BinaryPrimitives.WriteUInt64BigEndian(padded.AsSpan(padded.Length - 8), (ulong)length * 8);

        var state = Sha256Init(data.AsSpan(0, 7));
        for (int off = 0; off < padded.Length; off += 64)
        {
            var w = new uint[64];
            for (int i = 0; i < 16; i++) w[i] = BinaryPrimitives.ReadUInt32BigEndian(padded.AsSpan(off + i * 4, 4));
            Expand(w, 16);
            var working = Rounds(state, w, 0);
            for (int i = 0; i < 8; i++) state[i] = unchecked(state[i] + working[i]);
        }

        var digest = new byte[32];
        for (int i = 0; i < 8; i++) BinaryPrimitives.WriteUInt32BigEndian(digest.AsSpan(i * 4), state[i]);
        return digest;
    }

    // ---------- CS64 ----------

    private static (uint, uint) Cs64Digest(byte[] data, byte[] digest)
    {
        unchecked
        {
            uint keyA = BinaryPrimitives.ReadUInt32LittleEndian(digest) | 1;
            uint keyB = BinaryPrimitives.ReadUInt32LittleEndian(digest.AsSpan(4)) | 1;
            uint[] factors = [keyA * Cs64Factor, keyB * Cs64Factor];

            var terms = new List<uint>();
            var offsets = new List<uint>();
            for (int i = 0; i < Cs64Coefficients.Length; i++)
            {
                terms.Add(Cs64Coefficients[i].Coef * factors[i % 2]);
                offsets.Add(Cs64Coefficients[i].Offset);
            }

            var words = WordsLe4Even([0, .. data]);
            for (int i = 0; i < words.Count; i++)
            {
                uint word = words[i];
                uint term = word * (i % 2 == 0 ? keyA : keyB);
                uint offset = Rol16(word) * (i % 2 == 0 ? 0xEF0569FBu : 0xC31713DBu);
                if (i == 0)
                {
                    term += Cs64Adjustment0 * factors[0];
                    offset += Cs64Adjustment1;
                }
                terms.Add(term);
                offsets.Add(offset);
            }

            uint swapAcc = 0, swapLast = 0, state = 0, acc = 0;
            for (int i = 0; i < terms.Count; i += 2)
            {
                uint x = terms[i], y = terms[i + 1];
                uint t = Rol16(offsets[i] + x);
                uint q = t * 0x76F50F34;
                swapAcc += Rol16(q) * 0xC3EFEA97 + q;
                t = Rol16(offsets[i + 1] + y);
                q = t * 0x1881CE3C;
                swapLast = Rol16(q) * 0x35BD1EC9 + q;
                swapAcc += swapLast;

                state = state * keyA + x;
                state = Rol16(state) * 0xCF98B111;
                state = Rol16(state) * 0x87085B9F;
                state = Rol16(state) * 0x12CEB96D;
                state = Rol16(state) * 0x257E1D83;
                acc += state;
                t = state * keyB + y;
                t = Rol16(t) * 0xA27416F5;
                t = Rol16(t) * 0xD38396FF;
                state = Rol16(Rol16(t) * 0x7C932B89) * 0xBFA49F69;
                acc += state;
            }
            return (swapLast ^ state, swapAcc ^ acc);
        }
    }

    private static List<uint> WordsLe4Even(byte[] data)
    {
        int len = (data.Length + 3) / 4 * 4;
        var padded = new byte[len];
        data.CopyTo(padded, 0);
        var words = new List<uint>(len / 4 + 1);
        for (int i = 0; i < len; i += 4) words.Add(BinaryPrimitives.ReadUInt32LittleEndian(padded.AsSpan(i, 4)));
        if (words.Count % 2 == 1) words.Add(0);
        return words;
    }
}
