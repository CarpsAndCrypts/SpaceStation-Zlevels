using Content.Client.ZL.Shuttles;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.ZL.Shuttles;

/// <summary>The shuttle console's level arrows and speed buttons build, fit the nav screen's side panel and start in Full.</summary>
[TestFixture]
[TestOf(typeof(ZLShuttleLevelControls))]
public sealed class ZLShuttleControlsTest : GameTest
{
    /// <summary>The width stock's nav screen gives its right-hand panel.</summary>
    private const float PanelWidth = 256f;

    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task TheButtonsFitThePanelAndStartInFull()
    {
        await Client.WaitAssertion(() =>
        {
            var helm = new ZLShuttleLevelControls();
            helm.Measure(new Vector2(PanelWidth, 4000f));
            helm.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(PanelWidth, helm.DesiredSize.Y)));

            Assert.Multiple(() =>
            {
                Assert.That(helm.DesiredSize.X, Is.LessThanOrEqualTo(PanelWidth + 0.5f), "It asks for no more than the panel is wide.");

                foreach (var button in new[] { helm.UpButton, helm.DownButton, helm.LandButton, helm.DockingButton, helm.CruiseButton, helm.FullButton })
                {
                    var right = button.GlobalPosition.X - helm.GlobalPosition.X + button.Width;
                    Assert.That(right, Is.LessThanOrEqualTo(PanelWidth + 0.5f), $"{button.Text} is inside the panel.");
                    Assert.That(button.Width, Is.GreaterThan(20f), $"{button.Text} has room.");
                }

                Assert.That(helm.FullButton.Pressed, "A shuttle starts in Full, stock speed.");
                Assert.That(helm.DockingButton.Pressed, Is.False);
                Assert.That(helm.CruiseButton.Pressed, Is.False);

                // With no helm to send from, nothing can be pressed.
                Assert.That(helm.UpButton.Disabled);
                Assert.That(helm.DockingButton.Disabled);
                Assert.That(helm.LandButton.Disabled);
                Assert.That(helm.LandButton.Text, Is.EqualTo(Robust.Shared.Localization.Loc.GetString("zl-shuttle-console-land")), "Off the ground the button lands.");
                Assert.That(helm.LevelLabel.Text, Is.EqualTo(Robust.Shared.Localization.Loc.GetString("zl-shuttle-console-no-levels")));
            });
        });
    }
}
