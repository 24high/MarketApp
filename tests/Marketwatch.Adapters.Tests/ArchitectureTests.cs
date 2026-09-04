using System.Reflection;
using FluentAssertions;
using Xunit;

namespace Marketwatch.Adapters.Tests;

/// <summary>
/// Adapters translate marketplace responses into domain DTOs. They may talk HTTP, but they must not
/// reach into persistence or the UI: a layout change on one marketplace has to stay a one-file change.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenReferencePrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "Avalonia",
    ];

    [Fact]
    public void Adapters_do_not_reference_persistence_or_ui()
    {
        Assembly adapters = Assembly.Load("Marketwatch.Adapters");

        IEnumerable<string> violations = adapters.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .Where(name => ForbiddenReferencePrefixes.Any(forbidden =>
                name.StartsWith(forbidden, StringComparison.Ordinal)));

        violations.Should().BeEmpty("adapters must not depend on persistence or the UI");
    }
}
