using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Managers;
using Content.Server.Parallax;
using Content.Server.Salvage.Expeditions;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Server.Shuttles.Systems;
using Content.Server.ZL.Core;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chat;
using Content.Shared.Gravity;
using Content.Shared.Humanoid;
using Content.Shared.Localizations;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Salvage.Expeditions;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Content.Shared.ZL;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.ZL.Salvage;

/// <summary>
/// Gives a stock salvage expedition a sky level (<c>zl.expedition_levels</c>). Stock's job builds its planet map as
/// always. This system then adds an empty map one level above it, joins the two in a z-network, and moves the jump
/// destination up: a shuttle arrives in the sky over the landing pad, free to fly, and sets down with the shuttle
/// console's Land button. Stock's runner looks at one map only, so what it does for the ground (one shuttle at a
/// time, the announcements, nobody left behind, the flight home, deleting the maps) is done here for the sky.
/// </summary>
public sealed partial class ZLExpeditionLevelsSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private BiomeSystem _biome = default!;
    [Dependency] private ShuttleSystem _shuttles = default!;
    [Dependency] private ShuttleConsoleSystem _consoles = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private ZLZLevelsSystem _levels = default!;

    /// <summary>Expedition maps stock has just made, to be given a sky on the next tick.</summary>
    private readonly List<EntityUid> _pending = new();

    public override void Initialize()
    {
        base.Initialize();

        // Stock's salvage system hears these too, and acts when the map is the ground. Here: when it is the sky.
        SubscribeLocalEvent<FTLRequestEvent>(OnFTLRequest);
        SubscribeLocalEvent<FTLStartedEvent>(OnFTLStarted);
        SubscribeLocalEvent<FTLCompletedEvent>(OnFTLCompleted);
        SubscribeLocalEvent<ConsoleFTLAttemptEvent>(OnConsoleFTLAttempt);
    }

    [SubscribeLocalEvent]
    private void OnExpeditionStartup(Entity<SalvageExpeditionComponent> ent, ref ComponentStartup args)
    {
        // Stock's job is in the middle of building the map: wait for the tick to end.
        if (_cfg.GetCVar(ZLCVars.ExpeditionLevels))
            _pending.Add(ent);
    }

    [SubscribeLocalEvent]
    private void OnGroundTerminating(Entity<ZLExpeditionLevelsComponent> ent, ref EntityTerminatingEvent args)
    {
        // Stock deletes the ground map when the expedition ends. The sky and the network go with it.
        if (!TerminatingOrDeleted(ent.Comp.Sky))
            QueueDel(ent.Comp.Sky);
        if (!TerminatingOrDeleted(ent.Comp.Network))
            QueueDel(ent.Comp.Network);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pending.Count > 0)
        {
            foreach (var ground in _pending)
            {
                if (!TerminatingOrDeleted(ground))
                    AddSky(ground);
            }

            _pending.Clear();
        }

        SendHome();
    }

    /// <summary>
    /// Adds the sky level over an expedition's ground map and moves the jump destination to it. False when the map
    /// is no map-grid, or already has levels.
    /// </summary>
    public bool AddSky(EntityUid ground)
    {
        if (!HasComp<MapGridComponent>(ground) || !HasComp<MapComponent>(ground) ||
            HasComp<ZLExpeditionLevelsComponent>(ground) || _levels.TryGetMapNetwork(ground, out _))
        {
            return false;
        }

        var sky = _maps.CreateMap(out var skyId);
        _meta.SetEntityName(sky, Name(ground));

        // The planet's air, light and pull reach up to the sky: a hull breach is not vacuum, and whoever steps off a
        // hovering shuttle falls to the ground.
        if (TryComp(ground, out MapAtmosphereComponent? air))
            _atmos.SetMapAtmosphere(sky, air.Space, new GasMixture(air.Mixture));

        if (TryComp(ground, out MapLightComponent? light))
            _maps.SetAmbientLight(skyId, light.AmbientLightColor);

        if (TryComp(ground, out GravityComponent? gravity) && gravity.Enabled)
        {
            var skyGravity = EnsureComp<GravityComponent>(sky);
            skyGravity.Enabled = true;
            skyGravity.Inherent = true;
            Dirty(sky, skyGravity);
        }

        var network = _levels.CreateMapNetwork();
        _meta.SetEntityName(network, $"Expedition levels: {Name(ground)}");
        if (!_levels.TryAddMapsIntoNetwork(network, new Dictionary<EntityUid, int> { { ground, 0 }, { sky, 1 } }))
        {
            QueueDel(sky);
            QueueDel(network);
            return false;
        }

        var levels = AddComp<ZLExpeditionLevelsComponent>(ground);
        levels.Sky = sky;
        levels.Network = network;
        AddComp<ZLExpeditionSkyComponent>(sky).Ground = ground;

        // The destination moves up: its settings, the beacon, and every coordinates disk that names the ground.
        var skyDest = EnsureComp<FTLDestinationComponent>(sky);
        if (TryComp(ground, out FTLDestinationComponent? groundDest))
        {
            skyDest.BeaconsOnly = groundDest.BeaconsOnly;
            skyDest.RequireCoordinateDisk = groundDest.RequireCoordinateDisk;
            skyDest.Enabled = groundDest.Enabled;
            skyDest.Whitelist = groundDest.Whitelist;
            RemComp<FTLDestinationComponent>(ground);
        }

        Dirty(sky, skyDest);
        EnsureComp<FTLBeaconComponent>(sky);
        RemComp<FTLBeaconComponent>(ground);

        var disks = AllEntityQuery<ShuttleDestinationCoordinatesComponent>();
        while (disks.MoveNext(out var disk, out var diskComp))
        {
            if (diskComp.Destination != ground)
                continue;

            diskComp.Destination = sky;
            Dirty(disk, diskComp);
        }

        _consoles.RefreshShuttleConsoles();
        return true;
    }

    /// <summary>The ground map of the expedition a map belongs to, whether it is the ground itself or its sky.</summary>
    public bool TryGetGround(EntityUid? map, out EntityUid ground)
    {
        ground = default;
        if (map == null)
            return false;

        if (TryComp(map, out ZLExpeditionSkyComponent? sky))
        {
            ground = sky.Ground;
            return !TerminatingOrDeleted(ground);
        }

        if (HasComp<ZLExpeditionLevelsComponent>(map))
        {
            ground = map.Value;
            return true;
        }

        return false;
    }

    /// <summary>Whether a map is the ground or the sky of the expedition whose ground is <paramref name="ground"/>.</summary>
    private bool IsLevelOf(EntityUid? map, EntityUid ground)
    {
        return map != null &&
               (map == ground || TryComp(ground, out ZLExpeditionLevelsComponent? levels) && levels.Sky == map);
    }

    private void OnFTLRequest(ref FTLRequestEvent ev)
    {
        if (!HasComp<ZLExpeditionSkyComponent>(ev.MapUid) || !TryComp(ev.MapUid, out FTLDestinationComponent? dest))
            return;

        // Only one shuttle can occupy an expedition.
        dest.Enabled = false;
        Dirty(ev.MapUid, dest);
        _consoles.RefreshShuttleConsoles();
    }

    private void OnFTLStarted(ref FTLStartedEvent ev)
    {
        // On the way in: the ground under the arrival point is laid before anyone looks down at it.
        var target = _transform.ToMapCoordinates(ev.TargetCoordinates);
        if (_maps.TryGetMap(target.MapId, out var targetMap) &&
            TryComp(targetMap, out ZLExpeditionSkyComponent? arriving) &&
            TryComp(arriving.Ground, out BiomeComponent? biome))
        {
            var area = new Vector2(32f, 32f);
            _biome.Preload(arriving.Ground, biome, new Box2(target.Position - area, target.Position + area));
        }

        // On the way out of the sky: stock ends the expedition when the last shuttle leaves the ground. A shuttle
        // that leaves from the sky ends it the same way.
        if (!TryComp(ev.FromMapUid, out ZLExpeditionSkyComponent? leaving) || TerminatingOrDeleted(leaving.Ground))
            return;

        var shuttles = EntityQueryEnumerator<ShuttleComponent, TransformComponent>();
        while (shuttles.MoveNext(out _, out _, out var xform))
        {
            if (IsLevelOf(xform.MapUid, leaving.Ground))
                return;
        }

        QueueDel(leaving.Ground);
    }

    private void OnFTLCompleted(ref FTLCompletedEvent args)
    {
        if (!TryComp(args.MapUid, out ZLExpeditionSkyComponent? sky) ||
            !TryComp(sky.Ground, out SalvageExpeditionComponent? expedition))
        {
            return;
        }

        // Stock unpauses the map a shuttle arrives on, which is the sky. The ground wakes with it.
        _maps.SetPaused(sky.Ground, false);

        if (expedition.Stage != ExpeditionStage.Added)
            return;

        Announce(sky.Ground, Loc.GetString("salvage-expedition-announcement-countdown-minutes",
            ("duration", (expedition.EndTime - _timing.CurTime).Minutes)));

        if (expedition.DungeonLocation != Vector2.Zero)
        {
            var direction = ContentLocalizationManager.FormatDirection(expedition.DungeonLocation.GetDir()).ToLower();
            Announce(sky.Ground, Loc.GetString("salvage-expedition-announcement-dungeon", ("direction", direction)));
        }

        expedition.Stage = ExpeditionStage.Running;
        Dirty(sky.Ground, expedition);
    }

    private void OnConsoleFTLAttempt(ref ConsoleFTLAttemptEvent ev)
    {
        if (ev.Cancelled || !TryComp(ev.Uid, out TransformComponent? xform) || !TryGetGround(xform.MapUid, out var ground))
            return;

        // Nobody alive is left behind, on the ground or in the sky.
        var query = EntityQueryEnumerator<HumanoidProfileComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var mobState, out var mobXform))
        {
            if (!IsLevelOf(mobXform.MapUid, ground) || _mobState.IsDead(uid, mobState))
                continue;

            if (mobXform.GridUid != ev.Uid)
            {
                ev.Cancelled = true;
                ev.Reason = Loc.GetString("salvage-expedition-not-all-present");
                return;
            }
        }
    }

    /// <summary>
    /// As the expedition's time runs out stock sends every shuttle on the ground map home. This does the same for a
    /// shuttle still in the sky, which stock's query does not see.
    /// </summary>
    private void SendHome()
    {
        var query = EntityQueryEnumerator<ZLExpeditionLevelsComponent, SalvageExpeditionComponent>();
        while (query.MoveNext(out _, out var levels, out var expedition))
        {
            var remaining = expedition.EndTime - _timing.CurTime;
            var startup = TimeSpan.FromSeconds(_shuttles.DefaultStartupTime);
            if (remaining >= startup + TimeSpan.FromSeconds(0.5))
                continue;

            var ftlTime = (float) remaining.TotalSeconds;
            if (remaining < startup)
                ftlTime = MathF.Max(0, (float) remaining.TotalSeconds - 0.5f);
            ftlTime = MathF.Min(ftlTime, _shuttles.DefaultStartupTime);

            if (!TryComp(expedition.Station, out StationDataComponent? data))
                continue;

            EntityUid? home = null;
            foreach (var member in data.Grids)
            {
                home = member;
                break;
            }

            if (home == null)
                continue;

            var shuttles = AllEntityQuery<ShuttleComponent, TransformComponent>();
            while (shuttles.MoveNext(out var shuttleUid, out var shuttle, out var shuttleXform))
            {
                if (shuttleXform.MapUid != levels.Sky || HasComp<FTLComponent>(shuttleUid))
                    continue;

                _shuttles.FTLToDock(shuttleUid, shuttle, home.Value, ftlTime);
            }
        }
    }

    [SubscribeLocalEvent]
    private void OnStockAnnounce(Entity<ZLExpeditionLevelsComponent> ent, ref ZLExpeditionAnnounceEvent args)
    {
        // Stock's countdown messages go to the ground map. Whoever is still in the sky hears them too.
        if (TryComp(ent.Comp.Sky, out MapComponent? skyMap))
            args.Filter.AddInMap(skyMap.MapId, EntityManager);
    }

    /// <summary>Stock's expedition radio message, to everyone on the ground and in the sky.</summary>
    private void Announce(EntityUid ground, string text)
    {
        if (!TryComp(ground, out MapComponent? groundMap))
            return;

        var filter = Filter.BroadcastMap(groundMap.MapId);
        if (TryComp(ground, out ZLExpeditionLevelsComponent? levels) && TryComp(levels.Sky, out MapComponent? skyMap))
            filter.AddInMap(skyMap.MapId, EntityManager);

        _chat.ChatMessageToManyFiltered(filter, ChatChannel.Radio, text, text, ground, false, true, null);
    }
}

/// <summary>
/// Raised on an expedition's map as stock is about to send it a radio announcement, so the players on its other
/// levels can be added to those who hear it.
/// </summary>
[ByRefEvent]
public readonly record struct ZLExpeditionAnnounceEvent(Filter Filter);
