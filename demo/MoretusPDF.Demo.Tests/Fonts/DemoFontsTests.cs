using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Samples;

namespace MoretusPDF.Demo.Tests.Fonts;

public sealed class DemoFontsTests
{
    private static readonly string[] Core = ["a.ttf", "b.otf"];
    private static readonly string[] Extras = ["c.ttf"];

    private static Dictionary<string, byte[]> Files(params string[] names) =>
        names.ToDictionary(name => name, name => new[] { (byte)name[0] }, StringComparer.Ordinal);

    private static (FontRegistration Registration, List<char> Registered) NewRegistration()
    {
        List<char> registered = [];
        return (new FontRegistration(Core, Extras, data => registered.Add((char)data[0])), registered);
    }

    [Fact]
    public void The_core_files_start_with_Roboto_and_include_the_fallback_family()
    {
        Assert.Equal("Roboto-Regular.ttf", DemoFonts.CoreFileNames[0]);
        Assert.Contains("SourceSans3-Regular.otf", DemoFonts.CoreFileNames);
        Assert.Equal(["Roboto-Light.ttf"], DemoFonts.ExtraFileNames);
        Assert.Equal([.. DemoFonts.CoreFileNames, .. DemoFonts.ExtraFileNames], DemoFonts.FileNames);
        Assert.Empty(DemoFonts.CoreFileNames.Intersect(DemoFonts.ExtraFileNames));
    }

    [Fact]
    public void Every_font_file_is_served_by_the_app()
    {
        foreach (string name in DemoFonts.FileNames)
        {
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Fonts", name)), name);
        }
    }

    [Fact]
    public void Only_the_samples_asking_for_a_light_weight_need_the_extra_fonts()
    {
        // Roboto Light is the only extra file and FontManager only picks it below weight 400.
        foreach (ISample sample in SampleCatalog.All)
        {
            string source = SampleCatalog.GetSource(sample);
            bool light = source.Contains(".Light()", StringComparison.Ordinal)
                || source.Contains(".ExtraLight()", StringComparison.Ordinal)
                || source.Contains(".Thin()", StringComparison.Ordinal);
            Assert.True(light == DemoFonts.SampleNeedsExtras(sample.Id), sample.Id);
        }
    }

    [Fact]
    public void The_fixture_registered_every_file_and_later_stages_do_nothing()
    {
        Assert.True(DemoFonts.IsCoreRegistered);
        Assert.True(DemoFonts.IsRegistered);
        Assert.False(DemoFonts.RegisterCore(new Dictionary<string, byte[]>()));
        Assert.False(DemoFonts.RegisterExtras(new Dictionary<string, byte[]>()));
    }

    [Fact]
    public void Core_then_extras_register_each_stage_once_in_order()
    {
        (FontRegistration registration, List<char> registered) = NewRegistration();

        Assert.True(registration.RegisterCore(Files("a.ttf", "b.otf")));
        Assert.True(registration.IsCoreRegistered);
        Assert.False(registration.AreExtrasRegistered);
        Assert.False(registration.RegisterCore(Files("a.ttf", "b.otf")));

        Assert.True(registration.RegisterExtras(Files("c.ttf")));
        Assert.False(registration.RegisterExtras(Files("c.ttf")));
        Assert.False(registration.RegisterAll(_ => throw new InvalidOperationException("must not be read again")));

        Assert.Equal(['a', 'b', 'c'], registered);
    }

    [Fact]
    public void Extras_cannot_come_before_the_core()
    {
        (FontRegistration registration, List<char> registered) = NewRegistration();

        Assert.Throws<InvalidOperationException>(() => registration.RegisterExtras(Files("c.ttf")));
        Assert.Empty(registered);
    }

    [Fact]
    public void A_missing_file_registers_nothing_and_can_be_retried()
    {
        (FontRegistration registration, List<char> registered) = NewRegistration();

        Assert.Throws<ArgumentException>(() => registration.RegisterCore(Files("a.ttf")));
        Assert.Empty(registered);
        Assert.False(registration.IsCoreRegistered);

        Assert.True(registration.RegisterCore(Files("a.ttf", "b.otf")));
        Assert.Equal(['a', 'b'], registered);
    }

    [Fact]
    public void Registering_everything_after_the_core_adds_only_the_extras()
    {
        (FontRegistration registration, List<char> registered) = NewRegistration();
        registration.RegisterCore(Files("a.ttf", "b.otf"));

        List<string> read = [];
        Assert.True(registration.RegisterAll(name =>
        {
            read.Add(name);
            return [(byte)name[0]];
        }));

        Assert.Equal(["c.ttf"], read);
        Assert.Equal(['a', 'b', 'c'], registered);
        Assert.True(registration.AreExtrasRegistered);
    }

    [Fact]
    public void Registering_everything_reads_every_file_before_registering_any()
    {
        (FontRegistration registration, List<char> registered) = NewRegistration();

        Assert.Throws<IOException>(() => registration.RegisterAll(name => name == "c.ttf" ? throw new IOException("unreadable") : [(byte)name[0]]));
        Assert.Empty(registered);
        Assert.False(registration.IsCoreRegistered);
    }
}
