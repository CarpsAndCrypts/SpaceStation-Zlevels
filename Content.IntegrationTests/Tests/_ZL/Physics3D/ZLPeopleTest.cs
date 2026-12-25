using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Shared.Buckle;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Systems;
using Content.Shared.DragDrop;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Robust.Client.Input;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>A person on the levels, walked about by a client.</summary>
public abstract class ZLPeopleTest : ZLPhysics3DLevelsTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    protected EntityUid OnClient(EntityUid server) => CEntMan.GetEntity(SEntMan.GetNetEntity(server));

    protected async Task<EntityUid> Start(
        int lead,
        bool physics3D = true,
        int level = 0,
        int x = 0,
        int y = 0,
        string id = "MobHuman")
    {
        await base.Start(physics3D: physics3D);
        EntityUid player = default;
        await Server.WaitPost(() =>
        {
            player = Spawn(id, level, x, y);

            // There is no air here, and what that does to them is blunt damage too.
            SEntMan.RemoveComponent<BarotraumaComponent>(player);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, player);
        });
        await RunUntilSynced();
        await OverrideCVar(Side.Client, CVars.NetPredictTickBias, lead + 1);
        await RunTicksSync(15);
        return player;
    }

    protected async Task Hold(EntityUid player, BoundKeyFunction key, BoundKeyState state = BoundKeyState.Down)
    {
        var client = OnClient(player);
        await Client.WaitPost(() =>
        {
            var message = new ClientFullInputCmdMessage(
                Client.Timing.CurTick,
                Client.Timing.TickFraction,
                Client.ResolveDependency<IInputManager>().NetworkBindMap.KeyFunctionID(key))
            {
                State = state,
                Coordinates = CEntMan.GetComponent<TransformComponent>(client).Coordinates,
            };
            CEntMan.System<Robust.Client.GameObjects.InputSystem>().HandleInputCommand(Client.Session, key, message);
        });
    }

    protected async Task Walk(EntityUid player, BoundKeyFunction key, int ticks)
    {
        await Hold(player, key);
        await RunTicksSync(ticks);
        await Hold(player, key, BoundKeyState.Up);
        await RunTicksSync(20);
    }

    protected Vector3 At(EntityUid uid)
    {
        var position = Transforms.GetWorldPosition(uid);
        return new Vector3(position.X, position.Y, Height(uid));
    }

    protected Vector3 ClientAt(EntityUid server)
    {
        var client = OnClient(server);
        var xform = CEntMan.GetComponent<TransformComponent>(client);
        var position = CEntMan.System<SharedTransformSystem>().GetWorldPosition(xform);
        var level = CEntMan.GetComponent<ZLZMapComponent>(xform.MapUid!.Value).Depth;
        var height = CEntMan.GetComponent<ZLZPhysicsComponent>(client).LocalPosition;
        return new Vector3(position.X, position.Y, (level + height) * ZLPhysics3DSystem.LevelHeight);
    }

    protected async Task AssertAgree(EntityUid player, float within = 0.05f)
    {
        var server = Vector3.Zero;
        var client = Vector3.Zero;
        await Server.WaitPost(() => server = At(player));
        await Client.WaitPost(() => client = ClientAt(player));
        Assert.That(Vector3.Distance(server, client), Is.LessThan(within), $"Server {server}, client {client}");
    }

    protected float Blunt(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>().GetAllDamage(uid).DamageDict.TryGetValue("Blunt", out var blunt)
            ? blunt.Float()
            : 0f;
    }

    protected bool IsDown(EntityUid uid) => SEntMan.System<StandingStateSystem>().IsDown(uid);

    protected void KnockDown(EntityUid uid, float seconds)
    {
        Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(uid, TimeSpan.FromSeconds(seconds), force: true));
    }
}
