using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Text.RegularExpressions;

namespace MediaLib.Shared;

/// <summary>Mise en forme sûre d'une réponse de l'agent : le texte est d'abord échappé, puis **gras** et *italique* sont convertis.</summary>
public static partial class TexteRiche
{
    // Échappe < > & " ' (et les caractères invisibles) mais garde les lettres accentuées lisibles.
    private static readonly HtmlEncoder Encodeur = HtmlEncoder.Create(UnicodeRanges.All);

    public static string EnHtml(string? texte)
    {
        var html = Encodeur.Encode(texte ?? string.Empty);
        html = Gras().Replace(html, "<strong>$1</strong>");
        html = Italique().Replace(html, "<em>$1</em>");
        return html;
    }

    [GeneratedRegex(@"\*\*(.+?)\*\*", RegexOptions.Singleline)]
    private static partial Regex Gras();

    [GeneratedRegex(@"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?![\*\w])")]
    private static partial Regex Italique();
}
