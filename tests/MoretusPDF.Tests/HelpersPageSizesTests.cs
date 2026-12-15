using System.Reflection;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

/// <summary><see cref="PageSizes"/>: QuestPDF's names, values computed from the ISO 216/269 and ANSI definitions.</summary>
public sealed class HelpersPageSizesTests
{
    private const double PointsPerMillimetre = 72 / 25.4;

    /// <summary>Every QuestPDF 2024.x page size name.</summary>
    private static readonly string[] QuestPdfNames =
    [
        "A0", "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "A10",
        "B0", "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B9", "B10",
        "C0", "C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9", "C10",
        "Env10", "EnvC4", "EnvDL", "Executive", "Legal", "Letter", "Ledger", "Tabloid", "Postcard",
        "ARCH_A", "ARCH_B", "ARCH_C", "ARCH_D", "ARCH_E", "ARCH_E1", "ARCH_E2", "ARCH_E3",
    ];

    public static TheoryData<string, double, double> Millimetres => new()
    {
        { "A0", 841, 1189 }, { "A4", 210, 297 }, { "A5", 148, 210 }, { "A10", 26, 37 },
        { "B0", 1000, 1414 }, { "B5", 176, 250 }, { "B10", 31, 44 },
        { "C0", 917, 1297 }, { "C4", 229, 324 }, { "C10", 28, 40 },
        { "EnvC4", 229, 324 }, { "EnvDL", 110, 220 }, { "Postcard", 100, 148 },
    };

    public static TheoryData<string, double, double> Inches => new()
    {
        { "Letter", 8.5, 11 }, { "Legal", 8.5, 14 }, { "Executive", 7.25, 10.5 }, { "Env10", 4.125, 9.5 },
        { "Ledger", 11, 17 }, { "Tabloid", 17, 11 },
        { "ARCH_A", 9, 12 }, { "ARCH_B", 12, 18 }, { "ARCH_C", 18, 24 }, { "ARCH_D", 24, 36 },
        { "ARCH_E", 36, 48 }, { "ARCH_E1", 30, 42 }, { "ARCH_E2", 26, 38 }, { "ARCH_E3", 27, 39 },
    };

    [Fact]
    public void Exposes_every_questpdf_page_size_name()
    {
        Assert.Equal(
            QuestPdfNames.Order(StringComparer.Ordinal),
            typeof(PageSizes).GetProperties(BindingFlags.Public | BindingFlags.Static).Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(72, PageSizes.PointsPerInch);
    }

    [Theory]
    [MemberData(nameof(Millimetres))]
    public void Iso_sizes_are_exact_millimetre_conversions(string name, double width, double height)
    {
        PageSize size = Get(name);
        Assert.Equal(width * PointsPerMillimetre, size.Width, 0.001);
        Assert.Equal(height * PointsPerMillimetre, size.Height, 0.001);
    }

    [Theory]
    [MemberData(nameof(Inches))]
    public void Inch_sizes_are_exact(string name, double width, double height)
    {
        PageSize size = Get(name);
        Assert.Equal((float)(width * 72), size.Width);
        Assert.Equal((float)(height * 72), size.Height);
    }

    [Fact]
    public void Well_known_point_values()
    {
        Assert.Equal(595.2756, PageSizes.A4.Width, 0.0001);
        Assert.Equal(841.8898, PageSizes.A4.Height, 0.0001);
        Assert.Equal(new PageSize(612, 792), PageSizes.Letter);
        Assert.Equal(new PageSize(612, 1008), PageSizes.Legal);
        Assert.Equal(new PageSize(522, 756), PageSizes.Executive);
        Assert.Equal(new PageSize(2592, 3456), PageSizes.ARCH_E);
    }

    [Fact]
    public void Series_halve_in_area_and_keep_their_orientation()
    {
        foreach (string series in new[] { "A", "B", "C" })
        {
            for (int i = 0; i <= 10; i++)
            {
                PageSize size = Get($"{series}{i}");
                Assert.True(size.Width < size.Height, $"{series}{i} must be portrait");
                if (i > 0)
                {
                    PageSize larger = Get($"{series}{i - 1}");
                    Assert.Equal(larger.Width, size.Height, larger.Width * 0.01); // ISO: the short side of n-1 is the long side of n (±1 mm rounding).
                }
            }
        }
    }

    [Fact]
    public void Page_size_accepts_a_unit_like_questpdf()
    {
        Assert.Equal(PageSizes.A4, new PageSize(210, 297, Unit.Millimetre));
        Assert.Equal(new PageSize(612, 792), new PageSize(8.5f, 11, Unit.Inch));
        Assert.Equal(new PageSize(842, 595), new PageSize(595, 842).Landscape());
        Assert.Equal(new PageSize(595, 842), new PageSize(842, 595).Portrait());
    }

    /// <summary>The MediaBox of the generated page carries the size (to the 4 decimals PDF numbers are written with).</summary>
    [Fact]
    public void Every_size_reaches_the_media_box()
    {
        string[] names = QuestPdfNames;
        byte[] pdf = Document.Create(container =>
        {
            foreach (string name in names)
            {
                container.Page(page =>
                {
                    page.Size(Get(name));
                    page.Content().Text(name).FontFamily("Roboto").FontSize(6);
                });
            }
        }).GeneratePdf();
        Assets.Save("helpers-page-sizes.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(names.Length, document.NumberOfPages);
        for (int i = 0; i < names.Length; i++)
        {
            UglyToad.PdfPig.Content.Page page = document.GetPage(i + 1);
            PageSize expected = Get(names[i]);
            Assert.Equal(expected.Width, page.Width, 0.0001);
            Assert.Equal(expected.Height, page.Height, 0.0001);
            Assert.Equal(names[i], page.Text);
        }
    }

    private static PageSize Get(string name) =>
        (PageSize)typeof(PageSizes).GetProperty(name, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
}
