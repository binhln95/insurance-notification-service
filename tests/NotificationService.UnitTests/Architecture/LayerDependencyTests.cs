using System.Reflection;
using FluentAssertions;
using NetArchTest.Rules;

namespace NotificationService.UnitTests.Architecture;

/// <summary>Enforces the Clean Architecture dependency rule: dependencies only point inwards (business document 7.2).</summary>
public class LayerDependencyTests
{
    private const string ApplicationNs = "NotificationService.Application";
    private const string InfrastructureNs = "NotificationService.Infrastructure";
    private const string ApiNs = "NotificationService.Api";

    private static readonly Assembly DomainAssembly = typeof(NotificationService.Domain.Notifications.Notification).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(NotificationService.Application.DependencyInjection).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(NotificationService.Infrastructure.DependencyInjection).Assembly;

    [Fact]
    public void Domain_does_not_depend_on_other_layers_or_frameworks()
    {
        var result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(ApplicationNs, InfrastructureNs, ApiNs, "MediatR", "FluentValidation", "Microsoft.EntityFrameworkCore")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(Failing(result));
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_api_or_vendor_sdks()
    {
        var result = Types.InAssembly(ApplicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(InfrastructureNs, ApiNs, "Microsoft.EntityFrameworkCore", "Npgsql", "HotChocolate", "Amazon")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(Failing(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_api()
    {
        var result = Types.InAssembly(InfrastructureAssembly).ShouldNot().HaveDependencyOn(ApiNs).GetResult();

        result.IsSuccessful.Should().BeTrue(Failing(result));
    }

    [Fact]
    public void Handlers_are_sealed()
    {
        var result = Types.InAssembly(ApplicationAssembly)
            .That().HaveNameEndingWith("Handler").Or().HaveNameEndingWith("Handlers")
            .Should().BeSealed()
            .GetResult();

        result.IsSuccessful.Should().BeTrue(Failing(result));
    }

    [Fact]
    public void GraphQL_layer_does_not_use_persistence_or_providers_directly()
    {
        var result = Types.InAssembly(typeof(NotificationService.Api.GraphQL.Query).Assembly)
            .That().ResideInNamespace("NotificationService.Api.GraphQL")
            .ShouldNot().HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "NotificationService.Infrastructure", "Amazon")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(Failing(result));
    }

    private static string Failing(TestResult result) =>
        "violations: " + string.Join(", ", result.FailingTypeNames ?? []);
}
