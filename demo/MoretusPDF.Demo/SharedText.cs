namespace MoretusPDF.Demo;

/// <summary>
/// Marks the words many components share (Cancel, Clear, Download...): <c>@inject IStringLocalizer&lt;SharedText&gt; S</c>
/// reads Resources/SharedText.resx (and its .fr and .nl files).
/// </summary>
#pragma warning disable CA1812 // Never instantiated: only its name is used, to find the resource file.
internal sealed class SharedText;
#pragma warning restore CA1812
