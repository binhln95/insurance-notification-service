using NotificationService.Application.Common.Exceptions;

namespace NotificationService.Application.Common.Interfaces;

/// <summary>The caller of the current request, from the validated access token.</summary>
public interface ICurrentUser
{
    /// <summary>Identity's user id (token <c>sub</c>); <c>null</c> for background work.</summary>
    string? UserId { get; }

    /// <summary>
    /// Set when the caller is an end customer (token claim <c>customer_id</c>): such a caller only sees its own notifications
    /// and preferences. Staff and internal services have none.
    /// </summary>
    Guid? CustomerId { get; }

    bool HasPermission(string permission);
}

public static class CurrentUserExtensions
{
    /// <summary>The caller's user id as a UUID, or <c>null</c> when the token's subject is not one (a service client).</summary>
    public static Guid? ActorId(this ICurrentUser user) => Guid.TryParse(user.UserId, out var id) && id != Guid.Empty ? id : null;

    public static bool IsCustomer(this ICurrentUser user) => user.CustomerId is not null;

    /// <summary>A customer may only act on itself; staff may act on any recipient of the tenant.</summary>
    public static void EnsureCanAccessRecipient(this ICurrentUser user, Guid? recipientId)
    {
        if (user.CustomerId is { } self && self != recipientId)
        {
            throw new ForbiddenException("RECIPIENT_FORBIDDEN", "A customer can only see and change its own notifications.");
        }
    }
}
