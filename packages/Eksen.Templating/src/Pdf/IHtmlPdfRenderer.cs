namespace Eksen.Templating.Pdf;

public interface IHtmlPdfRenderer
{
    Task<byte[]> ConvertAsync(
        string html,
        CancellationToken cancellationToken = default);

    Task<byte[]> ConvertAsync(
        string html,
        HtmlPdfOptions options,
        CancellationToken cancellationToken = default);
}

public sealed record HtmlPdfOptions
{
    public static HtmlPdfOptions A4 { get; } = new();

    public static HtmlPdfOptions A5 { get; } = new()
    {
        PaperWidth = "148mm",
        PaperHeight = "210mm",
        MarginTop = "4mm",
        MarginBottom = "2mm",
        MarginLeft = "2mm",
        MarginRight = "2mm"
    };

    public string PaperWidth { get; init; } = "210mm";

    public string PaperHeight { get; init; } = "297mm";

    public string MarginTop { get; init; } = "10mm";

    public string MarginBottom { get; init; } = "10mm";

    public string MarginLeft { get; init; } = "10mm";

    public string MarginRight { get; init; } = "10mm";

    public bool PrintBackground { get; init; } = true;

    public bool Landscape { get; init; }

    public decimal Scale { get; init; } = 1.0m;

    public string? FooterHtml { get; init; }

    public static string PageNumberFooter(string template, string fontSize = "8.5pt")
    {
        var text = System.Net.WebUtility.HtmlEncode(template)
            .Replace("{page}", "<span class=\"pageNumber\"></span>", StringComparison.Ordinal)
            .Replace("{total}", "<span class=\"totalPages\"></span>", StringComparison.Ordinal);
        return "<html><head><style>body{margin:0;font-family:\"Noto Sans\",\"DejaVu Sans\",sans-serif;font-size:" + fontSize
               + ";color:#4a5562;}div{width:100%;text-align:center;}</style></head><body><div>" + text + "</div></body></html>";
    }
}

public interface IPdfMerger
{
    Task<byte[]> MergeAsync(
        IReadOnlyList<byte[]> documents,
        CancellationToken cancellationToken = default);
}
