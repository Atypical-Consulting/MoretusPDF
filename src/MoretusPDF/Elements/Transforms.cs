namespace MoretusPDF.Elements;

/// <summary>Shifts the content visually; the layout is unchanged.</summary>
internal sealed class TranslateElement : ContainerElement
{
    public float X { get; set; }

    public float Y { get; set; }

    public override void Draw(RenderContext context, Size available)
    {
        context.Canvas.Translate(X, Y);
        Child.Draw(context, available);
        context.Canvas.Translate(-X, -Y);
    }
}

/// <summary>Rotates the content clockwise around its top-left corner; the layout is unchanged.</summary>
internal sealed class RotateElement : ContainerElement
{
    public float Angle { get; set; }

    public override void Draw(RenderContext context, Size available)
    {
        double radians = Angle * Math.PI / 180;
        double cos = Math.Cos(radians);
        double sin = Math.Sin(radians);
        context.Canvas.Save();
        context.Canvas.Transform(cos, sin, -sin, cos, 0, 0);
        Child.Draw(context, available);
        context.Canvas.Restore();
    }
}

/// <summary>Quarter turns (positive = clockwise); width and height are swapped for odd turns, so the layout follows.</summary>
internal sealed class SimpleRotateElement : ContainerElement
{
    public int Turns { get; set; }

    private int Normalized => ((Turns % 4) + 4) % 4;

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        if (Normalized % 2 == 0)
        {
            return Child.Measure(context, available);
        }

        SpacePlan plan = Child.Measure(context, new Size(available.Height, available.Width));
        return plan with { Width = plan.Height, Height = plan.Width };
    }

    public override void Draw(RenderContext context, Size available)
    {
        int turns = Normalized;
        int cos = turns switch { 0 => 1, 2 => -1, _ => 0 };
        int sin = turns switch { 1 => 1, 3 => -1, _ => 0 };
        context.Canvas.Save();
        context.Canvas.Transform(cos, sin, -sin, cos, turns is 1 or 2 ? available.Width : 0, turns >= 2 ? available.Height : 0);
        Child.Draw(context, turns % 2 == 0 ? available : new Size(available.Height, available.Width));
        context.Canvas.Restore();
    }
}

/// <summary>Scales the content and its layout; a negative factor mirrors it inside the same box.</summary>
internal sealed class ScaleElement : ContainerElement
{
    public float X { get; set; } = 1;

    public float Y { get; set; } = 1;

    public override SpacePlan Measure(RenderContext context, Size available)
    {
        SpacePlan plan = Child.Measure(context, Inner(available));
        return plan.IsWrap ? plan : plan with { Width = plan.Width * Math.Abs(X), Height = plan.Height * Math.Abs(Y) };
    }

    public override void Draw(RenderContext context, Size available)
    {
        context.Canvas.Save();
        context.Canvas.Transform(X, 0, 0, Y, X < 0 ? available.Width : 0, Y < 0 ? available.Height : 0);
        Child.Draw(context, Inner(available));
        context.Canvas.Restore();
    }

    private Size Inner(Size available) => new(available.Width / Math.Abs(X), available.Height / Math.Abs(Y));
}
