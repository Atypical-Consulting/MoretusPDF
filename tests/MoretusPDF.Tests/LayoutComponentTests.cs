using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Tests;

/// <summary>IComponent composes into a container exactly like the inline content it stands for.</summary>
public sealed class LayoutComponentTests
{
    private sealed class HeaderComponent : IComponent
    {
        public void Compose(IContainer container) => container.PaddingLeft(30).Text("Invoice");
    }

    [Fact]
    public void Component_instance_and_generic_compose_like_the_inline_content()
    {
        byte[] inline = Placed.Page(content => content.PaddingLeft(30).Text("Invoice"));
        byte[] instance = Placed.Page(content => content.Component(new HeaderComponent()));
        byte[] generic = Placed.Page(content => content.Component<HeaderComponent>());
        Assets.Save("layout-component-instance.pdf", instance);
        Assets.Save("layout-component-generic.pdf", generic);

        PlacedWord expected = Placed.Words(inline).Single("Invoice");
        foreach (byte[] pdf in new[] { instance, generic })
        {
            PlacedWord word = Placed.Words(pdf).Single("Invoice");
            Assert.Equal(expected.Left, word.Left, Placed.Tolerance);
            Assert.Equal(expected.Baseline, word.Baseline, Placed.Tolerance);
        }
    }

    [Fact]
    public void Component_rejects_a_null_component()
    {
        Assert.Throws<ArgumentNullException>(() => Placed.Page(content => content.Component<HeaderComponent>(null!)));
    }
}
