using Eksen.ErrorHandling;
using Eksen.Identity.Tenants;
using Eksen.ValueObjects.Hashing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using System.Security.Claims;

namespace Eksen.ApiDocs.Tests;

public sealed class ApiDocsTests
{
    private static ApiDocProfile Profile(string slug, params string[] endpoints)
    {
        var profile = new ApiDocProfile(ApiDocProfileName.Create(slug + " API"), ApiDocProfileSlug.Create(slug), null);
        profile.SetEndpoints(endpoints.Select(ApiDocEndpointKey.Create));
        return profile;
    }

    [Theory]
    [InlineData("Partner-Erp", "partner-erp")]
    [InlineData(" banka ", "banka")]
    public void Slug_Is_Normalised_To_Lower_Case(string input, string expected)
    {
        Assert.Equal(expected, ApiDocProfileSlug.Create(input).Value);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("internal")]
    [InlineData("-partner")]
    [InlineData("partner_erp")]
    [InlineData("")]
    public void Reserved_Or_Malformed_Slugs_Are_Rejected(string slug)
    {
        Assert.Throws<EksenException>(() => ApiDocProfileSlug.Create(slug));
    }

    [Fact]
    public void Endpoint_Key_Upper_Cases_The_Method()
    {
        Assert.Equal("GET /api/v1/meters", ApiDocEndpointKey.Create("get /api/v1/meters").Value);
        Assert.Throws<EksenException>(() => ApiDocEndpointKey.Create("FETCH /api/v1/meters"));
        Assert.Throws<EksenException>(() => ApiDocEndpointKey.Create("GET api/v1/meters"));
    }

    [Fact]
    public void Endpoint_Bound_To_A_Profile_Leaves_The_Public_Document()
    {
        var visibility = new ApiDocVisibility([Profile("erp", "POST /api/v1/readings")]);

        Assert.False(visibility.IsPublic(ApiDocEndpointKey.Create("POST /api/v1/readings")));
        Assert.True(visibility.IsPublic(ApiDocEndpointKey.Create("GET /api/v1/meters")));
    }

    [Fact]
    public void Profile_Sees_Its_Own_Endpoints_And_What_It_Inherits()
    {
        var parent = Profile("base", "GET /api/v1/sites");
        var child = Profile("erp", "POST /api/v1/readings");
        child.InheritFrom(ApiDocInheritance.Profile, parent.Id);
        parent.InheritFrom(ApiDocInheritance.Public, null);
        var isolated = Profile("bank", "GET /api/v1/invoices");
        var visibility = new ApiDocVisibility([parent, child, isolated]);

        Assert.True(visibility.IsVisibleInProfile(ApiDocEndpointKey.Create("POST /api/v1/readings"), child.Id));
        Assert.True(visibility.IsVisibleInProfile(ApiDocEndpointKey.Create("GET /api/v1/sites"), child.Id));
        Assert.True(visibility.IsVisibleInProfile(ApiDocEndpointKey.Create("GET /api/v1/meters"), child.Id));
        Assert.False(visibility.IsVisibleInProfile(ApiDocEndpointKey.Create("GET /api/v1/invoices"), child.Id));
        Assert.False(visibility.IsVisibleInProfile(ApiDocEndpointKey.Create("GET /api/v1/meters"), isolated.Id));
        Assert.Equal([child.Id, parent.Id, null], visibility.OwnerChain(child.Id));
    }

    [Fact]
    public void Inheritance_Cycle_Does_Not_Loop()
    {
        var first = Profile("first", "GET /a");
        var second = Profile("second", "GET /b");
        first.InheritFrom(ApiDocInheritance.Profile, second.Id);
        second.InheritFrom(ApiDocInheritance.Profile, first.Id);

        var visibility = new ApiDocVisibility([first, second]);

        Assert.True(visibility.IsVisibleInProfile(ApiDocEndpointKey.Create("GET /b"), first.Id));
        Assert.False(visibility.IsVisibleInProfile(ApiDocEndpointKey.Create("GET /c"), first.Id));
    }

    private static (ApiDocAccessService Service, FakeTimeProvider Clock) AccessService()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero));
        var service = new ApiDocAccessService(
            new EphemeralDataProtectionProvider(),
            new PasswordHasher<ApiDocProfile>(),
            Options.Create(new EksenApiDocsOptions()),
            clock);
        return (service, clock);
    }

    private static ApiDocProfile PasswordProfile(string password)
    {
        var profile = Profile("erp", "GET /a");
        profile.UsePasswordAccess(PasswordHash.Create(new PasswordHasher<ApiDocProfile>().HashPassword(profile, password)));
        return profile;
    }

    private static HttpContext WithHeader(string token)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Api-Docs-Access"] = token;
        return context;
    }

    [Fact]
    public async Task Password_Token_Opens_The_Profile_Until_It_Expires()
    {
        var (service, clock) = AccessService();
        var profile = PasswordProfile("Kayseri-2026-erp");

        var token = await service.IssueAsync(profile, "Kayseri-2026-erp");

        Assert.True(service.CanRead(profile, WithHeader(token.Token)));
        clock.Advance(TimeSpan.FromHours(13));
        Assert.False(service.CanRead(profile, WithHeader(token.Token)));
    }

    [Fact]
    public async Task Changing_The_Password_Invalidates_Issued_Tokens()
    {
        var (service, _) = AccessService();
        var profile = PasswordProfile("Kayseri-2026-erp");
        var token = await service.IssueAsync(profile, "Kayseri-2026-erp");

        profile.UsePasswordAccess(PasswordHash.Create(new PasswordHasher<ApiDocProfile>().HashPassword(profile, "Talas-2026-new")));

        Assert.False(service.CanRead(profile, WithHeader(token.Token)));
    }

    [Fact]
    public async Task Wrong_Password_And_Another_Profiles_Token_Are_Refused()
    {
        var (service, _) = AccessService();
        var profile = PasswordProfile("Kayseri-2026-erp");
        var other = PasswordProfile("Kayseri-2026-erp");
        var otherToken = await service.IssueAsync(other, "Kayseri-2026-erp");

        await Assert.ThrowsAsync<EksenException>(() => service.IssueAsync(profile, "wrong-password"));
        Assert.False(service.CanRead(profile, WithHeader(otherToken.Token)));
    }

    [Fact]
    public void Sign_In_Profile_Requires_Its_Client_And_One_Of_Its_Companies()
    {
        var (service, _) = AccessService();
        var tenant = EksenTenantId.NewId();
        var profile = Profile("erp", "GET /a");
        profile.UseSignInAccess(ApiDocClientId.Create("partner-erp"), [tenant]);

        HttpContext Reader(string clientId, string? tenantId)
        {
            var claims = new List<Claim> { new("client_id", clientId) };
            if (tenantId != null)
            {
                claims.Add(new Claim("tenant_id", tenantId));
            }

            return new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")) };
        }

        Assert.True(service.CanRead(profile, Reader("partner-erp", tenant.Value.ToString())));
        Assert.True(service.CanRead(profile, Reader("partner-erp", null)));
        Assert.False(service.CanRead(profile, Reader("dashboard", tenant.Value.ToString())));
        Assert.False(service.CanRead(profile, Reader("partner-erp", EksenTenantId.NewId().Value.ToString())));
        Assert.False(service.CanRead(profile, new DefaultHttpContext()));
    }
}
