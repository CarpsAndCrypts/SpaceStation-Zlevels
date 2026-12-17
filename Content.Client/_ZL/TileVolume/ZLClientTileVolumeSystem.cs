// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.CCVar;
using Content.Shared.Maps;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Client.ZL.TileVolume;

/// <summary>
/// Owns <see cref="ZLTileVolumeOverlay"/> and the per-grid <see cref="ZLTileVolumeCacheComponent"/>:
/// builds chunk edge masks on demand and drops them when tiles change.
/// </summary>
public sealed partial class ZLClientTileVolumeSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private ITileDefinitionManager _tileDef = default!;
    [Dependency] private SharedMapSystem _map = default!;

    /// <summary>
    /// Scratch buffer for <see cref="BuildChunk"/>, not state: cleared before every use.
    /// </summary>
    private readonly ulong[] _maskScratch = new ulong[ZLTileVolumeDirection.Count];

    public override void Initialize()
    {
        base.Initialize();
        _cfg.OnValueChanged(ZLCVars.ZLevelsRenderingTileVolume, OnEnabledChanged, true);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ZLTileVolumeOverlay>();
    }

    private void OnEnabledChanged(bool enabled)
    {
        if (enabled)
        {
            if (!_overlay.HasOverlay<ZLTileVolumeOverlay>())
                _overlay.AddOverlay(new ZLTileVolumeOverlay());
        }
        else
        {
            _overlay.RemoveOverlay<ZLTileVolumeOverlay>();
        }
    }

    [SubscribeLocalEvent]
    private void OnTileChanged(Entity<ZLTileVolumeCacheComponent> ent, ref TileChangedEvent args)
    {
        if (args.Changes.Length == 0)
        {
            ent.Comp.Chunks.Clear();
            return;
        }

        // A tile change also flips the edge bits of its neighbours, which may live in adjacent chunks.
        foreach (var change in args.Changes)
        {
            ent.Comp.Chunks.Remove(SharedMapSystem.GetChunkIndices(change.GridIndices, ZLTileVolumeChunk.Size));

            foreach (var offset in ZLTileVolumeDirection.Offsets)
            {
                ent.Comp.Chunks.Remove(SharedMapSystem.GetChunkIndices(change.GridIndices + offset, ZLTileVolumeChunk.Size));
            }
        }
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<ContentTileDefinition>())
            return;

        if (_overlay.TryGetOverlay<ZLTileVolumeOverlay>(out var overlay))
            overlay.ClearVolumeSprites();

        var query = EntityQueryEnumerator<ZLTileVolumeCacheComponent>();
        while (query.MoveNext(out var cache))
        {
            cache.Chunks.Clear();
        }
    }

    public ZLTileVolumeCacheComponent EnsureCache(EntityUid grid)
    {
        return EnsureComp<ZLTileVolumeCacheComponent>(grid);
    }

    public ZLTileVolumeChunk GetChunk(Entity<MapGridComponent> grid, ZLTileVolumeCacheComponent cache, Vector2i chunkIndices)
    {
        if (cache.Chunks.TryGetValue(chunkIndices, out var chunk))
            return chunk;

        chunk = BuildChunk(grid, chunkIndices);
        cache.Chunks[chunkIndices] = chunk;
        return chunk;
    }

    private ZLTileVolumeChunk BuildChunk(Entity<MapGridComponent> grid, Vector2i chunkIndices)
    {
        var origin = chunkIndices * ZLTileVolumeChunk.Size;
        var masks = _maskScratch;
        Array.Clear(masks);
        int[]? tileIds = null;

        for (var y = 0; y < ZLTileVolumeChunk.Size; y++)
        {
            for (var x = 0; x < ZLTileVolumeChunk.Size; x++)
            {
                var indices = origin + new Vector2i(x, y);
                if (!_map.TryGetTileRef(grid.Owner, grid.Comp, indices, out var tileRef) ||
                    ZLZLevelOpenings.IsOpeningTile(tileRef.Tile, _tileDef))
                {
                    continue;
                }

                var bitIndex = y * ZLTileVolumeChunk.Size + x;
                var bit = 1UL << bitIndex;
                var hasLip = false;

                for (var dir = 0; dir < ZLTileVolumeDirection.Count; dir++)
                {
                    if (!ZLZLevelOpenings.IsOpeningTile(grid, indices + ZLTileVolumeDirection.Offsets[dir], _map, _tileDef))
                        continue;

                    masks[dir] |= bit;
                    hasLip = true;
                }

                if (!hasLip)
                    continue;

                tileIds ??= new int[ZLTileVolumeChunk.Size * ZLTileVolumeChunk.Size];
                tileIds[bitIndex] = tileRef.Tile.TypeId;
            }
        }

        if (tileIds == null)
            return ZLTileVolumeChunk.Empty;

        var chunk = new ZLTileVolumeChunk(tileIds);
        Array.Copy(masks, chunk.Masks, ZLTileVolumeDirection.Count);
        return chunk;
    }
}
