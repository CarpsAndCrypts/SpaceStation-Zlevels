using Content.Shared.ZL.Shuttles;

namespace Content.IntegrationTests.Tests.ZL.Shuttles;

/// <summary>How large a shuttle is drawn through its climb: growing as it rises, shrinking back as it sinks.</summary>
[TestFixture]
[TestOf(typeof(ZLShuttleClimbScale))]
public sealed class ZLShuttleClimbScaleTest
{
    [TestCase(1, 0f, 1f)]
    [TestCase(1, 0.5f, 1.125f)]
    [TestCase(1, 1f, 1.25f)]
    [TestCase(1, 2f, 1.25f)]
    [TestCase(-1, 0f, 1.25f)]
    [TestCase(-1, 1f, 1f)]
    public void TheShipGrowsAsItRisesAndShrinksBackAsItSinks(int offset, float progress, float expected)
    {
        Assert.That(ZLShuttleClimbScale.Factor(offset, progress), Is.EqualTo(expected).Within(0.0001f));
    }
    [TestCase(-1, 0f, 1f)]
    [TestCase(-1, 0.5f, 0.9f)]
    [TestCase(-1, 1f, 0.8f)]
    [TestCase(1, 1f, 1.25f)]
    public void ShrinkingInPlaceGoesBelowItsOwnSize(int offset, float progress, float expected)
    {
        Assert.That(ZLShuttleClimbScale.Factor(offset, progress, shrinkInPlace: true), Is.EqualTo(expected).Within(0.0001f));
    }
}
