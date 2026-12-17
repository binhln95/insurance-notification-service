using System.ComponentModel.DataAnnotations;

namespace NotificationService.Api.Auth;

/// <summary>How to trust access tokens from insurance-identity-service. Bound from the "Jwt" section.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>
    /// URL this service uses to reach Identity (e.g. <c>http://localhost:5007</c>, or an internal host name).
    /// Discovery (<c>/.well-known/openid-configuration</c>) and the signing keys (JWKS) are downloaded from it.
    /// </summary>
    [Required]
    [Url]
    public string Authority { get; set; } = null!;

    /// <summary>Expected <c>iss</c> claim, as written in the token. It need not equal <see cref="Authority"/>.</summary>
    [Required]
    public string Issuer { get; set; } = null!;

    /// <summary>Expected <c>aud</c> claim.</summary>
    [Required]
    public string Audience { get; set; } = null!;

    /// <summary>Refuse a plain-HTTP authority. Set to false only in development or for internal-network calls.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;
}

/// <summary>Claim names in Identity access tokens.</summary>
public static class IdentityClaims
{
    public const string Subject = "sub";
    public const string TenantId = "tenant_id";
    public const string Role = "role";
    public const string Permission = "permission";

    /// <summary>Set on end-customer tokens only: the customer the caller is. Agents and staff have none.</summary>
    public const string CustomerId = "customer_id";
}
