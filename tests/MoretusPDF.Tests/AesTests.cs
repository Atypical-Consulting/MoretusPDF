using System.Security.Cryptography;
using MoretusPDF.Pdf.Security;

namespace MoretusPDF.Tests;

/// <summary>
/// The managed AES fallback against the published FIPS-197 and SP 800-38A vectors and against the
/// platform <see cref="Aes"/>, and both <see cref="AesCipher"/> paths (platform and forced managed).
/// </summary>
public sealed class AesTests
{
    private const string Iv = "000102030405060708090A0B0C0D0E0F";

    private const string Sp80038APlaintext =
        "6BC1BEE22E409F96E93D7E117393172A" + "AE2D8A571E03AC9C9EB76FAC45AF8E51"
        + "30C81C46A35CE411E5FBC1191A0A52EF" + "F69F2445DF4F9B17AD2B417BE66C3710";

    [Theory]
    [InlineData("000102030405060708090A0B0C0D0E0F", "69C4E0D86A7B0430D8CDB78070B4C55A")]
    [InlineData("000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F", "8EA2B7CA516745BFEAFC49904B496089")]
    public void Fips197_appendix_C_block(string key, string expected)
    {
        byte[] k = Convert.FromHexString(key);
        byte[] plaintext = Convert.FromHexString("00112233445566778899AABBCCDDEEFF");

        Assert.Equal(expected, Convert.ToHexString(new ManagedAes(k).EncryptEcbBlock(plaintext)));
        Assert.Equal(expected, Convert.ToHexString(PlatformEcb(k, plaintext)));
        Assert.Equal(expected, Convert.ToHexString(BothPaths(() => AesCipher.EncryptEcbBlock(k, plaintext))));
    }

    [Theory]
    [InlineData(
        "2B7E151628AED2A6ABF7158809CF4F3C",
        "7649ABAC8119B246CEE98E9B12E9197D5086CB9B507219EE95DB113A917678B273BED6B8E3C1743B7116E69E222295163FF1CAA1681FAC09120ECA307586E1A7")]
    [InlineData(
        "603DEB1015CA71BE2B73AEF0857D77811F352C073B6108D72D9810A30914DFF4",
        "F58C4C04D6E5F1BA779EABFB5F7BFBD69CFC4E967EDB808D679F777BC6702C7D39F23369A9D9BACFA530E26304231461B2EB05E2C39BE9FCDA6C19078C6A9D1B")]
    public void Sp800_38A_F2_CBC_encrypt(string key, string expected)
    {
        byte[] k = Convert.FromHexString(key);
        byte[] iv = Convert.FromHexString(Iv);
        byte[] plaintext = Convert.FromHexString(Sp80038APlaintext);

        Assert.Equal(expected, Convert.ToHexString(new ManagedAes(k).EncryptCbc(iv, plaintext, pad: false)));
        Assert.Equal(expected, Convert.ToHexString(PlatformCbc(k, iv, plaintext, pad: false)));
        Assert.Equal(expected, Convert.ToHexString(BothPaths(() => AesCipher.EncryptCbc(k, iv, plaintext, pad: false))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    public void Pkcs7_padding_adds_one_to_sixteen_bytes(int length)
    {
        byte[] key = Convert.FromHexString("2B7E151628AED2A6ABF7158809CF4F3C");
        byte[] iv = Convert.FromHexString(Iv);
        byte[] data = [.. Enumerable.Range(0, length).Select(i => (byte)(i * 7))];

        byte[] managed = new ManagedAes(key).EncryptCbc(iv, data, pad: true);

        Assert.Equal((length / 16 + 1) * 16, managed.Length);
        Assert.Equal(PlatformCbc(key, iv, data, pad: true), managed);
        using Aes aes = Aes.Create();
        aes.Key = key;
        byte[] raw = aes.DecryptCbc(managed, iv, PaddingMode.None);
        int padding = managed.Length - length;
        Assert.Equal(data, raw[..length]);
        Assert.All(raw[length..], b => Assert.Equal(padding, b));
    }

    [Fact]
    public void Managed_matches_platform_on_200_seeded_random_cases()
    {
        Random random = new(82);
        int[] keySizes = [16, 24, 32];
        for (int n = 0; n < 200; n++)
        {
            byte[] key = new byte[keySizes[random.Next(keySizes.Length)]];
            byte[] iv = new byte[16];
            bool pad = random.Next(2) == 0;
            int length = random.Next(0, 300);
            byte[] data = new byte[pad ? length : length / 16 * 16];
            random.NextBytes(key);
            random.NextBytes(iv);
            random.NextBytes(data);

            byte[] expected = PlatformCbc(key, iv, data, pad);
            Assert.Equal(expected, new ManagedAes(key).EncryptCbc(iv, data, pad));
            Assert.Equal(expected, BothPaths(() => AesCipher.EncryptCbc(key, iv, data, pad)));
            Assert.Equal(PlatformEcb(key, iv), BothPaths(() => AesCipher.EncryptEcbBlock(key, iv)));
        }
    }

    [Fact]
    public void ForceManaged_is_scoped_and_restores_the_previous_choice()
    {
        Assert.False(AesCipher.UsesManaged);
        using (AesCipher.ForceManaged())
        {
            Assert.True(AesCipher.UsesManaged);
            using (AesCipher.ForceManaged())
            {
                Assert.True(AesCipher.UsesManaged);
            }

            Assert.True(AesCipher.UsesManaged);
        }

        Assert.False(AesCipher.UsesManaged);
    }

    [Fact]
    public void Probe_falls_back_when_the_platform_has_no_AES()
    {
        Assert.True(AesCipher.Probe(Aes.Create));
        Assert.False(AesCipher.Probe(() => throw new PlatformNotSupportedException()));
        // browser-wasm: Aes.Create() succeeds, and the first encryption throws.
        Assert.False(AesCipher.Probe(() => new AesThatThrowsWhenUsed()));
    }

    /// <summary>An <see cref="Aes"/> that can be created but not used, as on browser-wasm.</summary>
    private sealed class AesThatThrowsWhenUsed : Aes
    {
        public override ICryptoTransform CreateDecryptor(byte[] rgbKey, byte[]? rgbIV) => throw new PlatformNotSupportedException();

        public override ICryptoTransform CreateEncryptor(byte[] rgbKey, byte[]? rgbIV) => throw new PlatformNotSupportedException();

        public override void GenerateIV() => IVValue = new byte[16];

        public override void GenerateKey() => KeyValue = new byte[32];

        protected override bool TryEncryptEcbCore(ReadOnlySpan<byte> plaintext, Span<byte> destination, PaddingMode paddingMode, out int bytesWritten) =>
            throw new PlatformNotSupportedException();
    }

    [Fact]
    public void Managed_rejects_bad_lengths()
    {
        byte[] key = new byte[16];
        Assert.Throws<ArgumentException>(() => new ManagedAes(new byte[15]));
        Assert.Throws<ArgumentException>(() => new ManagedAes(key).EncryptCbc(new byte[8], new byte[16], pad: false));
        Assert.Throws<ArgumentException>(() => new ManagedAes(key).EncryptCbc(new byte[16], new byte[17], pad: false));
        Assert.Throws<ArgumentException>(() => new ManagedAes(key).EncryptEcbBlock(new byte[15]));
    }

    // Runs the call on the platform path and on the forced managed path; both must agree.
    private static byte[] BothPaths(Func<byte[]> call)
    {
        Assert.False(AesCipher.UsesManaged);
        byte[] platform = call();
        using (AesCipher.ForceManaged())
        {
            Assert.Equal(platform, call());
        }

        return platform;
    }

    private static byte[] PlatformCbc(byte[] key, byte[] iv, byte[] data, bool pad)
    {
        using Aes aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(data, iv, pad ? PaddingMode.PKCS7 : PaddingMode.None);
    }

    private static byte[] PlatformEcb(byte[] key, byte[] block)
    {
        using Aes aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptEcb(block, PaddingMode.None);
    }
}
