namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>A CSV and two templates to try the mail merge tool on.</summary>
public static class MailMergeSample
{
    /// <summary>Three people: a name, a course, a date and a score (one name with a comma, one with a character that is not a file name).</summary>
    public const string Csv =
        "name,email,course,date,score\n" +
        "Ada Lovelace,ada@example.org,Analytical Engines,2026-03-14,98\n" +
        "\"Hopper, Grace\",grace@example.org,Compilers,2026-03-14,95\n" +
        "Linus T/orvalds,linus@example.org,Kernels,2026-03-15,91\n";

    /// <summary>The title of the sample certificate.</summary>
    public const string Title = "Certificate of completion";

    /// <summary>The body of the sample: fields in braces, <c>{{</c> for a literal brace.</summary>
    public const string Body =
        "This certifies that\n\n{name}\n\nhas completed the course {course} on {date} with a score of {score} points.\n\n" +
        "Questions? Write to {email}. (A literal brace is written {{like this}}.)";

    /// <summary>The signature line.</summary>
    public const string Signature = "Dr. Jane Rivers, Programme director";

    /// <summary>A small SVG logo, so the sample shows the logo option.</summary>
    public const string LogoSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"160\" height=\"54\" viewBox=\"0 0 160 54\">" +
        "<rect x=\"2\" y=\"2\" width=\"50\" height=\"50\" rx=\"10\" fill=\"#0F4C5C\"/>" +
        "<rect x=\"14\" y=\"14\" width=\"26\" height=\"26\" fill=\"#FFFFFF\"/>" +
        "<rect x=\"62\" y=\"14\" width=\"92\" height=\"10\" fill=\"#0F4C5C\"/>" +
        "<rect x=\"62\" y=\"32\" width=\"60\" height=\"8\" fill=\"#9CA3AF\"/></svg>";
}
