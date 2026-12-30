using Testalume.Modules.Catalog;
using Testalume.Modules.TestCases.Domain;

namespace Testalume.Modules.TestCases;

/// <summary>TestCase Library.</summary>
public sealed class TestCaseModule() : ContentModule<TestCaseDetails, TestCaseDetailsDto>("test-case-library", "test-case")
{
    protected override void Apply(TestCaseDetailsDto content, TestCaseDetails details)
    {
        details.Objective = content.Objective;
        details.TestType = content.TestType;
        details.Risk = content.Risk;
        details.Priority = content.Priority;
        details.Preconditions = content.Preconditions.ToList();
        details.Steps = content.Steps
            .Select(s => new TestStep { Order = s.Order, Action = s.Action, ExpectedResult = s.ExpectedResult })
            .ToList();
    }

    protected override TestCaseDetailsDto ToDto(TestCaseDetails details) => new()
    {
        Objective = details.Objective,
        TestType = details.TestType,
        Risk = details.Risk,
        Priority = details.Priority,
        Preconditions = details.Preconditions,
        Steps = details.Steps.OrderBy(s => s.Order)
            .Select(s => new TestCaseStepDto { Order = s.Order, Action = s.Action, ExpectedResult = s.ExpectedResult })
            .ToList()
    };

    protected override IEnumerable<string> SearchableTexts(TestCaseDetails details) =>
        [
            .. new[] { details.Objective }.OfType<string>(),
            .. details.Preconditions,
            .. details.Steps.SelectMany(s => new[] { s.Action, s.ExpectedResult })
        ];
}
