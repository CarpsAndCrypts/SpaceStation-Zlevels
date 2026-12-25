using System.Threading.Tasks;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
using NUnit.Framework;

namespace Content.Tests.Shared.ZL.Physics3D;

[TestFixture]
public sealed class ZLBepuTest
{
    /// <summary>Drops a 1 m box from 3 m onto a floor whose top is at Z = 0 and returns its final height.</summary>
    private static float Drop()
    {
        var space = new Space();
        space.ForceUpdater.Gravity = new Vector3(0, 0, -24.5f);
        space.TimeStepSettings.TimeStepDuration = 1f / 30f;
        space.Add(new Box(new Vector3(0, 0, -0.5f), 10, 10, 1));
        var box = new Box(new Vector3(0, 0, 3), 1, 1, 1, 10);
        space.Add(box);

        for (var i = 0; i < 150; i++)
        {
            space.Update();
        }

        return box.Position.Z;
    }

    [Test]
    public void ABoxFallsAndRestsOnTheFloor()
    {
        Assert.That(Drop(), Is.EqualTo(0.5f).Within(0.05f));
    }

    [Test]
    public void ASecondWorldBehavesLikeTheFirst()
    {
        var first = Drop();
        var second = Drop();

        Assert.That(second, Is.EqualTo(first).Within(0.001f));
    }

    /// <summary>The same drop onto a triangle mesh, whose queries use BEPU's shared pools.</summary>
    private static float DropOnMesh()
    {
        var space = new Space();
        space.ForceUpdater.Gravity = new Vector3(0, 0, -24.5f);
        space.TimeStepSettings.TimeStepDuration = 1f / 30f;
        var corners = new[]
        {
            new Vector3(-5, -5, 0), new Vector3(5, -5, 0), new Vector3(5, 5, 0), new Vector3(-5, 5, 0),
        };
        space.Add(new StaticMesh(corners, new[] { 0, 1, 2, 0, 2, 3 }));
        var box = new Box(new Vector3(0, 0, 3), 1, 1, 1, 10);
        space.Add(box);

        for (var i = 0; i < 150; i++)
        {
            space.Update();
        }

        return box.Position.Z;
    }

    [Test]
    public async Task TwoThreadsSteppingAtOnceDoNotCorruptEachOther()
    {
        for (var round = 0; round < 20; round++)
        {
            var results = await Task.WhenAll(Task.Run(Drop), Task.Run(Drop), Task.Run(DropOnMesh), Task.Run(DropOnMesh));
            Assert.That(results, Is.All.EqualTo(0.5f).Within(0.05f));
        }
    }
}
