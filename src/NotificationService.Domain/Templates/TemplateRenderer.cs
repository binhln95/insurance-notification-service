using System.Net;
using System.Text.RegularExpressions;
using NotificationService.Domain.Common;

namespace NotificationService.Domain.Templates;

/// <summary>
/// Fills <c>{{Variable}}</c> placeholders (business document 3.4). Names are letters, digits, '_' and '.', case-insensitive.
/// Rendering is strict: a variable the data does not provide is an error (an invalid template configuration, a permanent
/// failure), never an empty gap in a customer's message. Values are HTML-encoded in HTML bodies, so event data cannot inject
/// markup or links into an email.
/// </summary>
public static partial class TemplateRenderer
{
    public const string SyntaxErrorCode = "template.syntax_error";
    public const string MissingVariableCode = "template.variable_missing";

    /// <summary>The variable names a template uses, in order of first use. Throws on a malformed placeholder.</summary>
    public static IReadOnlyList<string> Variables(string? template)
    {
        if (string.IsNullOrEmpty(template))
        {
            return [];
        }

        var withoutValid = Placeholder().Replace(template, string.Empty);
        if (withoutValid.Contains("{{", StringComparison.Ordinal) || withoutValid.Contains("}}", StringComparison.Ordinal))
        {
            throw new DomainException(SyntaxErrorCode,
                "The template has a malformed placeholder: use {{Name}} with letters, digits, '_' or '.'.");
        }

        return Placeholder().Matches(template)
            .Select(m => m.Groups["name"].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <exception cref="DomainException"><see cref="MissingVariableCode"/> when the data lacks a variable.</exception>
    public static string Render(string template, IReadOnlyDictionary<string, string?> variables, bool htmlEncode)
    {
        var missing = Variables(template).Where(name => !TryGet(variables, name, out _)).ToList();
        if (missing.Count > 0)
        {
            throw new DomainException(MissingVariableCode, $"No value for {string.Join(", ", missing.Select(m => "{{" + m + "}}"))}.");
        }

        return Placeholder().Replace(template, match =>
        {
            TryGet(variables, match.Groups["name"].Value, out var value);
            return htmlEncode ? WebUtility.HtmlEncode(value) : value;
        });
    }

    private static bool TryGet(IReadOnlyDictionary<string, string?> variables, string name, out string value)
    {
        if (variables.TryGetValue(name, out var direct) && direct is not null)
        {
            value = direct;
            return true;
        }

        foreach (var (key, candidate) in variables)
        {
            if (candidate is not null && string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = candidate;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    [GeneratedRegex(@"\{\{\s*(?<name>[A-Za-z][A-Za-z0-9_.]*)\s*\}\}")]
    private static partial Regex Placeholder();
}
