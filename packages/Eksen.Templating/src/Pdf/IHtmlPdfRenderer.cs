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
}

public interface IPdfMerger
{
    Task<byte[]> MergeAsync(
        IReadOnlyList<byte[]> documents,
        CancellationToken cancellationToken = default);
}
