using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.TestCases.Domain;

/// <summary>Ordem de execução.</summary>
public enum TestCasePriority { P0, P1, P2, P3 }

public enum TestCaseType { Functional, Performance, Security, Accessibility, Usability, Compatibility }

/// <summary>Impacto se o cenário falhar.</summary>
public enum TestCaseRisk { Low, Medium, High }

public sealed class TestCaseDetails : VersionDetails
{
    public string? Objective { get; set; }
    public TestCaseType? TestType { get; set; }
    public TestCaseRisk? Risk { get; set; }
    public TestCasePriority Priority { get; set; }
    public List<string> Preconditions { get; set; } = [];
    public List<TestStep> Steps { get; set; } = [];
}

public sealed record TestStep
{
    public int Order { get; init; }
    public string Action { get; init; } = string.Empty;
    public string ExpectedResult { get; init; } = string.Empty;
}
