using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using static CoverRays.Lang;

namespace CoverRays;

// Replays every surroundings condition the game checks for a piece (or an egg on the ground),
// with the same points, masks and thresholds as the game's own methods (assembly_valheim):
//   Fermenter.UpdateCover / GetStatus, CraftingStation.CheckUsable / CheckFire,
//   Bed.Interact / CheckExposure / CheckEnemies / CheckFire / CheckWet,
//   Fireplace.CheckWet / CheckUnderTerrain / IsBurning, Smelter.UpdateSmelter / IsActive,
//   Windmill.CheckCover / GetPowerOutput, Beehive.UpdateBees / HaveFreeSpace / CheckBiome,
//   EggGrow.CanGrow, WispSpawner.GetStatus / HaveFreeSpace, Plant.UpdateHealth / HaveRoof /
//   HaveGrowSpace / GetClosestAttachPosRot.
// Cover rays are Cover.GetCoverForPoint (assembly_utils): the 17 rays of Cover.CreateCoverRays
// cast from point + v * minDistance along v for 30 - minDistance m; v stays unnormalized because
// CreateCoverRays only normalizes foreach copies. Cover is hits / 17. Roof is Cover.IsUnderRoof.
// Must run on the main thread.
internal static class Checks
{
    internal const float RayDistance = 30f;

    // Cover.CreateCoverRays, same order.
    internal static readonly Vector3[] Dirs =
    {
        new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f), new Vector3(-1f, 0f, 0f),
        new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, -1f), new Vector3(-1f, 0f, -1f),
        new Vector3(1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f),
        new Vector3(-1f, 1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(0f, 1f, 1f),
        new Vector3(0f, 1f, -1f), new Vector3(-1f, 1f, -1f), new Vector3(1f, 1f, -1f),
        new Vector3(-1f, 1f, 1f), new Vector3(1f, 1f, 1f)
    };

    private static readonly AccessTools.FieldRef<Fireplace, bool> FireCheckWaterLevel =
        AccessTools.FieldRefAccess<Fireplace, bool>("m_checkWaterLevel");

    private static int _coverMask, _fireSolidMask, _plantRoofMask, _plantSpaceMask, _plantPieceMask;
    private static readonly Collider[] Overlap = new Collider[30]; // Plant.s_colliders
    private static readonly Collider[] AttachHits = new Collider[10]; // Plant.s_hits

    internal sealed class Cond
    {
        public string Name;
        public string Value;
        public bool? Ok;  // null: information only
        public string Key; // for information lines whose change is worth a message
    }

    internal sealed class Rays
    {
        public Vector3 Point;
        public float MinDistance;
        public bool BlockedIsGood;
        public int Blocked;
        public float Cover;
        public readonly bool[] Hit = new bool[17];
        public readonly float[] Length = new float[17]; // along the normalized ray from point + v * minDistance
    }

    internal sealed class Report
    {
        public string Kind;
        public Vector3 LabelPoint;
        public Rays Rays; // null when the game uses no cover rays for this check
        public readonly List<Cond> Conds = new List<Cond>();
        public readonly List<(Vector3 a, Vector3 b, bool good)> Segments = new List<(Vector3, Vector3, bool)>();
        public readonly List<(Vector3 c, float r, bool good)> Rings = new List<(Vector3, float, bool)>();
        public string State;
        public bool Ok;

        public bool Check(string name, bool ok, string value)
        {
            Conds.Add(new Cond { Name = name, Ok = ok, Value = value });
            return ok;
        }

        public void Info(string name, string value, string key = null)
        {
            Conds.Add(new Cond { Name = name, Value = value, Key = key });
        }

        // The first failing condition, in the order the game tests them.
        public string FirstFail()
        {
            foreach (var c in Conds)
                if (c.Ok == false)
                    return c.Name;
            return null;
        }
    }

    // The ZNetView a hovered object belongs to, if it carries anything this mod checks.
    internal static ZNetView TargetOf(GameObject hover)
    {
        if (hover == null) return null;
        var nview = hover.GetComponentInParent<ZNetView>();
        return nview != null && Evaluate(nview).Count > 0 ? nview : null;
    }

    internal static string NameOf(ZNetView target)
    {
        var piece = target.GetComponent<Piece>();
        if (piece != null) return Localization.instance.Localize(piece.m_name);
        var item = target.GetComponent<ItemDrop>();
        if (item != null) return Localization.instance.Localize(item.m_itemData.m_shared.m_name);
        var plant = target.GetComponent<Plant>();
        if (plant != null) return Localization.instance.Localize(plant.m_name);
        return Utils.GetPrefabName(target.gameObject);
    }

    internal static List<Report> Evaluate(ZNetView target)
    {
        var list = new List<Report>();
        if (target == null || !target.IsValid()) return list;
        var zdo = target.GetZDO();
        if (_coverMask == 0)
        {
            _coverMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
            _fireSolidMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");
            _plantRoofMask = LayerMask.GetMask("Default", "static_solid", "piece");
            _plantSpaceMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid");
            _plantPieceMask = LayerMask.GetMask("piece");
        }

        var fer = target.GetComponentInChildren<Fermenter>();
        if (fer != null && fer.m_roofCheckPoint != null) list.Add(FermenterReport(fer, zdo));
        var cs = target.GetComponentInChildren<CraftingStation>();
        if (cs != null && (cs.m_craftRequireRoof && cs.m_roofCheckPoint != null || cs.m_craftRequireFire))
            list.Add(StationReport(cs));
        var bed = target.GetComponentInChildren<Bed>();
        if (bed != null && bed.m_spawnPoint != null) list.Add(BedReport(bed, zdo));
        var fp = target.GetComponentInChildren<Fireplace>();
        if (fp != null) list.Add(FireReport(fp, zdo));
        var sm = target.GetComponentInChildren<Smelter>();
        if (sm != null) list.Add(SmelterReport(sm, zdo));
        var mill = target.GetComponentInChildren<Windmill>();
        if (mill != null && mill.m_propeller != null) list.Add(WindmillReport(mill));
        var hive = target.GetComponentInChildren<Beehive>();
        if (hive != null && hive.m_coverPoint != null) list.Add(BeehiveReport(hive, zdo));
        var egg = target.GetComponentInChildren<EggGrow>();
        if (egg != null && target.GetComponent<ItemDrop>() != null) list.Add(EggReport(egg, target.GetComponent<ItemDrop>(), zdo));
        var wisp = target.GetComponentInChildren<WispSpawner>();
        if (wisp != null && wisp.m_coverPoint != null && wisp.m_spawnPoint != null) list.Add(WispReport(wisp));
        var plant = target.GetComponentInChildren<Plant>();
        if (plant != null) list.Add(PlantReport(plant, zdo));
        return list;
    }

    // Fermenter.UpdateCover (every 10 s; when exposed or roofless the owner restarts the timer of a
    // fermenting barrel) and Fermenter.GetStatus.
    private static Report FermenterReport(Fermenter fer, ZDO zdo)
    {
        var p = fer.m_roofCheckPoint.position;
        var r = new Report { Kind = T("fermenter", "fermentador"), Rays = Cast(p, 0.5f, true), LabelPoint = p };
        var roof = Cover.IsUnderRoof(p);
        r.Check(T("under roof", "bajo techo"), roof, YesNo(roof));
        var covered = r.Check(T("cover >= 70%", "cobertura >= 70%"), r.Rays.Cover >= 0.7f, CoverText(r.Rays));

        string status, progress;
        if (zdo.GetInt(ZDOVars.s_content) == 0) status = progress = "empty";
        else
        {
            var start = zdo.GetLong(ZDOVars.s_startTime, 0L);
            var elapsed = start == 0L ? -1.0 : (ZNet.instance.GetTime() - new System.DateTime(start)).TotalSeconds;
            status = elapsed > fer.m_fermentationDuration ? "ready" : "fermenting";
            progress = status == "ready" ? "ready" :
                Percent(Mathf.Clamp01((float)(elapsed / fer.m_fermentationDuration))) + T(" of ", " de ") +
                Mathf.RoundToInt(fer.m_fermentationDuration / 60f) + " min";
        }
        r.Info(T("fermentation", "fermentación"), progress == "empty" ? T("empty", "vacío") : progress == "ready" ? T("ready", "listo") : progress, status);

        r.Ok = roof && covered;
        // Only a fermenting barrel is affected: ResetFermentationTimer checks Status.Fermenting.
        r.State = status == "fermenting" && !r.Ok
            ? T("fermentation restarts: ", "la fermentación se reinicia: ") + (!roof ? T("no roof", "sin techo") : T("exposed", "expuesto"))
            : status == "empty" ? T("empty", "vacío") : status == "ready" ? T("ready", "listo") : T("fermenting", "fermentando");
        return r;
    }

    // CraftingStation.CheckUsable: roof, then cover >= 0.7 (m_craftRequireRoof), then m_haveFire
    // (m_craftRequireFire), which CraftingStation.CheckFire sets from
    // EffectArea.IsPointPlus025InsideBurningArea(position). The no-cost cheat skips all of them.
    private static Report StationReport(CraftingStation cs)
    {
        var p = cs.m_craftRequireRoof && cs.m_roofCheckPoint != null ? cs.m_roofCheckPoint.position : cs.transform.position;
        var r = new Report { Kind = T("crafting station", "estación de trabajo"), LabelPoint = p };
        if (cs.m_craftRequireRoof && cs.m_roofCheckPoint != null)
        {
            r.Rays = Cast(p, 0.5f, true);
            var roof = Cover.IsUnderRoof(p);
            r.Check(T("under roof", "bajo techo"), roof, YesNo(roof));
            r.Check(T("cover >= 70%", "cobertura >= 70%"), r.Rays.Cover >= 0.7f, CoverText(r.Rays));
        }
        if (cs.m_craftRequireFire)
        {
            var fire = EffectArea.IsPointPlus025InsideBurningArea(cs.transform.position);
            r.Check(T("fire nearby", "fuego cerca"), fire, fire ? T("yes", "sí") : T("no burning area here", "no hay zona con fuego aquí"));
        }
        var p0 = Player.m_localPlayer;
        if (p0 != null && p0.NoCostCheat()) r.Info(T("no-cost cheat", "truco sin costo"), T("on: the game skips these checks", "activo: el juego omite estas comprobaciones"));
        var fail = r.FirstFail();
        r.Ok = fail == null;
        r.State = fail == null ? T("usable", "usable") : T("not usable: ", "no usable: ") + fail;
        return r;
    }

    // Bed.CheckExposure (claiming and sleeping): roof, then cover >= 0.8 at GetSpawnPoint().
    // Sleeping (Bed.Interact on your current spawn bed) also needs EnvMan.CanSleep, CheckEnemies
    // (!player.IsSensed()), CheckFire (Heat area at the bed's position) and CheckWet (no Wet effect).
    private static Report BedReport(Bed bed, ZDO zdo)
    {
        var p = bed.GetSpawnPoint();
        var r = new Report { Kind = T("bed", "cama"), Rays = Cast(p, 0.5f, true), LabelPoint = p };
        var roof = Cover.IsUnderRoof(p);
        r.Check(T("under roof", "bajo techo"), roof, YesNo(roof));
        r.Check(T("cover >= 80%", "cobertura >= 80%"), r.Rays.Cover >= 0.8f, CoverText(r.Rays));
        var exposureOk = r.FirstFail() == null;

        var owner = zdo.GetLong(ZDOVars.s_owner, 0L);
        var profile = Game.instance != null ? Game.instance.GetPlayerProfile() : null;
        var mine = profile != null && owner == profile.GetPlayerID();
        var sleepPrefix = T("sleep: ", "dormir: ");
        r.Check(sleepPrefix + T("your current spawn bed", "tu cama de reaparición actual"), mine && bed.IsCurrent(),
            owner == 0L ? T("unclaimed", "sin dueño") : !mine ? T("owned by ", "de ") + zdo.GetString(ZDOVars.s_ownerName) :
            bed.IsCurrent() ? T("yes", "sí") : T("yours, not the current spawn point", "tuya, pero no es tu punto de reaparición actual"));
        r.Check(sleepPrefix + T("sleeping time", "hora de dormir"), EnvMan.CanSleep(), EnvMan.CanSleep() ? T("yes", "sí") : T("not yet", "aún no"));
        var player = Player.m_localPlayer;
        if (player != null)
        {
            var sensed = player.IsSensed();
            r.Check(sleepPrefix + T("no enemies sensing you", "sin enemigos que te detecten"), !sensed, sensed ? T("sensed", "detectado") : T("none", "ninguno"));
        }
        var heat = EffectArea.IsPointInsideArea(bed.transform.position, EffectArea.Type.Heat) != null;
        r.Check(sleepPrefix + T("fire heat at the bed", "calor de fuego en la cama"), heat, heat ? T("yes", "sí") : T("no heat area", "sin zona de calor"));
        if (player != null)
        {
            var wet = player.GetSEMan().HaveStatusEffect(SEMan.s_statusEffectWet);
            r.Check(sleepPrefix + T("you are dry", "estás seco"), !wet, wet ? T("wet", "mojado") : T("dry", "seco"));
        }

        Comfort(r, p, exposureOk);

        var fail = r.FirstFail();
        r.Ok = fail == null;
        r.State = !exposureOk ? (roof ? T("too exposed", "demasiado expuesta") : T("no roof", "sin techo"))
            : fail == null ? T("can sleep", "puedes dormir")
            : T("spawn ok, can't sleep: ", "reaparición ok, no puedes dormir: ") + fail.Substring(sleepPrefix.Length);
        return r;
    }

    // SE_Rested.CalculateComfortLevel: 1, +1 in shelter, then for every comfort piece within 10 m
    // (Piece.GetAllComfortPiecesInRadius: 3D distance to the piece's pivot, ghosts excluded), sorted
    // by PieceComfortSort (group, comfort descending, name descending), add Piece.GetComfort unless
    // the previous piece shares its group (not None) or its name. GetComfort is 0 while
    // m_comfortObject is inactive (an unlit fire). Player.UpdateBaseValue recalculates it every 2 s
    // from the player's position, which Player.UpdateAttach pins to the bed's spawn point while
    // sleeping. Shelter is Player.InShelter (roof and cover >= 80% at the player's centre); the bed's
    // own exposure check at the spawn point stands in for it.
    private const float ComfortRadius = 10f;
    private const float ComfortNear = 14f;
    private static readonly List<Piece> ComfortPieces = new List<Piece>();

    private static readonly System.Comparison<Piece> ComfortSort =
        AccessTools.MethodDelegate<System.Comparison<Piece>>(AccessTools.Method(typeof(SE_Rested), "PieceComfortSort"));

    private static void Comfort(Report r, Vector3 p, bool shelter)
    {
        var level = SE_Rested.CalculateComfortLevel(shelter, p);
        r.Info(T("comfort", "confort"), level + (shelter ? "" : T(" (no shelter: pieces don't count)", " (sin refugio: las piezas no cuentan)")), "comfort " + level);
        r.Rings.Add((p, ComfortRadius, shelter));

        ComfortPieces.Clear();
        Piece.GetAllComfortPiecesInRadius(p, ComfortNear, ComfortPieces);
        var inside = new List<Piece>();
        foreach (var piece in ComfortPieces)
            if (Vector3.Distance(p, piece.transform.position) < ComfortRadius) inside.Add(piece);
        inside.Sort(ComfortSort);

        // Rows grouped by name and status: (sort order, name, status) -> count, nearest distance.
        var rows = new Dictionary<(int, string, string), (int n, float d)>();
        void Add(int order, string name, string status, float d)
        {
            var k = (order, name, status);
            rows[k] = rows.TryGetValue(k, out var v) ? (v.n + 1, Mathf.Min(v.d, d)) : (1, d);
        }

        Piece counted = null;
        for (var i = 0; i < inside.Count; i++)
        {
            var piece = inside[i];
            var d = Vector3.Distance(p, piece.transform.position);
            var name = Label(piece);
            var prev = i > 0 ? inside[i - 1] : null;
            var skipped = prev != null && ((piece.m_comfortGroup != Piece.ComfortGroup.None &&
                                            piece.m_comfortGroup == prev.m_comfortGroup) || piece.m_name == prev.m_name);
            if (!skipped) counted = piece;
            var good = shelter && !skipped && piece.GetComfort() > 0;
            r.Segments.Add((p, piece.transform.position, good));
            if (skipped)
                Add(1, name, piece.m_name == counted.m_name ? T("duplicate, counts once", "repetida, cuenta una vez") : T("covered by ", "cubierta por ") + Label(counted), d);
            else if (piece.GetComfort() == 0) Add(2, name, T("off: gives 0 until lit or active", "apagada: da 0 hasta encenderse o activarse"), d);
            else Add(0, "+" + piece.GetComfort() + " " + name, shelter ? T("counts", "cuenta") : T("would count with shelter", "contaría con refugio"), d);
        }
        foreach (var piece in ComfortPieces)
        {
            var d = Vector3.Distance(p, piece.transform.position);
            if (d < ComfortRadius) continue;
            r.Segments.Add((p, piece.transform.position, false));
            Add(3, "+" + piece.m_comfort + " " + Label(piece), T("out of range by ", "fuera de alcance por ") + N(d - ComfortRadius) + " m", d);
        }

        var sorted = new List<KeyValuePair<(int, string, string), (int n, float d)>>(rows);
        sorted.Sort((a, b) => a.Key.Item1 != b.Key.Item1 ? a.Key.Item1.CompareTo(b.Key.Item1) : a.Value.d.CompareTo(b.Value.d));
        foreach (var row in sorted)
            r.Info("  " + row.Key.Item2 + (row.Value.n > 1 ? " x" + row.Value.n : ""),
                row.Key.Item3 + ", " + N(row.Value.d) + " m");
        if (ComfortPieces.Count == 0) r.Info(T("  comfort pieces", "  piezas de confort"), T("none within ", "ninguna en ") + N(ComfortNear) + " m");
    }

    private static string Label(Piece piece)
    {
        var name = Localization.instance.Localize(piece.m_name);
        return piece.m_comfortGroup == Piece.ComfortGroup.None ? name : name + " (" + ComfortGroup(piece.m_comfortGroup) + ")";
    }

    // Fireplace.IsBurning (switched on, fuel, not m_blocked, not under water), Fireplace.CheckUnderTerrain
    // (m_blocked: terrain above, a solid 0.5 m ray up, smoke spawner blocked; skipped with
    // m_disableCoverCheck) and Fireplace.CheckWet (low flame: wind >= 0.8 and cover < 0.7, else wet
    // and no roof; only fires with a low and a high flame). Fires with m_canTurnOff go out when wet.
    private static Report FireReport(Fireplace fp, ZDO zdo)
    {
        var pos = fp.transform.position;
        var p = pos + Vector3.up * fp.m_coverCheckOffset;
        var weather = fp.m_enabledObjectLow != null && fp.m_enabledObjectHigh != null;
        var r = new Report { Kind = T("fire", "fuego"), LabelPoint = p, Rays = weather ? Cast(p, 0.5f, true) : null };

        var on = zdo.GetInt(ZDOVars.s_state, 1) == 1;
        r.Check(T("switched on", "encendido"), on, on ? T("on", "prendido") : T("off", "apagado"));
        var fuel = zdo.GetFloat(ZDOVars.s_fuel);
        if (fp.m_infiniteFuel) r.Info(T("fuel", "combustible"), T("infinite", "infinito"));
        else r.Check(T("fuel > 0", "combustible > 0"), fuel > 0f, Mathf.Ceil(fuel) + "/" + (int)fp.m_maxFuel);
        if (!fp.m_disableCoverCheck)
        {
            var terrain = Heightmap.GetHeight(pos, out var h) && h > pos.y + fp.m_checkTerrainOffset;
            r.Check(T("not buried in terrain", "no enterrado en el terreno"), !terrain, terrain ? T("terrain ", "terreno ") + N(h - pos.y) + T(" m above", " m por encima") : T("clear", "libre"));
            var solid = Physics.Raycast(p, Vector3.up, out var hit, 0.5f, _fireSolidMask);
            r.Check(T("nothing solid 0.5 m above", "nada sólido 0.5 m arriba"), !solid, solid ? What(hit.collider) : T("clear", "libre"));
            r.Segments.Add((p, p + Vector3.up * 0.5f, !solid));
            if (fp.m_smokeSpawner != null)
            {
                var blocked = fp.m_smokeSpawner.IsBlocked();
                r.Check(T("smoke can escape", "el humo puede salir"), !blocked, blocked ? T("blocked", "bloqueado") : T("yes", "sí"));
            }
        }
        if (FireCheckWaterLevel(fp))
        {
            WaterVolume volume = null;
            var under = Floating.IsUnderWater(fp.m_enabledObject ? fp.m_enabledObject.transform.position : pos, ref volume);
            r.Check(T("not under water", "no está bajo el agua"), !under, under ? T("under water", "bajo el agua") : T("dry", "seco"));
        }

        var burnFail = r.FirstFail();
        string why = null;
        if (weather)
        {
            var env = EnvMan.instance;
            var wind = env != null ? env.GetWindIntensity() : 0f;
            var windy = wind >= 0.8f;
            var roof = Cover.IsUnderRoof(p);
            var wet = EnvMan.IsWet();
            if (!r.Check(T("wind < 0.8 or cover >= 70%", "viento < 0.8 o cobertura >= 70%"), !windy || r.Rays.Cover >= 0.7f,
                    T("wind ", "viento ") + N(wind) + ", " + CoverText(r.Rays)))
                why = T("storm wind", "viento fuerte");
            if (!r.Check(T("dry weather or under roof", "clima seco o bajo techo"), !wet || roof,
                    (wet ? T("wet", "mojado") : T("dry", "seco")) + T(", roof ", ", techo ") + YesNo(roof)) &&
                why == null)
                why = T("rain, no roof", "lluvia sin techo");
        }
        else r.Info(T("weather", "clima"), T("no effect on this fire", "no afecta a este fuego"));

        if (!fp.IsBurning())
            r.State = !on ? T("off", "apagado") : T("out: ", "apagado: ") + (burnFail ?? T("not burning", "no arde"));
        else r.State = why == null ? "OK" : (fp.m_canTurnOff ? T("going out in ", "se apaga por ") : T("low in ", "llama baja por ")) + why;
        r.Ok = fp.IsBurning() && why == null;
        return r;
    }

    // Smelter.UpdateSmelter: each second of progress needs fuel (m_maxFuel != 0), queued ore
    // (m_maxOre != 0), m_secPerProduct > 0, the roof (m_requiresRoof, Cover.IsUnderRoof at
    // m_roofCheckPoint), unblocked smoke (m_smokeSpawner.IsBlocked) and runs at
    // m_windmill.GetPowerOutput() speed when it has a windmill.
    private static Report SmelterReport(Smelter sm, ZDO zdo)
    {
        var p = sm.m_requiresRoof && sm.m_roofCheckPoint != null ? sm.m_roofCheckPoint.position : sm.transform.position;
        var r = new Report { Kind = T("smelter", "fundición"), LabelPoint = p };
        if (sm.m_maxFuel != 0)
        {
            var fuel = zdo.GetFloat(ZDOVars.s_fuel);
            r.Check(T("fuel > 0", "combustible > 0"), fuel > 0f, Mathf.Ceil(fuel) + "/" + sm.m_maxFuel);
        }
        if (sm.m_maxOre != 0)
        {
            var queued = zdo.GetInt(ZDOVars.s_queued);
            r.Check(T("something queued", "algo en cola"), queued > 0, queued + "/" + sm.m_maxOre);
        }
        if (sm.m_secPerProduct <= 0f) r.Check(T("has a product time", "tiene tiempo de producción"), false, N(sm.m_secPerProduct));
        if (sm.m_requiresRoof && sm.m_roofCheckPoint != null)
        {
            var roof = Cover.IsUnderRoof(p);
            r.Check(T("under roof", "bajo techo"), roof, YesNo(roof));
            r.Segments.Add((p, p + Vector3.up * 2f, roof));
        }
        var smoke = sm.m_smokeSpawner != null && sm.m_smokeSpawner.IsBlocked();
        if (sm.m_smokeSpawner != null) r.Check(T("smoke can escape", "el humo puede salir"), !smoke, smoke ? T("blocked", "bloqueado") : T("yes", "sí"));
        if (sm.m_windmill != null)
        {
            var power = sm.m_windmill.GetPowerOutput();
            r.Check(T("windmill turning", "molino girando"), power > 0f, T("speed ", "velocidad ") + Percent(power));
        }
        var fail = r.FirstFail();
        r.Ok = fail == null;
        r.State = fail == null ? T("working", "funcionando") : T("idle: ", "parada: ") + fail;
        return r;
    }

    // Windmill.CheckCover (cover at m_propeller every 5 s) and Windmill.GetPowerOutput:
    // (1 - cover) * LerpStep(m_minWindSpeed, 1, wind intensity). Blocked rays cost power.
    private static Report WindmillReport(Windmill mill)
    {
        var p = mill.m_propeller.position;
        var r = new Report { Kind = T("windmill", "molino"), Rays = Cast(p, 0.5f, false), LabelPoint = p };
        var env = EnvMan.instance;
        var wind = env != null ? env.GetWindIntensity() : 0f;
        var windFactor = Utils.LerpStep(mill.m_minWindSpeed, 1f, wind);
        r.Check(T("wind above ", "viento sobre ") + N(mill.m_minWindSpeed), windFactor > 0f, T("wind ", "viento ") + N(wind) + " -> " + Percent(windFactor));
        r.Check(T("propeller not fully covered", "hélice no cubierta del todo"), r.Rays.Cover < 1f, CoverText(r.Rays) + " -> " + Percent(1f - r.Rays.Cover));
        var power = (1f - r.Rays.Cover) * windFactor;
        r.Info(T("power", "potencia"), Percent(power));
        r.Ok = power > 0f;
        r.State = r.Ok ? T("turning", "girando") : T("stopped: ", "detenido: ") + r.FirstFail();
        return r;
    }

    // Beehive.UpdateBees: honey accrues when CheckBiome ((FindBiome(position) & m_biome) != 0) and
    // HaveFreeSpace (cover at m_coverPoint < m_maxCover). Daylight (m_effectOnlyInDaylight) only
    // gates the bees effect and the "sleeping" message in Beehive.Interact.
    private static Report BeehiveReport(Beehive hive, ZDO zdo)
    {
        var p = hive.m_coverPoint.position;
        var r = new Report { Kind = T("beehive", "colmena"), LabelPoint = p };
        var biome = Heightmap.FindBiome(hive.transform.position);
        r.Check(T("biome", "bioma"), (biome & hive.m_biome) != 0, Biome(biome) + ((biome & hive.m_biome) != 0 ? "" : T(", needs ", ", requiere ") + Biome(hive.m_biome)));
        if (hive.m_maxCover > 0f)
        {
            r.Rays = Cast(p, 0.5f, false);
            r.Check(T("free space: cover < ", "espacio libre: cobertura < ") + Percent(hive.m_maxCover), r.Rays.Cover < hive.m_maxCover, CoverText(r.Rays));
        }
        var producing = r.FirstFail() == null;
        if (hive.m_effectOnlyInDaylight)
            r.Check(T("daylight (bees awake; honey accrues anyway)", "luz de día (las abejas despiertan; la miel se acumula igual)"), EnvMan.IsDaylight(), EnvMan.IsDaylight() ? T("day", "día") : T("night", "noche"));
        r.Info(T("honey", "miel"), zdo.GetInt(ZDOVars.s_level) + "/" + hive.m_maxHoney);
        r.Ok = producing;
        r.State = producing ? T("making honey", "haciendo miel") : T("no honey: ", "sin miel: ") + r.FirstFail();
        return r;
    }

    // EggGrow.CanGrow: stack of 1, Heat area within 0.5 m (m_requireNearbyFire), and roof plus cover
    // >= m_requireCoverPercentige with GetCoverForPoint(..., minDistance 0.1) (m_requireUnderRoof).
    private static Report EggReport(EggGrow egg, ItemDrop item, ZDO zdo)
    {
        var p = egg.transform.position;
        var r = new Report { Kind = T("egg", "huevo"), LabelPoint = p };
        var stack = item.m_itemData.m_stack;
        r.Check(T("alone (stack of 1)", "solo (pila de 1)"), stack <= 1, T("stack ", "pila ") + stack);
        if (egg.m_requireNearbyFire)
        {
            var heat = EffectArea.IsPointInsideArea(p, EffectArea.Type.Heat, 0.5f) != null;
            r.Check(T("fire heat within 0.5 m", "calor de fuego a menos de 0.5 m"), heat, heat ? T("yes", "sí") : T("no heat area", "sin zona de calor"));
            r.Rings.Add((p, 0.5f, heat));
        }
        if (egg.m_requireUnderRoof)
        {
            r.Rays = Cast(p, 0.1f, true);
            var roof = Cover.IsUnderRoof(p);
            r.Check(T("under roof", "bajo techo"), roof, YesNo(roof));
            r.Check(T("cover >= ", "cobertura >= ") + Percent(egg.m_requireCoverPercentige), r.Rays.Cover >= egg.m_requireCoverPercentige, CoverText(r.Rays));
        }
        var start = zdo.GetFloat(ZDOVars.s_growStart);
        if (start > 0f)
            r.Info(T("warming", "calentamiento"), T("hatches in ", "eclosiona en ") + Mathf.Max(0, Mathf.CeilToInt((float)(start + egg.m_growTime - ZNet.instance.GetTimeSeconds()))) + " s", "warm");
        else r.Info(T("warming", "calentamiento"), T("cold", "frío"), "cold");
        var fail = r.FirstFail();
        r.Ok = fail == null;
        r.State = fail == null ? T("warm", "tibio") : T("cold: ", "frío: ") + fail;
        return r;
    }

    // WispSpawner.GetStatus: NoSpace (cover at m_coverPoint >= m_maxCover; m_dontSpawnInCover is
    // not read), TooBright (m_onlySpawnAtNight and daylight), Full (wisps within m_maxSpawnedArea of
    // m_spawnPoint >= m_maxSpawned).
    private static Report WispReport(WispSpawner wisp)
    {
        var p = wisp.m_coverPoint.position;
        var r = new Report { Kind = T("wisp lure", "señuelo de wisps"), LabelPoint = p };
        if (wisp.m_maxCover > 0f)
        {
            r.Rays = Cast(p, 0.5f, false);
            r.Check(T("free space: cover < ", "espacio libre: cobertura < ") + Percent(wisp.m_maxCover), r.Rays.Cover < wisp.m_maxCover, CoverText(r.Rays));
        }
        if (wisp.m_onlySpawnAtNight)
            r.Check(T("night", "noche"), !EnvMan.IsDaylight(), EnvMan.IsDaylight() ? T("day", "día") : T("night", "noche"));
        var n = LuredWisp.GetWispsInArea(wisp.m_spawnPoint.position, wisp.m_maxSpawnedArea);
        r.Check(T("room for wisps", "espacio para wisps"), n < wisp.m_maxSpawned, n + "/" + wisp.m_maxSpawned + T(" within ", " en ") + N(wisp.m_maxSpawnedArea) + " m");
        r.Rings.Add((wisp.m_spawnPoint.position, wisp.m_maxSpawnedArea, n < wisp.m_maxSpawned));
        var fail = r.FirstFail();
        r.Ok = fail == null;
        r.State = fail == null ? T("wisps are coming", "vienen wisps") : T("no wisps: ", "sin wisps: ") + fail;
        return r;
    }

    // Plant.UpdateHealth, in order: biome, cultivated ground (m_needCultivatedGround), too hot
    // (Ashlands outside a shield, unless m_tolerateHeat), too cold (Mountain/DeepNorth outside a
    // shield, unless m_tolerateCold), HaveRoof (100 m ray up on Default, static_solid, piece),
    // HaveGrowSpace (m_growRadius sphere, and m_growRadiusVines for vines), and an attach piece
    // for vines (m_attachDistance). Plants younger than 10 s are always healthy.
    private static Report PlantReport(Plant plant, ZDO zdo)
    {
        var pos = plant.transform.position;
        var r = new Report { Kind = T("plant", "planta"), LabelPoint = pos + Vector3.up * 0.5f };
        var heightmap = Heightmap.FindHeightmap(pos);
        if (heightmap != null)
        {
            var biome = heightmap.GetBiome(pos);
            r.Check(T("biome", "bioma"), (biome & plant.m_biome) != 0, Biome(biome) + ((biome & plant.m_biome) != 0 ? "" : T(", needs ", ", requiere ") + Biome(plant.m_biome)));
            if (plant.m_needCultivatedGround)
            {
                var cultivated = heightmap.IsCultivated(pos);
                r.Check(T("cultivated ground", "suelo cultivado"), cultivated, YesNo(cultivated));
            }
            var shield = ShieldGenerator.IsInsideShield(pos);
            if (!plant.m_tolerateHeat && biome == Heightmap.Biome.AshLands)
                r.Check(T("not too hot (", "sin demasiado calor (") + Biome(Heightmap.Biome.AshLands) + T(" needs a shield)", " necesita un escudo)"), shield, shield ? T("inside shield", "dentro del escudo") : T("no shield", "sin escudo"));
            if (!plant.m_tolerateCold && (biome == Heightmap.Biome.DeepNorth || biome == Heightmap.Biome.Mountain))
                r.Check(T("not too cold (needs a shield)", "sin demasiado frío (necesita un escudo)"), shield, shield ? T("inside shield", "dentro del escudo") : T("no shield", "sin escudo"));
        }

        var roofed = Physics.Raycast(pos, Vector3.up, out var roofHit, 100f, _plantRoofMask);
        r.Check(T("open sky above", "cielo abierto arriba"), !roofed, roofed ? What(roofHit.collider) + T(" at +", " a +") + N(roofHit.distance) + " m" : T("yes", "sí"));
        r.Segments.Add((pos, pos + Vector3.up * (roofed ? roofHit.distance : 100f), !roofed));

        string blocker = null;
        var n = Physics.OverlapSphereNonAlloc(pos, plant.m_growRadius, Overlap, _plantSpaceMask);
        for (var i = 0; i < n && blocker == null; i++)
        {
            var other = Overlap[i].GetComponent<Plant>();
            if (!other || (other != plant && other.GetStatus() == Plant.Status.Healthy))
                blocker = other ? Healthy(Localization.instance.Localize(other.m_name)) : What(Overlap[i]);
        }
        if (blocker == null && plant.m_growRadiusVines > 0f)
        {
            n = Physics.OverlapSphereNonAlloc(pos, plant.m_growRadiusVines, Overlap, _plantSpaceMask);
            for (var i = 0; i < n && blocker == null; i++)
                if (Overlap[i].GetComponentInParent<Vine>() != null) blocker = T("vine", "enredadera");
        }
        r.Check(T("free space (", "espacio libre (") + N(plant.m_growRadius) + " m)", blocker == null, blocker ?? T("yes", "sí"));
        r.Rings.Add((pos, plant.m_growRadius, blocker == null));

        if (plant.m_attachDistance > 0f)
        {
            var attach = HasAttachPoint(plant, pos);
            r.Check(T("wall to climb within ", "pared para trepar a menos de ") + N(plant.m_attachDistance) + " m", attach, YesNo(attach));
        }

        var planted = (ZNet.instance.GetTime() - new System.DateTime(zdo.GetLong(ZDOVars.s_plantTime, ZNet.instance.GetTime().Ticks))).TotalSeconds;
        if (planted < 10.0) r.Info(T("just planted", "recién plantada"), T("healthy for the first 10 s", "sana los primeros 10 s"));
        r.Info(T("game status (updated every 10 s)", "estado del juego (se actualiza cada 10 s)"), PlantStatus(plant.GetStatus()));
        var fail = planted < 10.0 ? null : r.FirstFail();
        r.Ok = fail == null;
        r.State = fail == null ? T("healthy", "sana") : T("not growing: ", "no crece: ") + fail;
        return r;
    }

    // Plant.GetClosestAttachObject + GetClosestAttachPosRot without their Terminal logging.
    private static bool HasAttachPoint(Plant plant, Vector3 from)
    {
        var n = Physics.OverlapSphereNonAlloc(from, plant.m_attachDistance, AttachHits, _plantPieceMask);
        Collider best = null;
        var bestDist = float.MaxValue;
        for (var i = 0; i < n; i++)
        {
            var c = AttachHits[i];
            var d = Vector3.Distance(from, c.bounds.center);
            if (d >= bestDist) continue;
            var piece = c.GetComponentInParent<Piece>();
            if ((object)piece != null && !piece.m_noVines)
            {
                best = c;
                bestDist = d;
            }
        }
        if ((object)best == null) return false;
        if (from.y < best.bounds.min.y) from.y += best.bounds.min.y - from.y + 0.01f;
        if (from.y > best.bounds.max.y) from.y += best.bounds.max.y - from.y - 0.01f;
        var target = best.ClosestPoint(from);
        return Physics.Raycast(from, target - from, out var hit, 50f, _plantPieceMask) && hit.collider && !hit.collider.attachedRigidbody;
    }

    private static Rays Cast(Vector3 point, float minDistance, bool blockedIsGood)
    {
        var rays = new Rays { Point = point, MinDistance = minDistance, BlockedIsGood = blockedIsGood };
        for (var i = 0; i < Dirs.Length; i++)
        {
            var v = Dirs[i];
            var hit = Physics.Raycast(point + v * minDistance, v, out var info, RayDistance - minDistance, _coverMask);
            rays.Hit[i] = hit;
            rays.Length[i] = hit ? info.distance : RayDistance - minDistance;
            if (hit) rays.Blocked++;
        }
        rays.Cover = rays.Blocked / (float)Dirs.Length;
        return rays;
    }

    private static string What(Collider c)
    {
        var piece = c.GetComponentInParent<Piece>();
        if (piece != null) return Localization.instance.Localize(piece.m_name);
        if (c.GetComponentInParent<Heightmap>() != null) return T("terrain", "terreno");
        return Utils.GetPrefabName(c.transform.root.gameObject);
    }

    internal static string Percent(float v) => Mathf.RoundToInt(v * 100f) + "%";
    private static string CoverText(Rays r) => Percent(r.Cover) + " (" + r.Blocked + "/17)";
    private static string YesNo(bool b) => b ? T("yes", "sí") : T("no", "no");
    private static string Healthy(string plant) => T("healthy ", "") + plant + T("", " sana");
    private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
