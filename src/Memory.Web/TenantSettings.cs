namespace Memory.Web;

/// <summary>
/// Backwards-compat dev settings. Used by <see cref="BearerTokenHandler"/> as a
/// fallback when no API key is configured via the Login page — sends X-Memory-*
/// headers with the values below. In any non-dev deployment, set the API key
/// through the /login page; the GUIDs here become irrelevant.
/// </summary>
public sealed class TenantSettings
{
    public string ApiBaseUrl { get; set; } = "http://localhost:5221/";
    public Guid OrganizationId { get; set; }
    public Guid UserId { get; set; }
    public Guid ProjectId { get; set; }
}
