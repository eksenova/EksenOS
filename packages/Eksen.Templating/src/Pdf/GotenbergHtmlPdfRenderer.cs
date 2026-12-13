using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace Eksen.Templating.Pdf;

internal sealed class GotenbergHtmlPdfRenderer
(
    HttpClient httpClient
) : IHtmlPdfRenderer
{
    private const string CreateFromHtmlApiUrl = "/forms/chromium/convert/html";

    public Task<byte[]> ConvertAsync(
        string html,
        CancellationToken cancellationToken = default)
    {
        return ConvertAsync(html, HtmlPdfOptions.A4, cancellationToken);
    }

    public async Task<byte[]> ConvertAsync(
        string html,
        HtmlPdfOptions options,
        CancellationToken cancellationToken = default)
    {
        var htmlContent = new StringContent(
            html,
            Encoding.UTF8,
            mediaType: "text/html");

        var content = new MultipartFormDataContent
        {
            { htmlContent, "index.html", "index.html" }
        };

        content.Add(new StringContent(options.PaperWidth), name: "paperWidth");
        content.Add(new StringContent(options.PaperHeight), name: "paperHeight");
        content.Add(new StringContent(options.MarginTop), name: "marginTop");
        content.Add(new StringContent(options.MarginBottom), name: "marginBottom");
        content.Add(new StringContent(options.MarginLeft), name: "marginLeft");
        content.Add(new StringContent(options.MarginRight), name: "marginRight");
        content.Add(new StringContent(options.PrintBackground ? "true" : "false"), name: "printBackground");
        content.Add(new StringContent(options.Landscape ? "true" : "false"), name: "landscape");
        content.Add(new StringContent(options.Scale.ToString("0.0##", CultureInfo.InvariantCulture)), name: "scale");

        if (!string.IsNullOrWhiteSpace(options.FooterHtml))
        {
            content.Add(new StringContent(options.FooterHtml, Encoding.UTF8, mediaType: "text/html"), "files", "footer.html");
        }

        var response = await httpClient.PostAsync(CreateFromHtmlApiUrl, content, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }
}

internal sealed class GotenbergPdfMerger
(
    HttpClient httpClient
) : IPdfMerger
{
    private const string MergeApiUrl = "/forms/pdfengines/merge";

    public async Task<byte[]> MergeAsync(
        IReadOnlyList<byte[]> documents,
        CancellationToken cancellationToken = default)
    {
        if (documents.Count == 0)
        {
            throw new ArgumentException("At least one document is required.", nameof(documents));
        }

        if (documents.Count == 1)
        {
            return documents[0];
        }

        var content = new MultipartFormDataContent();
        for (var index = 0; index < documents.Count; index++)
        {
            var file = new ByteArrayContent(documents[index]);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            var fileName = $"{index + 1:D6}.pdf";
            content.Add(file, "files", fileName);
        }

        var response = await httpClient.PostAsync(MergeApiUrl, content, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }
}
