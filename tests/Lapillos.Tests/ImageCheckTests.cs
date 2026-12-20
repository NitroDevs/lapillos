using System.Buffers.Binary;
using System.Text;

namespace Lapillos.Tests;

/// <summary>An image is taken for what its bytes are, and only when they are a real image of a sensible size.</summary>
public sealed class ImageCheckTests
{
    [Fact]
    public void Each_kind_taken_is_read_with_its_size()
    {
        Assert.Equal(new CheckedImage("image/png", 1, 1), ImageCheck.Read(Images.Png));
        Assert.Equal(new CheckedImage("image/jpeg", 2, 1), ImageCheck.Read(Images.Jpeg));
        Assert.Equal(new CheckedImage("image/gif", 2, 1), ImageCheck.Read(Images.Gif));
        Assert.Equal(new CheckedImage("image/webp", 2, 1), ImageCheck.Read(Images.WebP));
        Assert.Equal(new CheckedImage("image/webp", 2, 1), ImageCheck.Read(Images.WebPLossy));
        Assert.Equal(new CheckedImage("image/webp", 2, 1), ImageCheck.Read(Images.WebPExtended));
        Assert.Equal(new CheckedImage("image/png", 1, 1), ImageCheck.Read(Images.PngOf(100_000)));
    }

    public static TheoryData<string, byte[]> NotImages => new()
    {
        { "nothing", [] },
        { "SVG", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"/>") },
        { "HTML named .png", Encoding.UTF8.GetBytes("<!doctype html><script>alert(1)</script>") },
        { "a PNG cut short", Images.Png[..40] },
        { "a PNG with no image data", [.. Images.Png[..33], .. Images.Png[^12..]] },
        { "a PNG whose image data is empty", EmptyData() },
        { "a GIF with no trailer", Images.Gif[..^1] },
        { "a GIF with no image", [.. Images.Gif[..25], 0x3B] },
        { "a JPEG with no scan", Images.Jpeg[..20] },
        { "a JPEG cut off in its scan", Images.Jpeg[..^2] },
        { "a WebP longer than it says", [.. Images.WebP, 0, 0, 0, 0] },
        { "a WebP with an extended header and no image", ExtendedAlone() },
        { "a PNG 20000 pixels wide", Wide(20_000, 1) },
        { "a PNG of 100 million pixels", Wide(10_000, 10_000) },
        { "a PNG of no pixels", Wide(0, 1) },
        { "a PNG too large", Images.PngOf(AssetLimits.MaxBytes + 1) },
        { "a GIF whose frame is 20000 pixels wide", WideFrame() },
        { "a WebP whose image is wider than its canvas allows", WideInside() },
    };

    [Theory]
    [MemberData(nameof(NotImages))]
    public void What_isnt_a_real_image_of_a_sensible_size_is_refused(string what, byte[] bytes) => Assert.False(ImageCheck.Read(bytes) is not null, $"{what} was taken for an image.");

    [Theory]
    [InlineData("lava_flow-at-night.png", null, "lava flow at night")]
    [InlineData("IMG.jpeg", "  Lava\nat night ", "Lava at night")]
    [InlineData(".png", null, "Image")]
    [InlineData(null, null, "Image")]
    public void A_title_is_what_was_typed_or_the_files_name(string? fileName, string? typed, string title) =>
        Assert.Equal(title, AssetTitles.From(typed, fileName));

    [Fact]
    public void A_typed_title_with_a_web_address_or_too_long_is_refused()
    {
        Assert.Null(AssetTitles.From("See https://example.com", "lava.png"));
        Assert.Null(AssetTitles.From(new string('a', AssetLimits.Title + 1), "lava.png"));
        // A long file name is cut instead.
        Assert.Equal(AssetLimits.Title, AssetTitles.From(null, new string('a', 300) + ".png")!.Length);
    }

    private static byte[] EmptyData()
    {
        // The header, an image data chunk of no length, and the end.
        byte[] bytes = [.. Images.Png[..33], 0, 0, 0, 0, .. "IDAT"u8, 0, 0, 0, 0, .. Images.Png[^12..]];
        return bytes;
    }

    private static byte[] ExtendedAlone()
    {
        // RIFF, then WEBP and the extended header's 18 bytes alone.
        byte[] bytes = [.. Images.WebPExtended[..30]];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)bytes.Length - 8);
        return bytes;
    }

    private static byte[] WideFrame()
    {
        // The screen stays 2 by 1; the image descriptor after the colour table says 20000 wide.
        byte[] bytes = [.. Images.Gif];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(25 + 5), 20_000);
        return bytes;
    }

    private static byte[] WideInside()
    {
        // The canvas stays 2 by 1; the lossy image inside says 16383 by 16383, past the pixels allowed.
        byte[] bytes = [.. Images.WebPExtended];
        int vp8 = bytes.AsSpan().IndexOf("VP8 "u8);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(vp8 + 8 + 6), 0x3FFF);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(vp8 + 8 + 8), 0x3FFF);
        return bytes;
    }

    private static byte[] Wide(int width, int height)
    {
        byte[] bytes = [.. Images.Png];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        return bytes;
    }
}
