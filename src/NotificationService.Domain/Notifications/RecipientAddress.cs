using System.Text.RegularExpressions;
using NotificationService.Domain.Common;

namespace NotificationService.Domain.Notifications;

/// <summary>
/// Where a channel delivers: an email address, an E.164 phone number (+6591234567) or a device push token. A wrong address is a
/// permanent failure (business document 4.3), so it is refused before any provider is called.
/// </summary>
public static partial class RecipientAddress
{
    public const string InvalidCode = "recipient.invalid_address";
    public const int MaxLength = 4096;

    public static string Normalize(NotificationChannel channel, string? address)
    {
        var value = address?.Trim() ?? string.Empty;
        return channel switch
        {
            NotificationChannel.Email when value.Length <= 320 && EmailPattern().IsMatch(value) => value.ToLowerInvariant(),
            NotificationChannel.Sms when PhonePattern().IsMatch(Compact(value)) => Compact(value),
            NotificationChannel.Push when value.Length is > 0 and <= MaxLength && !value.Any(char.IsWhiteSpace) => value,
            _ => throw new DomainException(InvalidCode, $"'{Mask(value)}' is not a valid {channel} address."),
        };
    }

    public static bool IsValid(NotificationChannel channel, string? address)
    {
        try
        {
            Normalize(channel, address);
            return true;
        }
        catch (DomainException)
        {
            return false;
        }
    }

    /// <summary>For logs and error messages: <c>jo***@example.com</c>, <c>+65****4567</c>.</summary>
    public static string Mask(string? address)
    {
        if (string.IsNullOrEmpty(address))
        {
            return "(empty)";
        }

        var at = address.IndexOf('@');
        if (at > 0)
        {
            return address[..Math.Min(2, at)] + "***" + address[at..];
        }

        return address.Length <= 6 ? "***" : address[..3] + new string('*', Math.Min(address.Length - 7, 20)) + address[^4..];
    }

    private static string Compact(string value) => value.Replace(" ", string.Empty).Replace("-", string.Empty);

    // Deliberately simple: one '@', a dot in the domain, no spaces. The provider has the final word (bounces).
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$")]
    private static partial Regex PhonePattern();
}
