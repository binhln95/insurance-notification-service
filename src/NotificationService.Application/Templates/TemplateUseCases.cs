using FluentValidation;
using NotificationService.Application.Common.Exceptions;
using NotificationService.Application.Common.Interfaces;
using NotificationService.Application.Common.Messaging;
using NotificationService.Application.Common.Models;
using NotificationService.Domain.Notifications;
using NotificationService.Domain.Templates;

namespace NotificationService.Application.Templates;

public sealed record NotificationTemplateDto(
    Guid Id,
    Guid? TenantId,
    bool IsPlatformDefault,
    string Code,
    string Name,
    NotificationChannel Channel,
    NotificationCategory Category,
    string Language,
    int Version,
    string? SubjectTemplate,
    string BodyTemplate,
    IReadOnlyList<string> Variables,
    TemplateStatus Status,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static NotificationTemplateDto From(NotificationTemplate t) =>
        new(t.Id, t.TenantId, t.IsPlatformDefault, t.Code, t.Name, t.Channel, t.Category, t.Language, t.Version, t.SubjectTemplate,
            t.BodyTemplate,
            TemplateRenderer.Variables(t.SubjectTemplate).Concat(TemplateRenderer.Variables(t.BodyTemplate))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            t.Status, t.CreatedAt, t.UpdatedAt);
}

// ------------------------------------------------------------------------------------------------- commands

/// <summary>
/// Version 1 of a template owned by the caller's tenant. A tenant that wants to change a platform default calls
/// updateNotificationTemplate on it instead: that creates the tenant's own copy.
/// </summary>
public sealed record CreateNotificationTemplateCommand(
    string Code, string Name, NotificationChannel Channel, NotificationCategory Category, string Language, string? SubjectTemplate,
    string BodyTemplate, bool Activate) : ICommand<NotificationTemplateDto>;

/// <summary>
/// New content for a template: always a new version (versions are immutable). On a platform default, creates the tenant's own
/// copy, which then takes precedence for that tenant.
/// </summary>
public sealed record UpdateNotificationTemplateCommand(
    Guid TemplateId, string? Name, NotificationCategory? Category, string? SubjectTemplate, string BodyTemplate, bool Activate)
    : ICommand<NotificationTemplateDto>;

public sealed record ActivateNotificationTemplateCommand(Guid TemplateId) : ICommand<NotificationTemplateDto>;

/// <summary>Deactivates a tenant template; the tenant falls back to the platform default, if there is one.</summary>
public sealed record DeactivateNotificationTemplateCommand(Guid TemplateId) : ICommand<NotificationTemplateDto>;

internal sealed class CreateNotificationTemplateValidator : AbstractValidator<CreateNotificationTemplateCommand>
{
    public CreateNotificationTemplateValidator()
    {
        RuleFor(c => c.Code).NotEmpty().MaximumLength(100);
        RuleFor(c => c.Name).NotEmpty().MaximumLength(200);
        RuleFor(c => c.Language).NotEmpty().MaximumLength(10);
        RuleFor(c => c.BodyTemplate).NotEmpty();
    }
}

internal sealed class UpdateNotificationTemplateValidator : AbstractValidator<UpdateNotificationTemplateCommand>
{
    public UpdateNotificationTemplateValidator()
    {
        RuleFor(c => c.Name).MaximumLength(200);
        RuleFor(c => c.BodyTemplate).NotEmpty();
    }
}

internal sealed class TemplateCommandHandlers(
    IRepository<NotificationTemplate, Guid> templates,
    IUnitOfWork unitOfWork,
    ITenantContext tenant,
    IDateTimeProvider clock)
    : ICommandHandler<CreateNotificationTemplateCommand, NotificationTemplateDto>,
      ICommandHandler<UpdateNotificationTemplateCommand, NotificationTemplateDto>,
      ICommandHandler<ActivateNotificationTemplateCommand, NotificationTemplateDto>,
      ICommandHandler<DeactivateNotificationTemplateCommand, NotificationTemplateDto>
{
    public async Task<NotificationTemplateDto> Handle(CreateNotificationTemplateCommand request, CancellationToken cancellationToken)
    {
        var tenantId = tenant.RequireTenantId();
        var template = NotificationTemplate.Create(
            tenantId, request.Code, request.Name, request.Channel, request.Category, request.Language, request.SubjectTemplate,
            request.BodyTemplate, clock.UtcNow);

        var family = await templates.ListAsync(new TemplateFamilySpec(tenantId, template.Code, template.Channel, template.Language), cancellationToken);
        if (family.Count > 0)
        {
            throw new ConflictException("template.already_exists",
                $"Template {template.Code} ({template.Channel}, {template.Language}) exists; update it to create a new version.");
        }

        templates.Add(template);
        if (request.Activate)
        {
            template.Activate(clock.UtcNow);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationTemplateDto.From(template);
    }

    public async Task<NotificationTemplateDto> Handle(UpdateNotificationTemplateCommand request, CancellationToken cancellationToken)
    {
        var tenantId = tenant.RequireTenantId();
        var source = await Find(request.TemplateId, cancellationToken);
        var family = await templates.ListAsync(new TemplateFamilySpec(tenantId, source.Code, source.Channel, source.Language), cancellationToken);
        var now = clock.UtcNow;

        var next = source.IsPlatformDefault && family.Count == 0
            ? source.CopyForTenant(tenantId, request.Name, request.SubjectTemplate, request.BodyTemplate, now)
            : (family.FirstOrDefault() ?? source).NextVersion(
                family.Count == 0 ? source.Version : family.Max(t => t.Version), request.Name, request.Category, request.SubjectTemplate,
                request.BodyTemplate, now);

        templates.Add(next);
        if (request.Activate)
        {
            ActivateIn(family, next, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationTemplateDto.From(next);
    }

    public async Task<NotificationTemplateDto> Handle(ActivateNotificationTemplateCommand request, CancellationToken cancellationToken)
    {
        var template = await FindOwn(request.TemplateId, cancellationToken);
        var family = await templates.ListAsync(
            new TemplateFamilySpec(template.TenantId, template.Code, template.Channel, template.Language), cancellationToken);
        ActivateIn(family, template, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationTemplateDto.From(template);
    }

    public async Task<NotificationTemplateDto> Handle(DeactivateNotificationTemplateCommand request, CancellationToken cancellationToken)
    {
        var template = await FindOwn(request.TemplateId, cancellationToken);
        template.Deactivate(clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return NotificationTemplateDto.From(template);
    }

    /// <summary>One active version per family: the others are deactivated in the same transaction.</summary>
    private static void ActivateIn(IEnumerable<NotificationTemplate> family, NotificationTemplate active, DateTime now)
    {
        foreach (var other in family.Where(t => t.Id != active.Id && t.Status == TemplateStatus.Active))
        {
            other.Deactivate(now);
        }

        active.Activate(now);
    }

    private async Task<NotificationTemplate> Find(Guid id, CancellationToken cancellationToken) =>
        await templates.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException("NotificationTemplate", id);

    /// <summary>Platform defaults are maintained with the service's code; tenants change them through their own copy.</summary>
    private async Task<NotificationTemplate> FindOwn(Guid id, CancellationToken cancellationToken)
    {
        var template = await Find(id, cancellationToken);
        return template.IsPlatformDefault
            ? throw new ForbiddenException("TEMPLATE_PLATFORM_DEFAULT",
                "Platform default templates cannot be changed; update it to create your tenant's own version.")
            : template;
    }
}

// ------------------------------------------------------------------------------------------------- queries

public sealed record GetNotificationTemplateQuery(Guid Id) : IQuery<NotificationTemplateDto?>;

public sealed record GetNotificationTemplatesQuery(TemplateFilter Filter, int Page, int PageSize) : IQuery<PagedResult<NotificationTemplateDto>>;

internal sealed class GetNotificationTemplatesValidator : AbstractValidator<GetNotificationTemplatesQuery>
{
    public GetNotificationTemplatesValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 100);
    }
}

internal sealed class TemplateQueryHandlers(IReadRepository<NotificationTemplate, Guid> templates)
    : IQueryHandler<GetNotificationTemplateQuery, NotificationTemplateDto?>,
      IQueryHandler<GetNotificationTemplatesQuery, PagedResult<NotificationTemplateDto>>
{
    public async Task<NotificationTemplateDto?> Handle(GetNotificationTemplateQuery request, CancellationToken cancellationToken) =>
        await templates.GetByIdAsync(request.Id, cancellationToken) is { } t ? NotificationTemplateDto.From(t) : null;

    public async Task<PagedResult<NotificationTemplateDto>> Handle(GetNotificationTemplatesQuery request, CancellationToken cancellationToken)
    {
        var items = await templates.ListAsync(new TemplateSearchSpec(request.Filter, request.Page, request.PageSize), cancellationToken);
        var total = await templates.CountAsync(new TemplateSearchSpec(request.Filter), cancellationToken);
        return new PagedResult<NotificationTemplateDto>(items.Select(NotificationTemplateDto.From).ToList(), request.Page, request.PageSize, total);
    }
}
