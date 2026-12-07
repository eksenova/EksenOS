using System.Net;
using Eksen.TestBase;
using Eksen.Templating.Pdf;
using Shouldly;

namespace Eksen.Templating.Tests;

public class GotenbergPdfMergerTests : EksenUnitTestBase
{
    private sealed class CapturingHandler(byte[] responseBytes) : HttpMessageHandler
    {
        public string? Path { get; private set; }

        public List<string> FileNames { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Path = request.RequestUri!.PathAndQuery;
            var multipart = (MultipartFormDataContent)request.Content!;
            foreach (var part in multipart)
            {
                FileNames.Add(part.Headers.ContentDisposition!.FileName!.Trim('"'));
            }

            await Task.CompletedTask;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(responseBytes) };
        }
    }

    [Fact]
    public async Task Merge_Posts_Every_Document_In_Order_To_The_Merge_Endpoint()
    {
        var handler = new CapturingHandler([9, 9]);
        var merger = new GotenbergPdfMerger(new HttpClient(handler) { BaseAddress = new Uri("http://gotenberg:3000") });

        var documents = Enumerable.Range(0, 12).Select(index => new byte[] { (byte)index }).ToList();
        var result = await merger.MergeAsync(documents, TestContext.Current.CancellationToken);

        result.ShouldBe(new byte[] { 9, 9 });
        handler.Path.ShouldBe("/forms/pdfengines/merge");
        handler.FileNames.Count.ShouldBe(12);
        handler.FileNames.ShouldBe(handler.FileNames.OrderBy(name => name, StringComparer.Ordinal).ToList());
        handler.FileNames[9].ShouldBe("000010.pdf");
    }

    [Fact]
    public async Task Merge_Of_A_Single_Document_Returns_It_Without_A_Request()
    {
        var handler = new CapturingHandler([1]);
        var merger = new GotenbergPdfMerger(new HttpClient(handler) { BaseAddress = new Uri("http://gotenberg:3000") });

        var result = await merger.MergeAsync([[7, 7, 7]], TestContext.Current.CancellationToken);

        result.ShouldBe(new byte[] { 7, 7, 7 });
        handler.Path.ShouldBeNull();
    }

    [Fact]
    public async Task A5_Options_Send_A5_Paper_And_Margins()
    {
        var handler = new FieldCapturingHandler();
        var renderer = new GotenbergHtmlPdfRenderer(new HttpClient(handler) { BaseAddress = new Uri("http://gotenberg:3000") });

        await renderer.ConvertAsync("<p>x</p>", HtmlPdfOptions.A5, TestContext.Current.CancellationToken);

        handler.Fields["paperWidth"].ShouldBe("148mm");
        handler.Fields["paperHeight"].ShouldBe("210mm");
        handler.Fields["marginTop"].ShouldBe("4mm");
        handler.Fields["marginLeft"].ShouldBe("2mm");
    }

    private sealed class FieldCapturingHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Fields { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            foreach (var part in (MultipartFormDataContent)request.Content!)
            {
                var name = part.Headers.ContentDisposition!.Name!.Trim('"');
                if (part is StringContent)
                {
                    Fields[name] = await part.ReadAsStringAsync(cancellationToken);
                }
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) };
        }
    }
}
