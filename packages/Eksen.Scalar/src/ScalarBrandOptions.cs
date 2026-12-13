namespace Eksen.Scalar;

/// <summary>
/// Options for the brand plugin (<see cref="EksenScalarExtensions.WithEksenBrandPlugin"/>): the brand the reference
/// was opened for and the API address that brand is served at. One server that answers for several brands passes the
/// brand it resolved from the request host, so every call the reference makes reaches that brand.
/// </summary>
public sealed class ScalarBrandOptions
{
    /// <summary>
    /// Key of the brand. When set, it is sent in <see cref="HeaderName"/> on every API call.
    /// </summary>
    public string? Key { get; set; }

    /// <summary>
    /// Request header that carries <see cref="Key"/>.
    /// </summary>
    public string HeaderName { get; set; } = "X-Brand";

    /// <summary>
    /// Absolute base address of the brand's API (for example <c>https://api.harbor.example</c>). When set, it becomes
    /// the reference's server and API calls the reference addresses to its own origin are sent there instead.
    /// </summary>
    public string? ApiBaseUrl { get; set; }

    /// <summary>
    /// Description shown for <see cref="ApiBaseUrl"/> in the server picker.
    /// </summary>
    public string? ServerDescription { get; set; }

    /// <summary>
    /// Path prefixes of the calls the plugin handles. Calls to other paths (the OpenAPI document, assets) are left as
    /// they are.
    /// </summary>
    public List<string> ApiPathPrefixes { get; set; } = ["/api/"];
}
