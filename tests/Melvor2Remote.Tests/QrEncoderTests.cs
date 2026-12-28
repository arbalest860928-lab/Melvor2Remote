using Melvor2Remote.QrCode;
using Xunit;

namespace Melvor2Remote.Tests;

public class QrEncoderTests
{
    [Theory]
    [InlineData("http://127.0.0", 21)]            // 14 bytes -> V1 (21x21)
    [InlineData("http://10.0.0.1:80/?pair=A", 25)] // 26 bytes -> V2 (25x25)
    [InlineData("http://100.64.12.34:17842/?pair=ABCDEF", 29)] // 38 bytes -> V3 (29x29)
    [InlineData("https://example.tailnet.ts.net:17842/?pair=ABCDEF&extra=012345", 33)] // 62 bytes -> V4 (33x33)
    [InlineData("https://example.tailnet.ts.net:17842/?pair=ABCDEF&padding=01234567890123456789", 37)] // 84 bytes -> V5 (37x37)
    [InlineData("https://example.tailnet.ts.net:17842/?pair=ABCDEF&padding=012345678901234567890123456789012345678", 41)] // 103 bytes -> V6 (41x41)
    public void Encode_SelectsExpectedVersionSize(string payload, int expectedSize)
    {
        bool[,] matrix = QrEncoder.Encode(payload);
        Assert.Equal(expectedSize, matrix.GetLength(0));
        Assert.Equal(expectedSize, matrix.GetLength(1));
        AssertFinderPatterns(matrix, expectedSize);
        AssertDarkModule(matrix, expectedSize);
    }

    [Fact]
    public void Encode_RejectsPayloadOverVersion6Limit()
    {
        string tooLong = new('x', 107);
        Assert.Throws<ArgumentException>(() => QrEncoder.Encode(tooLong));
    }

    [Fact]
    public void ToSvg_IncludesQuietZoneViewBoxAndPath()
    {
        bool[,] matrix = QrEncoder.Encode("http://100.64.0.1:17842/?pair=XYZ234");
        int size = matrix.GetLength(0);
        int quiet = 4;
        int px = 6;
        int expectedTotal = (size + quiet * 2) * px;

        string svg = QrEncoder.ToSvg(matrix, quiet, px, "#111318", "#ffffff");
        Assert.StartsWith("<svg ", svg);
        Assert.Contains($"viewBox=\"0 0 {expectedTotal} {expectedTotal}\"", svg);
        Assert.Contains("fill=\"#111318\"", svg);
        Assert.Contains("fill=\"#ffffff\"", svg);
        Assert.Contains("<path ", svg);
        Assert.EndsWith("</svg>", svg);
    }

    private static void AssertFinderPatterns(bool[,] m, int size)
    {
        (int r, int c)[] origins = { (0, 0), (size - 7, 0), (0, size - 7) };
        foreach (var (top, left) in origins)
        {
            for (int r = 0; r < 7; r++)
            {
                for (int c = 0; c < 7; c++)
                {
                    bool expected = r is 0 or 6 || c is 0 or 6 || (r is >= 2 and <= 4 && c is >= 2 and <= 4);
                    Assert.Equal(expected, m[top + r, left + c]);
                }
            }
        }
    }

    private static void AssertDarkModule(bool[,] m, int size)
    {
        Assert.True(m[size - 8, 8]);
    }
}
