using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.TestCases.Domain;

public enum TestCasePriority { P0, P1, P2, P3 }

public sealed class TestCaseDetails : VersionDetails
{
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
