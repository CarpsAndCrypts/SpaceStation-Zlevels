// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using JetBrains.Annotations;
using Robust.Shared.Analyzers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;

namespace Content.Shared.ZL.Core;

public abstract partial class ZLSharedZLevelsSystem
{
    /// <summary>SpaceStation-Zlevels: whether the body's vertical physics is being stepped.</summary>
    [PublicAPI]
    public bool IsAwake(EntityUid uid) => _activeQuery.HasComp(uid);

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<ZLZPhysicsComponent> entity, ref MapInitEvent args)
    {
        // SpaceStation-Zlevels: a body spawned over open air must know its ground at once. Its first move event came before
        // this component could hear it, so without this it would stand on nothing until something moved it.
        RequestCacheMovement(entity, groundChanged: true);
        RefreshBody(entity);
        SyncCurrentZLevel(entity);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<ZLZPhysicsComponent> entity, ref ComponentShutdown args)
    {
        SleepBody((entity, entity));
    }

    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<ZLZPhysicsComponent> entity, ref AnchorStateChangedEvent args)
    {
        RefreshBody(entity);
    }

    [SubscribeLocalEvent]
    private void OnPhysicsBodyTypeChanged(Entity<ZLZPhysicsComponent> entity, ref PhysicsBodyTypeChangedEvent args)
    {
        RefreshBody(entity);
    }

    [SubscribeLocalEvent]
    private void OnParentChanged(Entity<ZLZPhysicsComponent> entity, ref EntParentChangedMessage args)
    {
        RefreshBody(entity);
        SyncCurrentZLevel(entity);

        if (ZPhysicsQuery.TryComp(args.OldParent, out var oldParentPhysics))
        {
            SetZPosition((entity, entity), oldParentPhysics.LocalPosition);
            return;
        }

        var xform = Transform(entity);
        if (!IsLoose(xform))
            ResetZState(entity);
    }

    /// <summary>
    /// Clears height and velocity without waking the body: nested bodies are moved by their parent.
    /// </summary>
    private void ResetZState(Entity<ZLZPhysicsComponent> entity)
    {
        if (entity.Comp.LocalPosition != 0)
        {
            entity.Comp.LocalPosition = 0;
            DirtyField(entity, entity.Comp, nameof(ZLZPhysicsComponent.LocalPosition));
        }

        if (entity.Comp.Velocity != 0)
        {
            entity.Comp.Velocity = 0;
            DirtyField(entity, entity.Comp, nameof(ZLZPhysicsComponent.Velocity));
        }
    }

    /// <summary>
    /// Only unanchored, non-static bodies parented directly to the grid or the map simulate z-physics.
    /// </summary>
    private bool CanBeActive(EntityUid uid, TransformComponent xform)
    {
        if (!IsLoose(xform) || xform.Anchored)
            return false;

        return !_physicsQuery.TryComp(uid, out var physics) || physics.BodyType != BodyType.Static;
    }

    /// <summary>
    /// SpaceStation-Zlevels: a body that stands on its own, parented to its grid or, over open sky beside a grid, to the map.
    /// CrystallEdge's levels are planet maps, where map and grid are one entity, so it only asked for the grid.
    /// Our islands are grids inside a map, and a creature that steps off one is parented to the map and must still fall.
    /// Anything else (in a container, buckled, riding) travels with its parent.
    /// </summary>
    public static bool IsLoose(TransformComponent xform)
    {
        return xform.ParentUid == xform.GridUid || xform.ParentUid == xform.MapUid;
    }

    private void SyncCurrentZLevel(Entity<ZLZPhysicsComponent> entity)
    {
        if (!_zMapQuery.TryComp(Transform(entity).MapUid, out var zLevel))
            return;

        if (entity.Comp.CurrentZLevel == zLevel.Depth)
            return;

        entity.Comp.CurrentZLevel = zLevel.Depth;
        DirtyField(entity, entity.Comp, nameof(ZLZPhysicsComponent.CurrentZLevel));
    }

    /// <summary>
    /// SpaceStation-Zlevels: tells everything riding a grid which level it is on now. A grid that changes level (a shuttle)
    /// takes its passengers along without their parent changing, so nothing else would tell them.
    /// </summary>
    [PublicAPI]
    public void ResyncChildren(EntityUid parent)
    {
        var children = Transform(parent).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (ZPhysicsQuery.TryComp(child, out var physics))
            {
                SyncCurrentZLevel((child, physics));

                // What is carried or worn travels with its holder and has no ground of its own.
                if (IsLoose(Transform(child)))
                    RequestCacheMovement((child, physics), groundChanged: true);
            }

            ResyncChildren(child);
        }
    }

    [PublicAPI]
    public void WakeBody(Entity<ZLZPhysicsComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp, false))
            return;

        // Something anchored that is deleted is let go first, which would wake it.
        if (_activeQuery.HasComp(entity) || TerminatingOrDeleted(entity))
            return;

        // SpaceStation-Zlevels: a client never steps a body it does not predict, so it never wakes one either.
        if (!Simulated(entity))
            return;

        if (!_transformQuery.TryComp(entity, out var xform) || !CanBeActive(entity, xform))
            return;

        entity.Comp.SleepTimer = 0f;
        EnsureComp<ZLZActiveComponent>(entity);
    }

    [PublicAPI]
    public void SleepBody(Entity<ZLZPhysicsComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp, false))
            return;

        entity.Comp.SleepTimer = 0f;

        if (_activeQuery.HasComp(entity) && !TerminatingOrDeleted(entity))
            RemComp<ZLZActiveComponent>(entity);
    }

    [PublicAPI]
    public void RefreshBody(Entity<ZLZPhysicsComponent> entity)
    {
        if (TerminatingOrDeleted(entity))
        {
            SleepBody((entity, entity));
            return;
        }

        if (!CanBeActive(entity, Transform(entity)))
        {
            SleepBody((entity, entity));
            return;
        }

        WakeBody((entity, entity));
    }
}
