using System.Text.Json;
using Eksen.TestBase;
using Shouldly;

namespace Eksen.Auditing.AspNetCore.Tests;

public class ActivityTemplateRendererTests : EksenUnitTestBase
{
    private static ActivityTemplateSources Sources(
        object? body = null,
        object? result = null,
        Dictionary<string, string>? data = null,
        Dictionary<string, object?>? route = null,
        Dictionary<string, string>? query = null)
    {
        return new ActivityTemplateSources(
            route ?? new Dictionary<string, object?>(),
            query ?? new Dictionary<string, string>(),
            body,
            result,
            data ?? new Dictionary<string, string>(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    [Fact]
    public void Render_Resolves_Every_Scope_And_Records_The_Parameters()
    {
        var rendered = ActivityTemplateRenderer.Render(
            "{Body.name} added to {Data.siteName} ({Route.id}, {Query.mode}, {Result.order.number})",
            Sources(
                body: new { Name = "Lale Apartmanı" },
                result: new { Order = new { Number = 7 } },
                data: new Dictionary<string, string> { ["siteName"] = "Çamlıca Konutları" },
                route: new Dictionary<string, object?> { ["id"] = "01J" },
                query: new Dictionary<string, string> { ["mode"] = "All" }));

        rendered.Description.ShouldBe("Lale Apartmanı added to Çamlıca Konutları (01J, All, 7)");
        rendered.Parameters["Body.name"].ShouldBe("Lale Apartmanı");
        rendered.Parameters["Result.order.number"].ShouldBe("7");
    }

    [Fact]
    public void Render_Uses_The_First_Filled_Candidate_And_Marks_Missing_Tokens()
    {
        var rendered = ActivityTemplateRenderer.Render(
            "{Body.title ?? Body.name} {Body.absent}",
            Sources(body: new { Title = "", Name = "Gül Apartmanı" }));

        rendered.Description.ShouldBe("Gül Apartmanı -");
        rendered.Parameters.ContainsKey("Body.absent").ShouldBeFalse();
    }

    [Fact]
    public void Format_Rebuilds_A_Translated_Template_From_Stored_Parameters()
    {
        var text = ActivityTemplateRenderer.Format(
            "Building {Body.name} was created",
            new Dictionary<string, string> { ["Body.name"] = "Lale Apartmanı" });

        text.ShouldBe("Building Lale Apartmanı was created");
    }
}
