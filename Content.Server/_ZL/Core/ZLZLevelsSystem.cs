// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using System.Numerics;
using Content.Server.GameTicking;
using Content.Server.ZL.Mapping;
using Content.Server.Station.Events;
using Content.Shared.Station.Events;
using Content.Server.Station.Systems;
using Content.Shared.ZL.Core;
using JetBrains.Annotations;
using Robust.Server.GameObjects;
using Robust.Shared.Analyzers;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map.Components;

namespace Content.Server.ZL.Core;

public sealed partial class ZLZLevelsSystem : ZLSharedZLevelsSystem
{
    [Dependency] private MapSystem _map = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private ServerStationSystem _station = default!;

    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;
    [Dependency] private ZLZLevelSettleSystem _settle = default!; // SpaceStation-Zlevels

    public override void Initialize()
    {
        base.Initialize();
    }

    [SubscribeLocalEvent]
    private void OnZMapTerminating(Entity<ZLZMapComponent> ent, ref EntityTerminatingEvent args)
    {
        var networkUid = ent.Comp.NetworkUid;

        // Round end and DeleteMapNetwork tear the whole network down at once, so there is nothing
        // left to keep consistent. Only a map dying on its own has to be detached.
        if (TerminatingOrDeleted(networkUid) || !TryComp<ZLZMapNetworkComponent>(networkUid, out var network))
            return;

        TryRemoveMapsFromNetwork((networkUid, network), new[] { ent.Owner });
    }

    /// <summary>
    /// SpaceStation-Zlevels: the game map being loaded right now, with the offset and turn the round gave it. Only read
    /// while that map's stations are set up, which happens inside the same load: it is a hand-over, not state.
    /// </summary>
    private PreGameMapLoad? _loading;

    [SubscribeLocalEvent]
    private void OnPreGameMapLoad(PreGameMapLoad ev)
    {
        _loading = ev;
    }

    /// <summary>
    /// SpaceStation-Zlevels: where the round put a station's own map as it loaded it. Stock moves and turns every game map
    /// by a random amount (<c>maxRandomOffset</c>, <c>randomRotation</c>), and a level has to get the same or it lies
    /// somewhere else than the floor it belongs over.
    /// </summary>
    private (Vector2 Offset, Angle Rotation) PlacementOf(EntityUid mainMap)
    {
        // The round names the map entity after the game map before it tells anyone the map is loaded.
        if (_loading is { } loading && Name(mainMap) == loading.GameMap.MapName)
            return (loading.Offset, loading.Rotation);

        return (Vector2.Zero, Angle.Zero);
    }

    [SubscribeLocalEvent]
    private void OnStationPostInit(Entity<ZLStationZLevelsComponent> ent, ref StationPostInitEvent args)
    {
        if (ent.Comp.MapsAbove.Count == 0 && ent.Comp.MapsBelow.Count == 0)
            return;

        var stationName = MetaData(ent).EntityName;
        var stationNetwork = CreateMapNetwork(ent.Comp.ZLevelsComponentOverrides);

        ent.Comp.ZNetworkEntity = stationNetwork;

        _meta.SetEntityName(ent.Comp.ZNetworkEntity.Value, $"Station z-Network: {stationName}");

        var mainGrid = _station.GetLargestGrid(ent.Owner);
        if (mainGrid is null)
            throw new Exception("Station has no grids to base z-levels off of!");

        var mainMapEnt = Transform(mainGrid.Value).MapUid
            ?? throw new Exception("Station main grid has no parent map entity!");

        var dict = new Dictionary<EntityUid, int>()
        {
            { mainMapEnt, 0 }
        };

        var (offset, rotation) = PlacementOf(mainMapEnt); // SpaceStation-Zlevels: levels go where the station went

        // Loading maps below first
        var depth = ent.Comp.MapsBelow.Count * -1;
        foreach (var mapBelow in ent.Comp.MapsBelow)
        {
            // SpaceStation-Zlevels: a level that fails to load leaves its depth empty, so the levels after it keep theirs.
            if (!_mapLoader.TryLoadMap(mapBelow, out var mapEnt, out var grids, offset: offset, rot: rotation))
            {
                Log.Error($"Failed to load map for Station zNetwork at depth {depth}!");
                depth++;
                continue;
            }

            Log.Info($"Created map {mapEnt.Value.Comp.MapId} for Station zNetwork at level {depth}");
            _map.InitializeMap(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"{stationName} [{depth}]");
            AddLevelGrids(ent, mapEnt.Value, grids); // SpaceStation-Zlevels: a level may be a map holding grids
            dict.Add(mapEnt.Value, depth);
            depth++;
        }

        // Loading maps above next
        depth = 1;
        foreach (var mapAbove in ent.Comp.MapsAbove)
        {
            // SpaceStation-Zlevels: a level that fails to load leaves its depth empty, so the levels after it keep theirs.
            if (!_mapLoader.TryLoadMap(mapAbove, out var mapEnt, out var grids, offset: offset, rot: rotation))
            {
                Log.Error($"Failed to load map for Station zNetwork at depth {depth}!");
                depth++;
                continue;
            }

            Log.Info($"Created map {mapEnt.Value.Comp.MapId} for Station zNetwork at level {depth}");
            _map.InitializeMap(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"{stationName} [{depth}]");
            AddLevelGrids(ent, mapEnt.Value, grids); // SpaceStation-Zlevels: a level may be a map holding grids
            dict.Add(mapEnt.Value, depth);
            depth++;
        }

        TryAddMapsIntoNetwork(stationNetwork, dict);
    }

    /// <summary>
    /// SpaceStation-Zlevels: adds a level's grids to the station. A planet level is a map that is its own grid. A level saved as
    /// a map holding grids, as an upper deck built as its own grid is, adds each grid it loaded.
    /// </summary>
    private void AddLevelGrids(EntityUid station, EntityUid map, HashSet<Entity<MapGridComponent>> grids)
    {
        if (_mapGridQuery.HasComp(map))
            _station.AddGridToStation(station, map);

        foreach (var grid in grids)
        {
            if (grid.Owner != map)
                _station.AddGridToStation(station, grid);
        }

        // A level's grids are part of the world: a ship that rams one stops against it.
        _settle.AnchorLoaded(map, grids);
    }

    /// <summary>
    /// Initializes all uninitialized maps in the z-network.
    /// </summary>
    [PublicAPI]
    public void InitializeZNetwork(Entity<ZLZMapNetworkComponent> network)
    {
        foreach (var (_, mapUid) in network.Comp.ZLevels)
        {
            if (!TryComp<MapComponent>(mapUid, out var mapComp))
            {
                Log.Error($"Map entity {mapUid} does not have MapComponent.");
                continue;
            }

            if (!_map.MapExists(mapComp.MapId))
            {
                Log.Error($"Map with ID {mapComp.MapId} does not exist.");
                continue;
            }

            if (_map.IsInitialized(mapComp.MapId))
            {
                Log.Debug($"Map with ID {mapComp.MapId} is already initialized.");
                continue;
            }

            _map.InitializeMap(mapComp.MapId);
            Log.Info($"Map with ID {mapComp.MapId} initialized.");
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        UpdateView(frameTime);
    }
}
