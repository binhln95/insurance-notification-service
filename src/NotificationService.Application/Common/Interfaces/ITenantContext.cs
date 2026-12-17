using NotificationService.Application.Common.Exceptions;

namespace NotificationService.Application.Common.Interfaces;

/// <summary>
/// The tenant the current unit of work acts for: from the caller's access token in a request, or from the
/// event envelope when a background consumer handles a message (see <see cref="ITenantScope"/>).
/// Persistence filters every query by it, so one tenant never reads another's data.
/// </summary>
public interface ITenantContext
{
    /// <summary><c>null</c> when there is no tenant (anonymous caller, token without <c>tenant_id</c>).</summary>
    Guid? TenantId { get; }
}

/// <summary>
/// Sets the tenant for the current DI scope when there is no request token: message consumers and background jobs
/// call it before sending a command. Overrides the token's tenant for the rest of the scope.
/// </summary>
public interface ITenantScope
{
    void Use(Guid tenantId);
}

public static class TenantContextExtensions
{
    public static Guid RequireTenantId(this ITenantContext context) =>
        context.TenantId ?? throw new ForbiddenException("TENANT_REQUIRED", "The access token does not identify a tenant.");
}
