// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.ZL.Core;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Fluids.Components;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Robust.Shared.Analyzers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization;

namespace Content.Shared.ZL.Tiles;

/// <summary>
/// Lets tools with <see cref="ZLZLevelToolTileComponent"/> deconstruct the tile on the z-level above
/// the wielder while they're looking up, instead of the tile they're standing on. Intercepts
/// <see cref="AfterInteractEvent"/> ahead of <see cref="SharedToolSystem"/> so upstream's own
/// floor-breaking logic never has to know this mode exists.
/// </summary>
public sealed partial class ZLZLevelToolTileSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private ITileDefinitionManager _tileDefManager = default!;
    [Dependency] private ZLSharedZLevelsSystem _zLevel = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TileSystem _tiles = default!;
    [Dependency] private TurfSystem _turfs = default!;

    [SubscribeLocalEvent(before: new[] { typeof(SharedToolSystem) })]
    private void OnAfterInteract(Entity<ZLZLevelToolTileComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || args.Target != null && !HasComp<PuddleComponent>(args.Target))
            return;

        if (!TryComp<ZLZLevelViewerComponent>(args.User, out var viewer) || !viewer.LookUp)
            return;

        UseToolOnTileAbove(ent, args.User, args.ClickLocation);
        args.Handled = true;
    }

    private void UseToolOnTileAbove(Entity<ZLZLevelToolTileComponent> ent, EntityUid user, EntityCoordinates clickLocation)
    {
        if (!TryComp<ToolTileCompatibleComponent>(ent, out var tileComp) || !TryComp<ToolComponent>(ent, out var tool))
            return;

        if (Transform(user).MapUid is not { } mapUid)
            return;

        if (!_zLevel.TryMapUp((mapUid, null), out var aboveMap))
            return;

        var worldPos = _transform.ToMapCoordinates(clickLocation).Position;
        if (!_map.TryFindGridAt(aboveMap.Owner, worldPos, out var gridUid, out var grid))
            return;

        var tileIndices = _map.WorldToTile(gridUid, grid, worldPos);
        var tileRef = _map.GetTileRef(gridUid, grid, tileIndices);
        var tileDef = (ContentTileDefinition)_tileDefManager[tileRef.Tile.TypeId];

        if (!HasAnyQuality(ent, tileDef.DeconstructTools, tool))
        {
            // Telegraph which tool is required, same as ToolTileCompatibleComponent's floor variant.
            var toolNames = new List<string>();
            foreach (var toolQuality in tileDef.DeconstructTools)
            {
                if (ProtoMan.TryIndex<ToolQualityPrototype>(toolQuality, out var protoToolQuality))
                    toolNames.Add(Loc.GetString(protoToolQuality.ToolName));
            }

            if (toolNames.Count > 0)
            {
                var separator = " " + Loc.GetString("zl-floor-tile-tool-separator") + " ";
                var toolNamesString = string.Join(separator, toolNames);
                _popup.PopupCoordinates(
                    Loc.GetString("zl-floor-tile-wrong-tool", ("toolNames", toolNamesString)),
                    clickLocation,
                    user);
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(tileDef.BaseTurf))
            return;

        if (tileComp.RequiresUnobstructed && _turfs.IsTileBlocked(gridUid, tileIndices, CollisionGroup.MobMask))
        {
            _popup.PopupCoordinates(Loc.GetString("zl-ceiling-tile-obstructed"), clickLocation, user);
            return;
        }

        if (!_interaction.InRangeUnobstructed(user, clickLocation, popup: false))
            return;

        var doAfterArgs = new ZLZLevelTileToolDoAfterEvent(GetNetEntity(gridUid), tileIndices);
        _tool.UseTool(ent, user, ent, tileComp.Delay, tool.Qualities, doAfterArgs, out _, toolComponent: tool);
    }

    [SubscribeLocalEvent]
    private void OnToolTileComplete(Entity<ZLZLevelToolTileComponent> ent, ref ZLZLevelTileToolDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        if (!TryComp<ToolComponent>(ent, out var tool) || !TryComp<ToolTileCompatibleComponent>(ent, out var tileComp))
            return;

        var gridUid = GetEntity(args.Grid);
        if (!TryComp<MapGridComponent>(gridUid, out var grid))
        {
            Log.Error("Attempted use tool on a non-existent grid?");
            return;
        }

        var tileRef = _map.GetTileRef(gridUid, grid, args.GridTile);
        var coords = _map.ToCoordinates(tileRef, grid);
        if (tileComp.RequiresUnobstructed && _turfs.IsTileBlocked(gridUid, tileRef.GridIndices, CollisionGroup.MobMask))
            return;

        var tileDef = (ContentTileDefinition)_tileDefManager[tileRef.Tile.TypeId];
        if (!HasAnyQuality(ent, tileDef.DeconstructTools, tool))
            return;

        // don't do this on the client or else the tile entity spawn mispredicts and looks horrible
        if (_net.IsClient)
        {
            args.Handled = true;
            return;
        }

        if (!_tiles.DeconstructTile(tileRef, spawnItem: false))
            return;

        DropItemOnLevelBelow(gridUid, tileRef.GridIndices, tileDef);

        _adminLogger.Add(
            LogType.LatticeCut,
            LogImpact.Medium,
            $"{ToPrettyString(args.User):player} used {ToPrettyString(ent)} to edit the ceiling tile at {coords}");
        args.Handled = true;
    }

    /// <summary>
    /// SpaceStation-Zlevels: the tool's qualities are read-only to other systems here, so ask the tool system one by one.
    /// </summary>
    private bool HasAnyQuality(EntityUid tool, HashSet<ProtoId<ToolQualityPrototype>> qualities, ToolComponent comp)
    {
        foreach (var quality in qualities)
        {
            if (_tool.HasQuality(tool, quality, comp))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Spawns the deconstructed ceiling tile's item on the grid directly below (the wielder's own
    /// level) at the same tile position, positioned near the ceiling so it reads as having just
    /// fallen through the hole. Any grid at that position works.
    /// </summary>
    private void DropItemOnLevelBelow(EntityUid gridUid, Vector2i tile, ContentTileDefinition tileDef)
    {
        var itemProto = tileDef.ItemDropPrototypeName;
        if (itemProto == null)
            return;

        if (Transform(gridUid).MapUid is not { } mapUid ||
            !_zLevel.TryMapDown((mapUid, null), out var belowMap) ||
            !TryComp<MapGridComponent>(gridUid, out var grid))
        {
            return;
        }

        var worldPos = _map.GridTileToWorldPos(gridUid, grid, tile);
        if (!_map.TryFindGridAt(belowMap.Owner, worldPos, out var belowGridUid, out var belowGrid))
            return; // nothing below to fall onto — the item is simply lost

        var belowTile = _map.WorldToTile(belowGridUid, belowGrid, worldPos);
        var item = SpawnAttachedTo(itemProto, _map.GridTileToLocal(belowGridUid, belowGrid, belowTile));
        _zLevel.SetZPosition(item, 0.9f);

        _transform.SetLocalRotationNoLerp(item, _random.NextAngle());
        if (TryComp<PhysicsComponent>(item, out var physics))
            _physics.ApplyLinearImpulse(item, _random.NextVector2(0f, 1.5f), body: physics);
    }
}

[Serializable, NetSerializable]
public sealed partial class ZLZLevelTileToolDoAfterEvent : DoAfterEvent
{
    public NetEntity Grid;
    public Vector2i GridTile;

    public ZLZLevelTileToolDoAfterEvent(NetEntity grid, Vector2i gridTile)
    {
        Grid = grid;
        GridTile = gridTile;
    }

    public override DoAfterEvent Clone()
    {
        return this;
    }

    public override bool IsDuplicate(DoAfterEvent other)
    {
        return other is ZLZLevelTileToolDoAfterEvent otherTile
               && Grid == otherTile.Grid
               && GridTile == otherTile.GridTile;
    }
}
