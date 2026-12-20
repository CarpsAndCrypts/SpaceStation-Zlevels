// Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.

using System.Numerics;
using Content.Client.ZL.Shuttles;
using Content.IntegrationTests.Fixtures;
using Content.Shared.ZL.Shuttles;
using Content.Shared.Movement.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.ZL.Shuttles;

[TestFixture]
[TestOf(typeof(ZLShuttleClimbVisualsSystem))]
public sealed class ZLShuttleClimbVisualsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private async Task Frames(int count)
    {
        await Client.WaitPost(() =>
        {
            for (var i = 0; i < count; i++)
            {
                CEntMan.FrameUpdate(1f / 60f);
            }
        });
    }

    [TestCase(1, true)]
    [TestCase(-1, true)]
    [TestCase(1, false)]
    [TestCase(-1, false)]
    public async Task TimedClimbOnlyTranslatesDeck(int offset, bool aboard)
    {
        var (ship, crate) = await ShipWithPlayer(aboard);
        var zoom = new Vector2(0.75f);
        await Server.WaitPost(() =>
        {
            var hero = Server.PlayerMan.GetSessionById(Pair.Player!.UserId).AttachedEntity!.Value;
            SEntMan.System<SharedContentEyeSystem>().SetZoom(hero, zoom);
        });
        await Pair.RunTicksSync(60);
        await Frames(30);

        EntityUid localCrate = default;
        Vector2 spriteOffset = default, scale = default, eyeOffset = default;
        await Client.WaitAssertion(() =>
        {
            localCrate = CEntMan.GetEntity(SEntMan.GetNetEntity(crate));
            var sprite = CEntMan.GetComponent<SpriteComponent>(localCrate);
            spriteOffset = sprite.Offset;
            scale = sprite.Scale;
            var eye = LocalEye(out _);
            eyeOffset = eye.Offset;
            Assert.That(eye.Eye!.Zoom, Is.EqualTo(zoom));
        });

        bool FloorCovered() => Client.ResolveDependency<IOverlayManager>()
            .GetOverlay<ZLShuttleClimbCaptureOverlay>().AnyCovered(MapOf(ship));

        await Climb(ship, offset);
        await Client.WaitAssertion(() =>
        {
            var push = CEntMan.GetComponent<ZLShuttleClimbOffsetComponent>(localCrate).WorldPush;
            Assert.That(push.X, Is.Zero.Within(0.0001f));
            Assert.That(push.Y, Is.GreaterThan(0f));
            var sprite = CEntMan.GetComponent<SpriteComponent>(localCrate);
            Assert.That(sprite.Scale, Is.EqualTo(scale));
            Assert.That(sprite.Offset, Is.Not.EqualTo(spriteOffset));
            Assert.That(FloorCovered(), Is.True);

            var eye = LocalEye(out var local);
            Assert.That(eye.Eye!.Zoom, Is.EqualTo(zoom));
            Assert.That(CEntMan.HasComponent<ZLShuttleClimbOffsetComponent>(local), Is.EqualTo(aboard));
            var expected = aboard ? eyeOffset + push : eyeOffset;
            Assert.That(Vector2.Distance(eye.Offset, expected), Is.LessThan(0.0001f));
        });

        // An animation can change the sprite's scale independently during the climb.
        var newScale = new Vector2(1.5f);
        await Client.WaitPost(() => CEntMan.System<SpriteSystem>().SetScale(localCrate, newScale));
        await Frames(10);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<SpriteComponent>(localCrate).Scale, Is.EqualTo(newScale)));

        await EndClimb(ship);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ZLShuttleClimbOffsetComponent>(localCrate), Is.False);
            Assert.That(FloorCovered(), Is.False);
            var sprite = CEntMan.GetComponent<SpriteComponent>(localCrate);
            Assert.That(sprite.Scale, Is.EqualTo(newScale));
            Assert.That(sprite.Offset, Is.EqualTo(spriteOffset));
            var eye = LocalEye(out _);
            Assert.That(eye.Eye!.Zoom, Is.EqualTo(zoom));
            Assert.That(eye.Offset, Is.EqualTo(eyeOffset));
        });
    }

    private async Task<(EntityUid Ship, EntityUid Crate)> ShipWithPlayer(bool aboard)
    {
        EntityUid ship = default, crate = default;
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            maps.CreateMap(out var mapId);
            var grid = maps.CreateGridEntity(mapId);
            ship = grid.Owner;
            var plating = Server.ResolveDependency<ITileDefinitionManager>()["Plating"];
            for (var x = -2; x <= 2; x++)
            {
                for (var y = -2; y <= 2; y++)
                {
                    maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), new Tile(plating.TileId));
                }
            }

            crate = SEntMan.SpawnAtPosition("CrateGenericSteel", maps.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(2, 0)));

            var stand = grid;
            if (!aboard)
            {
                stand = maps.CreateGridEntity(mapId);
                SEntMan.System<SharedTransformSystem>().SetWorldPosition(stand.Owner, new Vector2(20f, 0f));
                maps.SetTile(stand.Owner, stand.Comp, Vector2i.Zero, new Tile(plating.TileId));
            }

            var hero = SEntMan.SpawnAtPosition("MobHuman", maps.GridTileToLocal(stand.Owner, stand.Comp,
                aboard ? new Vector2i(-1, 0) : Vector2i.Zero));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
        });

        await Pair.RunTicksSync(30);
        await Frames(5);
        return (ship, crate);
    }

    private EyeComponent LocalEye(out EntityUid local)
    {
        local = Client.ResolveDependency<IPlayerManager>().LocalEntity!.Value;
        return CEntMan.GetComponent<EyeComponent>(local);
    }

    private async Task EndClimb(EntityUid ship)
    {
        await Server.WaitPost(() => SEntMan.RemoveComponent<ZLShuttleClimbComponent>(ship));
        await Pair.RunTicksSync(5);
        await Frames(30);
    }

    private MapId MapOf(EntityUid ship)
    {
        return CEntMan.GetComponent<TransformComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(ship))).MapID;
    }

    /// <summary>Starts a climb on the ship, up or down, and runs it halfway.</summary>
    private async Task Climb(EntityUid ship, int offset)
    {
        await Server.WaitPost(() =>
        {
            var timing = Server.ResolveDependency<IGameTiming>();
            var climb = SEntMan.AddComponent<ZLShuttleClimbComponent>(ship);
            climb.Offset = offset;
            climb.Duration = TimeSpan.FromSeconds(3);
            climb.EndsAt = timing.CurTime + climb.Duration;
            SEntMan.Dirty(ship, climb);
        });

        await Pair.RunTicksSync(45);
        await Frames(30);
    }
}
