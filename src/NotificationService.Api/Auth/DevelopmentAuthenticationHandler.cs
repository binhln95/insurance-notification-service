using System.Security.Claims;
using System.Text.Encodings.Web;
using NotificationService.Application.Common.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace NotificationService.Api.Auth;

/// <summary>
/// TEMPORARY, development only (Auth:Disabled = true): no token is checked. Every request is signed in as a dev user, in the
/// tenant from the <c>X-Tenant-Id</c> header, or else Auth:DevTenantId. Headers to try the rules locally:
/// <list type="bullet">
///   <item><c>X-User-Id</c>: act as another user (e.g. a second staff member).</item>
///   <item><c>X-Customer-Id</c>: act as that customer: only its notifications and preferences are visible.</item>
///   <item><c>X-Permissions</c>: comma-separated permissions instead of all notification permissions, e.g. <c>notification:read,notification:preference</c>.</item>
/// </list>
/// Program.cs refuses to start with it outside the Development environment.
/// </summary>
internal sealed class DevelopmentAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Development";
    public const string TenantHeader = "X-Tenant-Id";
    public const string CustomerHeader = "X-Customer-Id";
    public const string UserHeader = "X-User-Id";
    public const string PermissionsHeader = "X-Permissions";
    public static readonly Guid DefaultTenantId = Guid.Parse("00000000-0000-0000-0000-00000000d001");
    public static readonly Guid DevUserId = Guid.Parse("00000000-0000-0000-0000-0000000000de");

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var tenantId = Guid.TryParse(Request.Headers[TenantHeader], out var fromHeader)
            ? fromHeader
            : configuration.GetValue<Guid?>("Auth:DevTenantId") ?? DefaultTenantId;

        var claims = new List<Claim>
        {
            new(IdentityClaims.Subject, Guid.TryParse(Request.Headers[UserHeader], out var user) ? user.ToString() : DevUserId.ToString()),
            new(IdentityClaims.TenantId, tenantId.ToString()),
            new(IdentityClaims.Role, "DEV"),
        };
        if (Guid.TryParse(Request.Headers[CustomerHeader], out var customerId))
        {
            claims.Add(new Claim(IdentityClaims.CustomerId, customerId.ToString()));
        }

        var requested = Request.Headers[PermissionsHeader].ToString();
        var permissions = string.IsNullOrWhiteSpace(requested)
            ? NotificationPermissions.All
            : requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        claims.AddRange(permissions.Select(p => new Claim(IdentityClaims.Permission, p)));

        var identity = new ClaimsIdentity(claims, SchemeName, IdentityClaims.Subject, IdentityClaims.Role);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
