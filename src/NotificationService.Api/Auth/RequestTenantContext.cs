using NotificationService.Application.Common.Interfaces;

namespace NotificationService.Api.Auth;

/// <summary>
/// The tenant of the current scope: set explicitly by a message consumer or background job (<see cref="ITenantScope"/>),
/// otherwise the <c>tenant_id</c> claim of the validated access token.
/// </summary>
internal sealed class RequestTenantContext(IHttpContextAccessor accessor) : ITenantContext, ITenantScope
{
    private Guid? _explicit;

    public Guid? TenantId =>
        _explicit ?? (Guid.TryParse(accessor.HttpContext?.User.FindFirst(IdentityClaims.TenantId)?.Value, out var id) ? id : null);

    public void Use(Guid tenantId) => _explicit = tenantId;
}
