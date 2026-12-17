using NotificationService.Application.Common.Interfaces;

namespace NotificationService.Api.Auth;

/// <summary>The caller, from the claims of the validated access token.</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public string? UserId => accessor.HttpContext?.User.FindFirst(IdentityClaims.Subject)?.Value;

    public Guid? CustomerId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(IdentityClaims.CustomerId)?.Value, out var id) ? id : null;

    public bool HasPermission(string permission) =>
        accessor.HttpContext?.User.HasClaim(IdentityClaims.Permission, permission) ?? false;
}
