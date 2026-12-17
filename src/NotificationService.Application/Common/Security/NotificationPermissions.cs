namespace NotificationService.Application.Common.Security;

/// <summary>
/// Permission codes of the notification operations, and the roles of business document 8.3 they serve:
/// <list type="table">
///   <item><term>Customer</term><description>notification:read and notification:preference, limited to itself (token customer_id)</description></item>
///   <item><term>SupportAgent</term><description>notification:read</description></item>
///   <item><term>NotificationAdministrator</term><description>notification:read, notification:manage (templates, retry, cancel, recipients, any preference)</description></item>
///   <item><term>InternalService</term><description>notification:send (template-based requests only, never free content)</description></item>
/// </list>
/// Identity's RBAC catalog must grant these codes to the matching roles (see README, "Permissions").
/// </summary>
public static class NotificationPermissions
{
    public const string Read = "notification:read";
    public const string Send = "notification:send";
    public const string Manage = "notification:manage";
    public const string Preference = "notification:preference";

    public static readonly IReadOnlyList<string> All = [Read, Send, Manage, Preference];

    /// <summary>Authorization policies of the GraphQL operations; each is satisfied by any one of its permissions.</summary>
    public static class Policies
    {
        public const string ViewNotifications = "notifications.view";
        public const string ViewTemplates = "notifications.templates.view";
        public const string SendNotification = "notifications.send";
        public const string ManageNotifications = "notifications.manage";
        public const string ManagePreferences = "notifications.preferences";
        public const string ManageRecipients = "notifications.recipients";

        public static readonly IReadOnlyDictionary<string, string[]> AnyOf = new Dictionary<string, string[]>
        {
            [ViewNotifications] = [Read, Manage],
            [ViewTemplates] = [Read, Manage, Send],
            [SendNotification] = [Send],
            [ManageNotifications] = [Manage],
            [ManagePreferences] = [Preference, Manage],
            // The services that own customer and user data keep the recipient directory current.
            [ManageRecipients] = [Send, Manage],
        };
    }
}
