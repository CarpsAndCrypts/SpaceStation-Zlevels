// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.
// Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.

using Content.Shared.ZL.Core;
using Content.Shared.Actions;
using Content.Shared.Alert;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared;
using Robust.Shared.Analyzers;
using Robust.Shared.Configuration;
using Robust.Shared.Maths;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.ZL.Core;

public sealed partial class ZLZLevelsSystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private ViewSubscriberSystem _viewSubscriber = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private readonly EntProtoId _zEyeProto = "ZLZLevelEye";

    private readonly TimeSpan _zLevelViewerUpdateRate = TimeSpan.FromSeconds(1f);
    private TimeSpan _nextZLevelViewerUpdate = TimeSpan.Zero;

    /// <summary>
    /// A viewer's eye stack is built from the maps surrounding it, so it goes stale the moment
    /// the network gains or loses a level. Rebuild it for everyone inside that network.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMapNetworkUpdated(Entity<ZLZMapNetworkComponent> ent, ref ZLZLevelMapNetworkUpdatedEvent args)
    {
        var query = AllEntityQuery<ZLZLevelViewerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewer, out var xform))
        {
            if (xform.MapUid is not { } mapUid ||
                !TryComp<ZLZMapComponent>(mapUid, out var zMap) ||
                zMap.NetworkUid != ent.Owner)
                continue;

            UpdateViewer((uid, viewer));
        }
    }

    /// <summary>
    /// SpaceStation-Zlevels: the eyes are mended from where each viewer stands, not only rebuilt on events: a viewer whose map
    /// changed on the next tick, everyone else once a second. They follow the viewer every tick.
    /// </summary>
    private void UpdateView(float frameTime)
    {
        var mendAll = _timing.CurTime >= _nextZLevelViewerUpdate;
        if (mendAll)
            _nextZLevelViewerUpdate = _timing.CurTime + _zLevelViewerUpdateRate;

        var query = AllEntityQuery<ZLZLevelViewerComponent, ActorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewer, out var actor, out var xform))
        {
            if (mendAll || viewer.EyesDirty)
                MendEyes((uid, viewer), actor, xform);

            if (viewer.Eyes.Count == 0)
                continue;

            var worldPosition = _transform.GetWorldPosition(xform);
            foreach (var eye in viewer.Eyes.Values)
            {
                if (!TerminatingOrDeleted(eye))
                    _transform.SetWorldPosition(eye, worldPosition);
            }
        }
    }

    [SubscribeLocalEvent]
    private void OnViewerInit(Entity<ZLZLevelViewerComponent> ent, ref MapInitEvent args)
    {
        // SpaceStation-Zlevels: a body with an alerts panel gets the Look up button there; a ghost keeps the action.
        if (HasComp<AlertsComponent>(ent))
            RefreshLookAlert(ent);
        else
            _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.ActionId);

        _meta.AddFlag(ent, MetaDataFlags.ExtraTransformEvents);
    }

    [SubscribeLocalEvent]
    private void OnCompRemove(Entity<ZLZLevelViewerComponent> ent, ref ComponentRemove args)
    {
        _actions.RemoveAction(ent.Comp.ActionEntity);
        ClearLookAlert(ent); // SpaceStation-Zlevels
        _meta.RemoveFlag(ent, MetaDataFlags.ExtraTransformEvents);
        ClearEyes(ent.Comp); // SpaceStation-Zlevels
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent ev)
    {
        var viewer = EnsureComp<ZLZLevelViewerComponent>(ev.Entity);
        UpdateViewer((ev.Entity, viewer));
    }

    [SubscribeLocalEvent]
    private void OnPlayerDetached(PlayerDetachedEvent ev)
    {
        RemComp<ZLZLevelViewerComponent>(ev.Entity);
    }

    [SubscribeLocalEvent]
    private void OnViewerMapUidChanged(Entity<ZLZLevelViewerComponent> ent, ref MapUidChangedEvent args)
    {
        UpdateViewer(ent);
    }

    /// <summary>
    /// SpaceStation-Zlevels: marks a viewer's eyes to be mended on the next tick. Never spawned here: this runs in the middle of
    /// a parent change, and an eye spawned then once joined the children the engine was walking.
    /// </summary>
    private void UpdateViewer(Entity<ZLZLevelViewerComponent> ent)
    {
        ent.Comp.EyesDirty = true;
    }

    // Defer subscriptions until the new gap has endpoints and the moving grids have finished reparenting.
    [SubscribeLocalEvent]
    private void OnGapStarted(Entity<ZLZTransitMapComponent> ent, ref ComponentStartup args)
        => _nextZLevelViewerUpdate = TimeSpan.Zero;

    [SubscribeLocalEvent]
    private void OnGapStopped(Entity<ZLZTransitMapComponent> ent, ref ComponentShutdown args)
        => _nextZLevelViewerUpdate = TimeSpan.Zero;

    private void AddNearbyGaps(EntityUid map, TransformComponent viewer)
    {
        // Leave the contents of a moving deck under ordinary spatial PVS. Allow one extra half-view
        // of travel between the once-per-second checks for ships approaching from outside the view.
        var position = _transform.GetWorldPosition(viewer);
        var range = Math.Max(_config.GetCVar(CVars.NetMaxUpdateRange), _config.GetCVar(CVars.NetPvsPriorityRange));
        var gaps = EntityQueryEnumerator<ZLZTransitMapComponent>();
        while (gaps.MoveNext(out var gap, out var transit))
        {
            if (gap == map || TerminatingOrDeleted(gap) ||
                transit.LowerMap != map && !_wantedEyeMaps.Contains(transit.LowerMap) ||
                !_mapGridQuery.TryComp(transit.PrimaryGrid, out var deck))
                continue;

            var bounds = _transform.GetWorldMatrix(transit.PrimaryGrid).TransformBox(deck.LocalAABB);
            if (bounds.Enlarged(range).Contains(position))
                _wantedEyeMaps.Add(gap);
        }
    }

    private readonly HashSet<EntityUid> _wantedEyeMaps = new();
    private readonly List<EntityUid> _staleEyeMaps = new();

    /// <summary>
    /// SpaceStation-Zlevels: makes the viewer's eyes match the levels around the map it stands on: one eye on each level below
    /// and above within rendering range, each subscribed to the viewer's session. An eye still on a wanted level is
    /// kept, whichever level the viewer came from; one that is gone, astray or unsubscribed is made again, and one
    /// for a level no longer wanted is removed.
    /// </summary>
    private void MendEyes(Entity<ZLZLevelViewerComponent> ent, ActorComponent actor, TransformComponent xform)
    {
        var mapChanged = ent.Comp.EyesDirty;
        ent.Comp.EyesDirty = false;

        _wantedEyeMaps.Clear();
        if (xform.MapUid is { } map)
        {
            if (TryComp<ZLZTransitMapComponent>(map, out var transit))
            {
                var current = transit.LowerMap;
                for (var below = 0; below <= MaxZLevelsBelowRendering && !TerminatingOrDeleted(current); below++)
                {
                    _wantedEyeMaps.Add(current);
                    if (below == MaxZLevelsBelowRendering || !TryMapDown(current, out var next))
                        break;

                    current = next.Owner;
                }

                if (!TerminatingOrDeleted(transit.UpperMap))
                    _wantedEyeMaps.Add(transit.UpperMap);
            }
            else
            {
                for (var offset = -MaxZLevelsBelowRendering; offset <= MaxZLevelsAboveRendering; offset++)
                {
                    if (offset != 0 && TryMapOffset(map, offset, out var level))
                        _wantedEyeMaps.Add(level.Owner);
                }
            }

            if (_wantedEyeMaps.Count > 0)
                AddNearbyGaps(map, xform);
        }

        var session = actor.PlayerSession;
        _staleEyeMaps.Clear();
        foreach (var (eyeMap, eye) in ent.Comp.Eyes)
        {
            if (_wantedEyeMaps.Contains(eyeMap) &&
                !TerminatingOrDeleted(eye) &&
                Transform(eye).MapUid == eyeMap &&
                session.ViewSubscriptions.Contains(eye))
            {
                continue;
            }

            if (!TerminatingOrDeleted(eye))
                QueueDel(eye);

            _staleEyeMaps.Add(eyeMap);
        }

        foreach (var eyeMap in _staleEyeMaps)
        {
            ent.Comp.Eyes.Remove(eyeMap);
        }

        if (_wantedEyeMaps.Count > 0)
        {
            var globalPos = _transform.GetWorldPosition(xform);
            foreach (var eyeMap in _wantedEyeMaps)
            {
                if (ent.Comp.Eyes.ContainsKey(eyeMap))
                    continue;

                // Attached to the map itself, never to a grid found there: someone riding a shuttle between
                // levels would otherwise have their eye put on the ship.
                var newEye = SpawnAttachedTo(_zEyeProto, new EntityCoordinates(eyeMap, globalPos));
                Transform(newEye).GridTraversal = false;
                _viewSubscriber.AddViewSubscriber(newEye, session);
                ent.Comp.Eyes[eyeMap] = newEye;
            }
        }

        if (mapChanged)
            RefreshLookAlert(ent); // the level above may have come or gone
    }

    private void ClearEyes(ZLZLevelViewerComponent viewer)
    {
        foreach (var eye in viewer.Eyes.Values)
        {
            if (!TerminatingOrDeleted(eye))
                QueueDel(eye);
        }

        viewer.Eyes.Clear();
    }
}
