using HotChocolate.Execution;
using NotificationService.Application.Common.Exceptions;
using NotificationService.Domain.Common;

namespace NotificationService.Api.GraphQL.Errors;

/// <summary>Maps Application- and Domain-layer exceptions to GraphQL errors with a stable <c>extensions.code</c>.</summary>
public sealed class ApplicationErrorFilter : IErrorFilter
{
    public IError OnError(IError error) => error.Exception switch
    {
        ValidationException ex => ErrorBuilder.FromError(error)
            .SetMessage(ex.Message)
            .SetCode("VALIDATION_ERROR")
            .SetExtension("errors", ToSerializable(ex.Errors))
            .SetException(null)
            .Build(),

        NotFoundException ex => ErrorBuilder.FromError(error)
            .SetMessage(ex.Message)
            .SetCode("NOT_FOUND")
            .SetExtension("resource", ex.Resource)
            .SetExtension("key", ex.Key)
            .SetException(null)
            .Build(),

        ConflictException ex => ErrorBuilder.FromError(error)
            .SetMessage(ex.Message)
            .SetCode("CONFLICT")
            .SetExtension("reason", ex.Code)
            .SetException(null)
            .Build(),

        ConcurrencyException ex => ErrorBuilder.FromError(error)
            .SetMessage(ex.Message)
            .SetCode("CONCURRENCY_CONFLICT")
            .SetException(null)
            .Build(),

        ForbiddenException ex => ErrorBuilder.FromError(error)
            .SetMessage(ex.Message)
            .SetCode(ex.Code)
            .SetException(null)
            .Build(),

        DomainException ex => ErrorBuilder.FromError(error)
            .SetMessage(ex.Message)
            .SetCode("DOMAIN_ERROR")
            .SetExtension("reason", ex.Code)
            .SetException(null)
            .Build(),

        _ => error,
    };

    // The GraphQL result serializer only understands primitives, lists and string-keyed dictionaries.
    private static List<object?> ToSerializable(IReadOnlyDictionary<string, string[]> errors) =>
        errors
            .Select(e => (object?)new Dictionary<string, object?>
            {
                ["property"] = e.Key,
                ["messages"] = e.Value.Cast<object?>().ToList(),
            })
            .ToList();
}
