using CleanArchitectureBase.Application.Reviews.Limits;

namespace CleanArchitectureBase.Application.UnitTests.Reviews;

[TestFixture]
public class ReviewQuotaTests
{
    [Test]
    public void TryTake_StopsWhenAnyNodeOnPathIsExhausted()
    {
        Guid f = Guid.NewGuid();
        Guid s1 = Guid.NewGuid();
        Guid s2 = Guid.NewGuid();
        ReviewQuota quota = new ReviewQuota(10, new Dictionary<Guid, int> { [f] = 2 });

        quota.TryTake(new[] { f, s1 }).Should().BeTrue();
        quota.TryTake(new[] { f, s1 }).Should().BeTrue();
        quota.TryTake(new[] { f, s1 }).Should().BeFalse();
        quota.TryTake(new[] { s2 }).Should().BeTrue();
        quota.GlobalRemaining.Should().Be(7);
    }

    [Test]
    public void TryTake_GlobalCapsEverything()
    {
        ReviewQuota quota = new ReviewQuota(1, new Dictionary<Guid, int>());
        Guid[] path = { Guid.NewGuid() };

        quota.TryTake(path).Should().BeTrue();
        quota.TryTake(path).Should().BeFalse();
    }

    [Test]
    public void TakeMany_IsMinOfCountGlobalAndPath()
    {
        Guid x = Guid.NewGuid();
        Guid f = Guid.NewGuid();
        Guid s = Guid.NewGuid();
        Guid s2 = Guid.NewGuid();
        ReviewQuota quota = new ReviewQuota(30, new Dictionary<Guid, int> { [x] = 25, [f] = 10, [s] = 40 });

        quota.TakeMany(new[] { x, f, s }, 15).Should().Be(10);
        quota.TakeMany(new[] { x, s2 }, 20).Should().Be(15);
        quota.GlobalRemaining.Should().Be(5);
    }

    [Test]
    public void ZeroLimitBlocks()
    {
        Guid f = Guid.NewGuid();
        Guid s = Guid.NewGuid();
        ReviewQuota quota = new ReviewQuota(10, new Dictionary<Guid, int> { [f] = 0 });

        quota.TryTake(new[] { f, s }).Should().BeFalse();
        quota.TakeMany(new[] { f, s }, 5).Should().Be(0);
        quota.GlobalRemaining.Should().Be(10);
    }

    [Test]
    public void NegativeRemainingIsTreatedAsZero()
    {
        Guid f = Guid.NewGuid();
        ReviewQuota negativeNode = new ReviewQuota(10, new Dictionary<Guid, int> { [f] = -3 });
        ReviewQuota negativeGlobal = new ReviewQuota(-1, new Dictionary<Guid, int>());

        negativeNode.TryTake(new[] { f }).Should().BeFalse();
        negativeNode.RemainingFor(new[] { f }).Should().Be(0);
        negativeGlobal.GlobalRemaining.Should().Be(0);
        negativeGlobal.TakeMany(new[] { Guid.NewGuid() }, 4).Should().Be(0);
    }

    [Test]
    public void RemainingFor_IsMinOfGlobalAndLimitedNodes()
    {
        Guid f = Guid.NewGuid();
        Guid s = Guid.NewGuid();
        ReviewQuota quota = new ReviewQuota(8, new Dictionary<Guid, int> { [f] = 5 });

        quota.RemainingFor(new[] { f, s }).Should().Be(5);
        quota.RemainingFor(new[] { s }).Should().Be(8);
        quota.RemainingFor(Array.Empty<Guid>()).Should().Be(8);
    }

    [Test]
    public void GreedyOrderDoesNotChangeTotal()
    {
        Guid f = Guid.NewGuid();
        Guid s1 = Guid.NewGuid();
        Guid s2 = Guid.NewGuid();
        Dictionary<Guid, int> limits = new Dictionary<Guid, int> { [f] = 5, [s1] = 4, [s2] = 4 };
        Guid[] pathA = { f, s1 };
        Guid[] pathB = { f, s2 };

        ReviewQuota interleaved = new ReviewQuota(100, limits);
        int interleavedTotal = 0;
        bool progressed = true;
        while (progressed)
        {
            bool a = interleaved.TryTake(pathA);
            bool b = interleaved.TryTake(pathB);
            interleavedTotal += (a ? 1 : 0) + (b ? 1 : 0);
            progressed = a || b;
        }

        ReviewQuota bulk = new ReviewQuota(100, limits);
        int bulkTotal = bulk.TakeMany(pathA, 100) + bulk.TakeMany(pathB, 100);

        interleavedTotal.Should().Be(5);
        bulkTotal.Should().Be(interleavedTotal);
        bulk.GlobalRemaining.Should().Be(interleaved.GlobalRemaining);
    }

    [Test]
    public void HasNodeLimits_TrueOnlyWhenSomeNodeIsLimited()
    {
        new ReviewQuota(10, new Dictionary<Guid, int>()).HasNodeLimits.Should().BeFalse();
        new ReviewQuota(10, new Dictionary<Guid, int> { [Guid.NewGuid()] = 3 }).HasNodeLimits.Should().BeTrue();
    }
}
