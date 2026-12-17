using Content.Server.Shuttles.Events;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.Map.Components;

namespace Content.Server.ZL.Shuttles;

/// <summary>
/// A shuttle that sets down on a planet's ground with the Land button is told to the planet's biome as stock tells
/// it of a shuttle that jumped there: the ground under the hull is laid flat and kept, so nothing grows inside the
/// hull when its chunks are loaded again.
/// </summary>
public sealed partial class ZLShuttleBiomeLandingSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;

    [SubscribeLocalEvent]
    private void OnSetDown(Entity<BiomeComponent> ent, ref ZLShuttleSetDownEvent args)
    {
        if (!TryComp(args.Shuttle, out MapGridComponent? hull))
            return;

        var box = _transform.GetWorldMatrix(args.Shuttle).TransformBox(hull.LocalAABB);
        var ev = new ShuttleFlattenEvent(ent, new List<Box2> { box });
        RaiseLocalEvent(ref ev);
    }
}
