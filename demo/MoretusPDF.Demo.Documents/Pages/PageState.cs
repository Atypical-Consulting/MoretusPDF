namespace MoretusPDF.Demo.Documents.Pages;

/// <summary>One page in the page grid: where it came from in the source PDF and the turn the user added to it.</summary>
/// <param name="SourcePage">1-based number of the page in the source PDF. It identifies the page for the life of the list.</param>
/// <param name="Rotation">Clockwise turn added by the user: 0, 90, 180 or 270 degrees.</param>
public sealed record PageState(int SourcePage, int Rotation = 0);
