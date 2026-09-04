using System.Reflection;
using FluentAssertions;
using Xunit;

namespace Marketwatch.Core.Tests;

/// <summary>
/// Marketwatch.Core carries the whole calculation chain (grouping, statistics, fees, scoring).
/// It must stay free of infrastructure so every number can be verified without a database, a
/// network or a UI thread. This is enforced here instead of relying on discipline alone.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenReferencePrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Extensions.Hosting",
        "Avalonia",
        "System.Net.Http",
        "AngleSharp",
        "Serilog",
    ];

    [Fact]
    public void Core_does_not_reference_infrastructure_assemblies()
    {
        Assembly core = Assembly.Load("Marketwatch.Core");

        IEnumerable<string> referenced = core.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty);

        IEnumerable<string> violations = referenced.Where(name =>
            ForbiddenReferencePrefixes.Any(forbidden =>
                name.StartsWith(forbidden, StringComparison.Ordinal)));

        violations.Should().BeEmpty(
            "Marketwatch.Core must remain testable without database, network or UI");
    }
}
