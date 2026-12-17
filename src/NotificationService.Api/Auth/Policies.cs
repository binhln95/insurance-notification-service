using NotificationService.Application.Common.Security;

namespace NotificationService.Api.Auth;

/// <summary>
/// Authorization policy names used by the GraphQL operations (<c>[Authorize(Policy = ...)]</c>). Each requires an authenticated
/// caller with a tenant and any one of the permissions in <see cref="NotificationPermissions.Policies.AnyOf"/>. The gateway does
/// not authorize: this service does, and the handlers add the recipient check (a customer only touches its own data).
/// </summary>
public static class Policies
{
    public const string ViewNotifications = NotificationPermissions.Policies.ViewNotifications;
    public const string ViewTemplates = NotificationPermissions.Policies.ViewTemplates;
    public const string SendNotification = NotificationPermissions.Policies.SendNotification;
    public const string ManageNotifications = NotificationPermissions.Policies.ManageNotifications;
    public const string ManagePreferences = NotificationPermissions.Policies.ManagePreferences;
    public const string ManageRecipients = NotificationPermissions.Policies.ManageRecipients;

    public static void AddNotificationPolicies(this Microsoft.AspNetCore.Authorization.AuthorizationOptions options)
    {
        foreach (var (name, permissions) in NotificationPermissions.Policies.AnyOf)
        {
            options.AddPolicy(name, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(IdentityClaims.TenantId)
                .RequireClaim(IdentityClaims.Permission, permissions));
        }
    }
}
