using CleanArchitectureBase.Application.Reviews.Flags;

namespace CleanArchitectureBase.Application.UnitTests.Reviews;

[TestFixture]
public class LeechRuleTests
{
    [TestCase(8, 8, true)]
    [TestCase(12, 8, true)]
    [TestCase(16, 8, true)]
    [TestCase(7, 8, false)]
    [TestCase(9, 8, false)]
    [TestCase(10, 8, false)]
    [TestCase(11, 8, false)]
    [TestCase(13, 8, false)]
    [TestCase(1, 1, true)]
    [TestCase(2, 1, true)]
    [TestCase(3, 1, true)]
    [TestCase(3, 3, true)]
    [TestCase(4, 3, true)]
    [TestCase(5, 3, true)]
    [TestCase(2, 3, false)]
    public void IsAlert_FollowsThresholdAndHalfStep(int lapses, int threshold, bool expected)
    {
        LeechRule.IsAlert(lapses, threshold).Should().Be(expected);
    }
}
