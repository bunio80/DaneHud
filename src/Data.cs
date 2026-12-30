using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;
using Ing = Sandbox.ModAPI.Ingame;

namespace DaneHud
{
    internal class ItemAmount
    {
        public string Key;      // Id definicji, np. MyObjectBuilder_Ore/Iron
        public string Subtype;
        public string Name;
        public ItemCat Cat;
        public double Amount;
    }

    internal class AutoEntry
    {
        public string Name;
        public double Current, Wanted;
        public string Op;       // ">", "=", "<"
        public string Extra;    // modyfikatory i [A:...]
    }

    /// <summary>Stan grida, w którym siedzi gracz (kokpit/fotel/zdalne sterowanie). Liczone raz na odświeżenie, leniwie.</summary>
    internal partial class Ctx
    {
        public static readonly MyDefinitionId Elec = MyResourceDistributorComponent.ElectricityId;
        public static readonly MyDefinitionId H2 = MyDefinitionId.Parse("MyObjectBuilder_GasProperties/Hydrogen");

        public Ing.IMyShipController Controller;
        public IMyCubeGrid Grid;
        /// <summary>v38: profil grida (limity autocraftingu Logistyki); null = brak.</summary>
        public GridProfile Profile;
        /// <summary>v38: dane z innego grida niz ten, w ktorym siedzisz (tylko bloki z dostepem).</summary>
        public bool Remote;
        public readonly List<IMyCubeGrid> Grids = new List<IMyCubeGrid>();
        public readonly List<MyCubeBlock> Blocks = new List<MyCubeBlock>();
        public readonly HashSet<long> BlockIds = new HashSet<long>();

        Dictionary<string, ItemAmount> items, cargoItems;
        public Dictionary<string, ItemAmount> Items(bool onlyCargo) =>
            onlyCargo ? (cargoItems ?? (cargoItems = CountItems(Blocks.Where(b => b is Ing.IMyCargoContainer)))) : (items ?? (items = CountItems(Blocks)));

        public static Ctx Collect()
        {
            var ctrl = MyAPIGateway.Session?.ControlledObject as Ing.IMyShipController;
            var grid = (ctrl as IMyCubeBlock)?.CubeGrid;
            if (ctrl == null || grid == null) return null;

            return ForGrid(grid, ctrl);
        }

        /// <summary>Stan grida (z podgridami mechanicznymi); kontroler może być null (tryb „w pobliżu”).</summary>
        public static Ctx ForGrid(IMyCubeGrid grid, Ing.IMyShipController ctrl)
        {
            var c = new Ctx { Controller = ctrl, Grid = grid };
            try { MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Mechanical, c.Grids); } catch { }
            if (c.Grids.Count == 0) c.Grids.Add(grid);
            foreach (var g in c.Grids)
            {
                var mg = g as MyCubeGrid;
                if (mg == null) continue;
                foreach (var b in mg.GetFatBlocks())
                {
                    if (b == null || b.Closed) continue;
                    c.Blocks.Add(b);
                    c.BlockIds.Add(b.EntityId);
                }
            }
            return c;
        }

        static DateTime nameScan;
        static readonly Dictionary<long, long> nameHits = new Dictionary<long, long>();   // profil (stare Id) » znaleziony grid

        /// <summary>
        /// v35: najbliższy grid z włączoną Logistyką w zasięgu (metry) od gracza — gdy nie siedzisz w gridzie.
        /// Profil po Id grida; gdy grida o tym Id nie ma (np. wklejony na nowo), co 10 s szuka po nazwie w zasięgu.
        /// </summary>
        public static Ctx CollectNear(double meters, Config cfg, out GridProfile profile)
        {
            profile = null;
            if (meters <= 0 || cfg?.Grids == null) return null;
            var me = MyAPIGateway.Session?.Player;
            if (me == null) return null;
            var pos = me.GetPosition();
            IMyCubeGrid best = null;
            double bestD = meters;
            bool rescan = (DateTime.UtcNow - nameScan).TotalSeconds > 10;
            List<VRage.ModAPI.IMyEntity> near = null;
            foreach (var p in cfg.Grids)
            {
                if (p?.Magazyn == null || !p.Magazyn.Enabled) continue;
                IMyCubeGrid g = null;
                if (p.GridId != 0 && MyAPIGateway.Entities.TryGetEntityById(p.GridId, out var e)) g = e as IMyCubeGrid;
                if (g == null && nameHits.TryGetValue(p.GridId, out var hid) && MyAPIGateway.Entities.TryGetEntityById(hid, out var he)) g = he as IMyCubeGrid;
                if (g == null && rescan && !string.IsNullOrEmpty(p.GridName))
                {
                    if (near == null)
                    {
                        var sphere = new BoundingSphereD(pos, meters);
                        near = MyAPIGateway.Entities.GetEntitiesInSphere(ref sphere);
                    }
                    g = near.OfType<IMyCubeGrid>().FirstOrDefault(x => string.Equals(x.CustomName, p.GridName, StringComparison.Ordinal));
                    if (g != null) nameHits[p.GridId] = g.EntityId;
                }
                if (g == null || g.Closed) continue;
                double dist = g.WorldAABB.Distance(pos);
                if (dist <= bestD) { bestD = dist; best = g; profile = p; }
            }
            if (rescan) nameScan = DateTime.UtcNow;
            return best == null ? null : ForGrid(best, null);
        }

        // ------------------------------------------------------------------ v38: dane z innego grida

        static readonly Dictionary<long, long> remoteHits = new Dictionary<long, long>();   // zapisane Id » znaleziony grid (po nazwie)
        static DateTime remoteScan;

        /// <summary>
        /// v38: grid wskazany w oknie (Id, a gdy go nie ma — po nazwie co 10 s wśród gridów znanych grze).
        /// Tylko bloki, do których masz dostęp (jak w terminalu): własne, frakcji albo udostępnione wszystkim.
        /// </summary>
        public static Ctx ForRemote(long id, string name, Config cfg)
        {
            IMyCubeGrid g = null;
            if (id != 0 && MyAPIGateway.Entities.TryGetEntityById(id, out var e)) g = e as IMyCubeGrid;
            if (g == null && remoteHits.TryGetValue(id, out var hid) && MyAPIGateway.Entities.TryGetEntityById(hid, out var he)) g = he as IMyCubeGrid;
            if (g == null && !string.IsNullOrEmpty(name) && (DateTime.UtcNow - remoteScan).TotalSeconds > 10)
            {
                remoteScan = DateTime.UtcNow;
                var all = new HashSet<VRage.ModAPI.IMyEntity>();
                MyAPIGateway.Entities.GetEntities(all, x => x is IMyCubeGrid cg && string.Equals(cg.CustomName, name, StringComparison.Ordinal));
                var me = MyAPIGateway.Session?.Player?.GetPosition() ?? Vector3D.Zero;
                g = all.OfType<IMyCubeGrid>().OrderBy(x => x.WorldAABB.Distance(me)).FirstOrDefault();
                if (g != null) remoteHits[id] = g.EntityId;
            }
            if (g == null || g.Closed) return null;
            var c = ForGrid(g, null);
            long who = MyAPIGateway.Session?.Player?.IdentityId ?? 0;
            if (who != 0)
            {
                c.Blocks.RemoveAll(b => b is Sandbox.ModAPI.IMyTerminalBlock tb && !SafeAccess(tb, who));
                c.BlockIds.Clear();
                foreach (var b in c.Blocks) c.BlockIds.Add(b.EntityId);
            }
            c.Remote = true;
            // kontroler grida (kokpit / zdalne sterowanie) do elementow „statek” i „ciag”; glowny kokpit pierwszy
            c.Controller = c.Blocks.OfType<Ing.IMyShipController>().OrderByDescending(x => x.IsMainCockpit).FirstOrDefault(x => ((MyCubeBlock)x).IsFunctional);
            c.Profile = cfg?.FindProfile(g.EntityId, g.CustomName ?? "");
            return c;
        }

        static bool SafeAccess(Sandbox.ModAPI.IMyTerminalBlock tb, long who)
        {
            try { return tb.HasPlayerAccess(who); } catch { return true; }
        }

        internal sealed class GridEntry
        {
            public long Id;
            public string Name;
            public double Dist;
            public int Blocks;
            public bool Static;
        }

        /// <summary>
        /// v38: gridy znane grze (w zasięgu synchronizacji serwera), z co najmniej jednym blokiem, do którego masz dostęp.
        /// Z każdej grupy mechanicznej (rotory, tłoki) tylko największy grid. Od najbliższego.
        /// </summary>
        public static List<GridEntry> FindGrids(double meters)
        {
            var res = new List<GridEntry>();
            var me = MyAPIGateway.Session?.Player;
            if (me == null) return res;
            var pos = me.GetPosition();
            long who = me.IdentityId;
            var all = new HashSet<VRage.ModAPI.IMyEntity>();
            MyAPIGateway.Entities.GetEntities(all, x => x is IMyCubeGrid);
            var seen = new HashSet<long>();
            foreach (var g in all.OfType<IMyCubeGrid>().OrderByDescending(x => ((MyCubeGrid)x).BlocksCount))
            {
                if (g.Closed || seen.Contains(g.EntityId)) continue;
                var group = new List<IMyCubeGrid>();
                try { MyAPIGateway.GridGroups.GetGroup(g, GridLinkTypeEnum.Mechanical, group); } catch { }
                foreach (var x in group) seen.Add(x.EntityId);
                seen.Add(g.EntityId);
                double d = g.WorldAABB.Distance(pos);
                if (meters > 0 && d > meters) continue;
                int access = 0;
                foreach (var b in ((MyCubeGrid)g).GetFatBlocks())
                    if (b is Sandbox.ModAPI.IMyTerminalBlock tb && SafeAccess(tb, who)) { access++; if (access > 0) break; }
                if (access == 0) continue;
                res.Add(new GridEntry { Id = g.EntityId, Name = g.CustomName ?? "?", Dist = d, Blocks = ((MyCubeGrid)g).BlocksCount, Static = g.IsStatic });
            }
            return res.OrderBy(x => x.Dist).ToList();
        }

        /// <summary>Blok do „wirtualnego terminala”, gdy nie siedzisz: kontener (albo inny blok terminala) tego grida.</summary>
        public long TerminalEntityId()
        {
            if (Controller != null) return ((MyCubeBlock)Controller).EntityId;
            var cargo = Blocks.FirstOrDefault(b => b is Ing.IMyCargoContainer && b.IsFunctional)
                     ?? Blocks.FirstOrDefault(b => b is Sandbox.ModAPI.IMyTerminalBlock && b.IsFunctional);
            return cargo?.EntityId ?? 0;
        }

        // ------------------------------------------------------------------ przedmioty

        static readonly Dictionary<MyDefinitionId, ItemCat> catCache = new Dictionary<MyDefinitionId, ItemCat>();

        /// <summary>Kategoria wg Id typu, a gdy to „inne” — wg definicji przedmiotu (np. amunicja z modów z innym TypeId).</summary>
        internal static ItemCat CatOf(MyDefinitionId id)
        {
            var c = CatOf(id.TypeId.ToString());
            if (c != ItemCat.Other) return c;
            if (catCache.TryGetValue(id, out var k)) return k;
            k = ItemCat.Other;
            // v33: ziarno i algi mają w grze typ PhysicalObject, a to składniki jedzenia
            if (id.TypeId.ToString() == "MyObjectBuilder_PhysicalObject" && (id.SubtypeName == "Grain" || id.SubtypeName == "Algae"))
                return catCache[id] = ItemCat.Consumable;
            try
            {
                var def = MyDefinitionManager.Static.GetPhysicalItemDefinition(id);
                if (def is MyAmmoMagazineDefinition) k = ItemCat.Ammo;
                else if (def is MyPhysicalItemDefinition p && p.Id.TypeId.ToString().IndexOf("Ammo", StringComparison.OrdinalIgnoreCase) >= 0) k = ItemCat.Ammo;
            }
            catch { }
            catCache[id] = k;
            return k;
        }

        internal static ItemCat CatOf(string typeId)
        {
            switch (typeId)
            {
                case "MyObjectBuilder_Ore": return ItemCat.Ore;
                case "MyObjectBuilder_Ingot": return ItemCat.Ingot;
                case "MyObjectBuilder_Component": return ItemCat.Component;
                case "MyObjectBuilder_AmmoMagazine": return ItemCat.Ammo;
                case "MyObjectBuilder_PhysicalGunObject": return ItemCat.Tool;
                case "MyObjectBuilder_OxygenContainerObject":
                case "MyObjectBuilder_GasContainerObject": return ItemCat.Bottle;
                case "MyObjectBuilder_ConsumableItem":
                case "MyObjectBuilder_SeedItem": return ItemCat.Consumable;
            }
            return ItemCat.Other;
        }

        static readonly Dictionary<MyDefinitionId, string> nameCache = new Dictionary<MyDefinitionId, string>();

        // v80: zbiór wszystkich przedmiotów znanych grze. Dla nieistniejącego id (np. z usuniętego modu)
        // GetPhysicalItemDefinition oddaje cudzą definicję (było: ShieldComponent jako „S-10 Pistol Magazine”).
        static HashSet<MyDefinitionId> knownItems;
        static int knownCount = -1;

        /// <summary>Czy gra zna ten przedmiot (definicja jest wczytana). Limity z !learn to istniejące przedmioty, więc przechodzą.</summary>
        internal static bool ItemExists(MyDefinitionId id)
        {
            try
            {
                if (MyDefinitionManager.Static == null) return true;   // definicje jeszcze nie wczytane — nie ukrywaj niczego
                var defs = MyDefinitionManager.Static.GetPhysicalItemDefinitions();
                int cnt = defs.Count;
                if (cnt == 0) return true;
                if (knownItems == null || cnt != knownCount)
                {
                    var set = new HashSet<MyDefinitionId>();
                    foreach (var d in defs) if (d != null) set.Add(d.Id);
                    knownItems = set;
                    knownCount = cnt;
                    nameCache.Clear();
                }
                return knownItems.Contains(id);
            }
            catch { return true; }
        }

        internal static bool ItemExists(string key) => !MyDefinitionId.TryParse(key, out var id) || ItemExists(id);

        internal static string ItemName(MyDefinitionId id)
        {
            if (!ItemExists(id)) return id.SubtypeName + L.T(" (usunięty mod)", " (removed mod)");
            if (nameCache.TryGetValue(id, out var n)) return n;
            try
            {
                var d = MyDefinitionManager.Static.GetPhysicalItemDefinition(id);
                n = d?.DisplayNameText;
            }
            catch { }
            if (string.IsNullOrEmpty(n)) n = id.SubtypeName;
            nameCache[id] = n;
            return n;
        }

        internal static Dictionary<string, ItemAmount> CountItems(IEnumerable<MyCubeBlock> blocks)
        {
            var res = new Dictionary<string, ItemAmount>();
            foreach (var b in blocks)
            {
                int n = b.InventoryCount;
                for (int i = 0; i < n; i++)
                {
                    var inv = b.GetInventory(i);
                    if (inv == null) continue;
                    foreach (var it in inv.GetItems())
                    {
                        var id = new MyDefinitionId(it.Content.TypeId, it.Content.SubtypeId);
                        var key = id.ToString();
                        if (!res.TryGetValue(key, out var a))
                        {
                            a = new ItemAmount { Key = key, Subtype = id.SubtypeName, Name = ItemName(id), Cat = CatOf(id.TypeId.ToString()) };
                            res[key] = a;
                        }
                        a.Amount += (double)(float)it.Amount;
                    }
                }
            }
            return res;
        }

        // ------------------------------------------------------------------ kontenery

        IMyGridTerminalSystem gts;
        IMyGridTerminalSystem Gts
        {
            get
            {
                if (gts == null) try { gts = MyAPIGateway.TerminalActionsHelper.GetTerminalSystemForGrid(Grid); } catch { }
                return gts;
            }
        }

        /// <summary>Kontenery: grupa o dokładnie tej nazwie albo kontenery z tym tekstem w nazwie (puste = wszystkie).</summary>
        public List<MyCubeBlock> Containers(string filter)
        {
            var list = new List<MyCubeBlock>();
            if (!string.IsNullOrWhiteSpace(filter))
            {
                try
                {
                    var grp = Gts?.GetBlockGroupWithName(filter.Trim());
                    if (grp != null)
                    {
                        var tb = new List<Sandbox.ModAPI.Ingame.IMyTerminalBlock>();
                        grp.GetBlocks(tb);
                        foreach (var t in tb)
                            if (t is MyCubeBlock mb && BlockIds.Contains(mb.EntityId) && mb.InventoryCount > 0) list.Add(mb);
                        if (list.Count > 0) return list;
                    }
                }
                catch { }
            }
            foreach (var b in Blocks)
            {
                if (!(b is Ing.IMyCargoContainer)) continue;
                if (!string.IsNullOrWhiteSpace(filter))
                {
                    var name = (b as Ing.IMyTerminalBlock)?.CustomName ?? "";
                    if (name.IndexOf(filter.Trim(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                }
                list.Add(b);
            }
            return list;
        }

        public static void Volume(List<MyCubeBlock> blocks, out double curL, out double maxL)
        {
            curL = 0; maxL = 0;
            foreach (var b in blocks)
            {
                var inv = b.GetInventory(0);
                if (inv == null) continue;
                curL += (double)(float)inv.CurrentVolume * 1000.0;
                maxL += (double)(float)inv.MaxVolume * 1000.0;
            }
        }

        // ------------------------------------------------------------------ zbiorniki

        public void Tanks(string gas, out double stored, out double capacity, out int count)
        {
            stored = 0; capacity = 0; count = 0;
            foreach (var b in Blocks)
            {
                if (!(b is Ing.IMyGasTank t)) continue;
                var def = b.BlockDefinition as MyGasTankDefinition;
                string g = def != null ? def.StoredGasId.SubtypeName : "";
                if (!string.Equals(g, gas, StringComparison.OrdinalIgnoreCase)) continue;
                count++;
                capacity += t.Capacity;
                stored += t.Capacity * t.FilledRatio;
            }
        }

        // ------------------------------------------------------------------ moc i wodór

        public class PowerInfo
        {
            public double ReactorCur, ReactorMax; public int Reactors;
            public double EngineCur, EngineMax; public int Engines;          // silniki wodorowe (generatory prądu)
            public double SolarCur, SolarMax; public int Solars;
            public double WindCur, WindMax; public int Winds;
            public double OtherCur, OtherMax; public int Others;
            public double BattOut, BattIn, BattMaxOut, BattMaxIn, BattStored, BattStoredMax; public int Batteries;
            public double ProdCur => ReactorCur + EngineCur + SolarCur + WindCur + OtherCur + BattOut;
            public double ProdMax => ReactorMax + EngineMax + SolarMax + WindMax + OtherMax + BattMaxOut;

            public double IonCur, IonMax; public int Ions;
            public double AtmoCur, AtmoMax; public int Atmos;
            public double ElecThrOtherCur, ElecThrOtherMax; public int ElecThrOthers;
            public double WeapCur, WeapMax; public int Weapons;               // v79: broń na prąd (WeaponCore + vanilla)
            public double OtherLoad;                                          // reszta odbiorników prądu

            public double UraniumKg, ReactorFuelRate;                         // kg, kg/s
            public double FuelBaseKg;                                         // v40: paliwo reaktorów w całej bazie (reaktory + ładownie)
            public MyDefinitionId FuelId; public bool HasFuel;

            public double GenH2Cur, GenH2Max; public int Generators;          // generatory O2/H2 (lód)
            public double ThrH2Cur, ThrH2Max; public int H2Thrusters;
            public double EngH2Cur, EngH2Max;                                 // silniki wodorowe (prąd) zużywają H2
        }

        PowerInfo power;
        public PowerInfo Power => power ?? (power = ComputePower());

        static string TypeName(MyCubeBlock b) => b.BlockDefinition?.Id.TypeId.ToString() ?? "";

        PowerInfo ComputePower()
        {
            var p = new PowerInfo();
            WcApi.Ensure();
            foreach (var b in Blocks)
            {
                if (!b.IsFunctional) continue;
                string type = TypeName(b);
                bool isEngine = type == "MyObjectBuilder_HydrogenEngine";

                // źródła prądu
                if (b is Ing.IMyBatteryBlock bat)
                {
                    p.Batteries++;
                    p.BattOut += bat.CurrentOutput;
                    p.BattIn += bat.CurrentInput;
                    p.BattStored += bat.CurrentStoredPower;
                    p.BattStoredMax += bat.MaxStoredPower;
                    var src = b.Components.Get<MyResourceSourceComponent>();
                    if (src != null && Has(src, Elec)) p.BattMaxOut += src.MaxOutputByType(Elec);
                    var bsink = b.Components.Get<MyResourceSinkComponent>();
                    if (bsink != null && bsink.AcceptedResources.Contains(Elec)) p.BattMaxIn += bsink.MaxRequiredInputByType(Elec);
                }
                else
                {
                    var src = b.Components.Get<MyResourceSourceComponent>();
                    if (src != null && Has(src, Elec))
                    {
                        double cur = src.CurrentOutputByType(Elec), max = src.MaxOutputByType(Elec);
                        if (b is Ing.IMyReactor)
                        {
                            p.Reactors++; p.ReactorCur += cur; p.ReactorMax += max;
                            ReactorFuel(b, cur, p);
                        }
                        else if (isEngine) { p.Engines++; p.EngineCur += cur; p.EngineMax += max; }
                        else if (type == "MyObjectBuilder_SolarPanel") { p.Solars++; p.SolarCur += cur; p.SolarMax += max; }
                        else if (type == "MyObjectBuilder_WindTurbine") { p.Winds++; p.WindCur += cur; p.WindMax += max; }
                        else { p.Others++; p.OtherCur += cur; p.OtherMax += max; }
                    }
                    if (src != null && b is Ing.IMyGasGenerator && Has(src, H2))
                    {
                        p.Generators++;
                        p.GenH2Cur += src.CurrentOutputByType(H2);
                        p.GenH2Max += src.MaxOutputByType(H2);
                    }
                }

                // odbiorcy
                var sink = b.Components.Get<MyResourceSinkComponent>();
                if (sink == null || b is Ing.IMyBatteryBlock) continue;
                // v79: broń osobno od reszty odbiorników; maks. z WeaponCore (MaxPower + IdlePower)
                if ((WcApi.IsWeapon(b) || b is Ing.IMyUserControllableGun) && sink.AcceptedResources.Contains(Elec))
                {
                    double cur = sink.CurrentInputByType(Elec);
                    double max = WcApi.MaxPower(b.BlockDefinition.Id);
                    if (max <= 0) max = sink.MaxRequiredInputByType(Elec);
                    p.Weapons++; p.WeapCur += cur; p.WeapMax += Math.Max(max, cur);
                    continue;
                }
                if (b is Ing.IMyThrust)
                {
                    var td = b.BlockDefinition as MyThrustDefinition;
                    if (sink.AcceptedResources.Contains(H2))
                    {
                        p.H2Thrusters++;
                        p.ThrH2Cur += sink.CurrentInputByType(H2);
                        p.ThrH2Max += sink.MaxRequiredInputByType(H2);
                    }
                    else if (sink.AcceptedResources.Contains(Elec))
                    {
                        double cur = sink.CurrentInputByType(Elec), max = sink.MaxRequiredInputByType(Elec);
                        string tt = td?.ThrusterType.String ?? "";
                        if (tt.IndexOf("Ion", StringComparison.OrdinalIgnoreCase) >= 0) { p.Ions++; p.IonCur += cur; p.IonMax += max; }
                        else if (tt.IndexOf("Atmo", StringComparison.OrdinalIgnoreCase) >= 0) { p.Atmos++; p.AtmoCur += cur; p.AtmoMax += max; }
                        else { p.ElecThrOthers++; p.ElecThrOtherCur += cur; p.ElecThrOtherMax += max; }
                    }
                    continue;
                }
                if (isEngine && sink.AcceptedResources.Contains(H2))
                {
                    p.EngH2Cur += sink.CurrentInputByType(H2);
                    p.EngH2Max += sink.MaxRequiredInputByType(H2);
                }
                if (sink.AcceptedResources.Contains(Elec))
                    p.OtherLoad += sink.CurrentInputByType(Elec);
            }
            // v40: paliwo w całej bazie — skrypt i tak dorzuca je do reaktorów
            if (p.HasFuel)
                foreach (var b in Blocks)
                    for (int i = 0; i < b.InventoryCount; i++)
                        try { var inv = b.GetInventory(i); if (inv != null) p.FuelBaseKg += (double)(float)inv.GetItemAmount(p.FuelId); } catch { }
            return p;
        }

        static bool Has(MyResourceSourceComponent src, MyDefinitionId id)
        {
            foreach (var t in src.ResourceTypes) if (t == id) return true;
            return false;
        }

        static void ReactorFuel(MyCubeBlock b, double curMw, PowerInfo p)
        {
            try
            {
                var def = b.BlockDefinition as MyReactorDefinition;
                if (def?.FuelInfos == null || def.FuelInfos.Length == 0) return;
                var fi = def.FuelInfos[0];
                var inv = b.GetInventory(0);
                if (inv != null) p.UraniumKg += (double)(float)inv.GetItemAmount(fi.FuelId);
                if (!p.HasFuel) { p.FuelId = fi.FuelId; p.HasFuel = true; }
                if (def.MaxPowerOutput > 0) p.ReactorFuelRate += curMw / def.MaxPowerOutput * fi.ConsumptionPerSecond_Items;
            }
            catch { }
        }

        // ------------------------------------------------------------------ ciąg

        public class ThrustInfo
        {
            public readonly double[] Max = new double[6];   // przód, tył, góra, dół, lewo, prawo (siła, która pcha statek w tę stronę)
            public double Current, MaxTotal;
            public double Mass, Gravity;
            public int Count;
        }

        public static string[] DirNames => L.En ? new[] { "Forward", "Backward", "Up", "Down", "Left", "Right" } : new[] { "Przód", "Tył", "Góra", "Dół", "Lewo", "Prawo" };

        ThrustInfo thrust;
        public ThrustInfo Thrust => thrust ?? (thrust = ComputeThrust());

        ThrustInfo ComputeThrust()
        {
            var t = new ThrustInfo();
            if (Controller == null) return t;   // v38: grid bez kokpitu
            var m = Controller.WorldMatrix;
            var axes = new[] { m.Forward, m.Backward, m.Up, m.Down, m.Left, m.Right };
            foreach (var b in Blocks)
            {
                if (!(b is Ing.IMyThrust th) || !b.IsFunctional) continue;
                t.Count++;
                Vector3D dir = b.WorldMatrix.Backward;   // siła działa przeciwnie do dyszy
                int best = 0; double bestDot = -2;
                for (int i = 0; i < 6; i++)
                {
                    double d = Vector3D.Dot(dir, axes[i]);
                    if (d > bestDot) { bestDot = d; best = i; }
                }
                double max = th.MaxEffectiveThrust;
                t.Max[best] += max;
                t.MaxTotal += max;
                t.Current += th.CurrentThrust;
            }
            try { t.Mass = Controller.CalculateShipMass().PhysicalMass; } catch { }
            try { t.Gravity = Controller.GetNaturalGravity().Length(); } catch { }
            return t;
        }

        // ------------------------------------------------------------------ rafinerie

        public class RefineryInfo
        {
            public int Count, Working, Large, Small;
            public double MaxSeconds;
            /// <summary>Ruda » ile sekund zajmie przerobienie tylko tej rudy (najdłużej w jednej rafinerii, bez czekania w kolejce).</summary>
            public readonly Dictionary<string, double> OreSeconds = new Dictionary<string, double>();
            /// <summary>Ruda » najwcześniejsze miejsce w kolejce którejś rafinerii (0 = przerabiana teraz) i suma miejsc (remis).</summary>
            public readonly Dictionary<string, int> OreFirstPos = new Dictionary<string, int>();
            public readonly Dictionary<string, int> OrePosSum = new Dictionary<string, int>();
            public readonly Dictionary<string, double> Ores = new Dictionary<string, double>();
        }

        RefineryInfo refinery;
        public RefineryInfo Refinery => refinery ?? (refinery = ComputeRefinery());

        static readonly Dictionary<string, MyBlueprintDefinitionBase> bpCache = new Dictionary<string, MyBlueprintDefinitionBase>();

        static MyBlueprintDefinitionBase FindBlueprint(MyRefineryDefinition def, MyDefinitionId ore)
        {
            string key = def.Id + "|" + ore;
            if (bpCache.TryGetValue(key, out var bp)) return bp;
            bp = null;
            try
            {
                foreach (var cls in def.BlueprintClasses)
                {
                    foreach (var x in cls)
                        if (x.Prerequisites != null && x.Prerequisites.Length == 1 && x.Prerequisites[0].Id == ore) { bp = x; break; }
                    if (bp != null) break;
                }
            }
            catch { }
            bpCache[key] = bp;
            return bp;
        }

        RefineryInfo ComputeRefinery()
        {
            var r = new RefineryInfo();
            float mult = 1f;
            try { mult = MySession.Static.RefinerySpeedMultiplier; } catch { }
            foreach (var b in Blocks)
            {
                if (!(b is Ing.IMyRefinery ref_) || !b.IsFunctional) continue;
                var def = b.BlockDefinition as MyRefineryDefinition;
                if (def == null) continue;
                r.Count++;
                if (b.CubeGrid.GridSize > 1f) r.Large++; else r.Small++;
                if (ref_.IsWorking && ref_.IsProducing) r.Working++;
                bool enabled = !(b is Ing.IMyFunctionalBlock fe) || fe.Enabled;

                float prod = 0f;
                try { if (b.UpgradeValues.TryGetValue("Productivity", out var pv)) prod = pv; } catch { }
                double speed = (def.RefineSpeed + prod) * mult;   // jak MyRefinery.ProcessQueueItems
                var inv = b.GetInventory(0);
                if (inv == null) continue;
                double secs = 0;
                var own = new Dictionary<string, double>();   // czas samej rudy w tej rafinerii
                int pos = 0;
                foreach (var it in inv.GetItems())
                {
                    var id = new MyDefinitionId(it.Content.TypeId, it.Content.SubtypeId);
                    if (id.TypeId.ToString() != "MyObjectBuilder_Ore") continue;
                    if (enabled && !own.ContainsKey(id.SubtypeName))
                    {
                        if (!r.OreFirstPos.TryGetValue(id.SubtypeName, out var fp) || pos < fp) r.OreFirstPos[id.SubtypeName] = pos;
                        r.OrePosSum.TryGetValue(id.SubtypeName, out var ps);
                        r.OrePosSum[id.SubtypeName] = ps + pos;
                        pos++;
                    }
                    double amount = (double)(float)it.Amount;
                    r.Ores.TryGetValue(id.SubtypeName, out var have);
                    r.Ores[id.SubtypeName] = have + amount;
                    if (!own.ContainsKey(id.SubtypeName)) own[id.SubtypeName] = 0;
                    var bp = FindBlueprint(def, id);
                    if (bp == null || speed <= 0) continue;
                    double per = (double)(float)bp.Prerequisites[0].Amount;
                    if (per <= 0) continue;
                    double t = amount / per * bp.BaseProductionTimeInSeconds / speed;
                    secs += t;
                    own.TryGetValue(id.SubtypeName, out var o);
                    own[id.SubtypeName] = o + t;
                }
                if (enabled)
                    foreach (var kv in own)
                    {
                        if (kv.Value <= 0) continue;
                        r.OreSeconds.TryGetValue(kv.Key, out var done);
                        if (kv.Value > done) r.OreSeconds[kv.Key] = kv.Value;
                    }
                if (b is Ing.IMyFunctionalBlock fb && !fb.Enabled) continue;
                if (secs > r.MaxSeconds) r.MaxSeconds = secs;
            }
            return r;
        }

        // ------------------------------------------------------------------ kalkulator rafinerii

        public class RefineryCalcOre
        {
            public string Ore;                       // podtyp rudy
            public double OrePerRun;                 // kg rudy na jedno przejście receptury
            public double SecondsPerRun;             // czas receptury (bez prędkości bloku)
            public List<KeyValuePair<string, double>> Results = new List<KeyValuePair<string, double>>();   // sztabka » ilość na przejście
        }

        public class RefineryCalcGroup
        {
            public string Name, DefId;
            public int Count;
            public double SumSpeed, SumYield, SumSpeedYield;
            /// <summary>Średnia prędkość jednej rafinerii: (RefineSpeed + Productivity) × mnożnik świata.</summary>
            public double Speed => Count > 0 ? SumSpeed / Count : 0;
            /// <summary>Średni uzysk jednej rafinerii: MaterialEfficiency × Effectiveness.</summary>
            public double Yield => Count > 0 ? SumYield / Count : 0;
            /// <summary>Uzysk wszystkich razem (ruda dzielona wg prędkości, żeby skończyły równo).</summary>
            public double AllYield => SumSpeed > 0 ? SumSpeedYield / SumSpeed : Yield;
            public List<RefineryCalcOre> Ores = new List<RefineryCalcOre>();
            /// <summary>v87: bonus serwera wliczony w liczby wyżej (1 = brak); źródło: 0 brak, 1 zmierzony przez skrypt PB, 2 wpisany ręcznie.</summary>
            public double BonusSpeed = 1, BonusYield = 1;
            public int BonusSrc;
            public string Subtype = "";
        }

        // v87: zmierzona przez skrypt PB prędkość i uzysk rafinerii (linie BON|typ|x|uzysk|s) — typ rafinerii -> [x, uzysk]
        static string bonCd;
        static Dictionary<string, double[]> bonCache = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, double[]> Measured(Ing.IMyProgrammableBlock pb)
        {
            if (pb == null) return null;
            string cd = pb.CustomData ?? "";
            if (ReferenceEquals(cd, bonCd) || cd == bonCd) return bonCache;
            bonCd = cd;
            var d = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            var ic = CultureInfo.InvariantCulture;
            int mk = cd.IndexOf("[DaneHud-Stats]");
            if (mk >= 0)
                foreach (var line in cd.Substring(mk).Split('\n'))
                {
                    if (!line.StartsWith("BON|")) continue;
                    var p = line.Trim().Split('|');
                    if (p.Length < 5) continue;
                    if (double.TryParse(p[2], NumberStyles.Float, ic, out var x) && double.TryParse(p[3], NumberStyles.Float, ic, out var y)
                        && double.TryParse(p[4], NumberStyles.Float, ic, out var s) && s >= 60)
                        d[p[1]] = new[] { x, y };
                }
            bonCache = d;
            return d;
        }

        /// <summary>v87: bonus serwera dla grup kalkulatora — zmierzony (skrypt PB), a gdy go brak, wpisany ręcznie w Logistyce.</summary>
        void ApplyBonus(List<RefineryCalcGroup> groups)
        {
            Dictionary<string, double[]> meas = null;
            try { meas = Measured(Magazyn.RefineryScript(this)); } catch { }
            var m = Plugin.Cfg;   // v87: ręczny bonus wspólny dla wszystkich baz
            foreach (var g in groups)
            {
                if (g.Count == 0) continue;
                double bs = 1, by = 1; int src = 0;
                if (meas != null && meas.TryGetValue(g.Subtype, out var v))
                {
                    double s = g.Speed > 0 ? v[0] / g.Speed : 0, y = g.Yield > 0 && v[1] > 0 ? v[1] / g.Yield : 0;
                    if (s > 0.5 && s < 5) { bs = s; src = 1; }
                    if (y >= 1 && y < 5) { by = y; src = 1; }   // < 1 = montażownie podebrały sztabki prosto z wyjść rafinerii, pomiar nieważny
                }
                if (src == 0 && m != null && (m.BonusSpeedPct != 0 || m.BonusYieldPct != 0))
                {
                    bs = Math.Max(0.1, 1 + m.BonusSpeedPct / 100.0); by = Math.Max(0.1, 1 + m.BonusYieldPct / 100.0); src = 2;
                }
                if (src == 0) continue;
                g.BonusSpeed = bs; g.BonusYield = by; g.BonusSrc = src;
                g.SumSpeed *= bs; g.SumYield *= by; g.SumSpeedYield *= bs * by;
            }
        }

        static readonly Dictionary<string, List<RefineryCalcOre>> calcCache = new Dictionary<string, List<RefineryCalcOre>>();

        /// <summary>Receptury rafinerii (ruda » sztabki), w kolejności z definicji, każda ruda raz.</summary>
        public static List<RefineryCalcOre> CalcOres(MyRefineryDefinition def)
        {
            string key = def.Id.ToString();
            if (calcCache.TryGetValue(key, out var list)) return list;
            list = new List<RefineryCalcOre>();
            var seen = new HashSet<string>();
            try
            {
                foreach (var cls in def.BlueprintClasses)
                    foreach (var bp in cls)
                    {
                        if (bp?.Prerequisites == null || bp.Prerequisites.Length != 1 || bp.Results == null || bp.Results.Length == 0) continue;
                        var pre = bp.Prerequisites[0];
                        if (pre.Id.TypeId.ToString() != "MyObjectBuilder_Ore" || !seen.Add(pre.Id.SubtypeName)) continue;
                        var o = new RefineryCalcOre { Ore = pre.Id.SubtypeName, OrePerRun = (double)(float)pre.Amount, SecondsPerRun = bp.BaseProductionTimeInSeconds };
                        foreach (var r in bp.Results) o.Results.Add(new KeyValuePair<string, double>(r.Id.SubtypeName, (double)(float)r.Amount));
                        if (o.OrePerRun > 0) list.Add(o);
                    }
            }
            catch { }
            calcCache[key] = list;
            return list;
        }

        /// <summary>Wszystkie rudy, które przerabia jakakolwiek rafineria w grze (też z modów), w kolejności receptur.</summary>
        public static List<string> AllRefineryOres()
        {
            var list = new List<string>();
            try
            {
                foreach (var def in MyDefinitionManager.Static.GetAllDefinitions())
                    if (def is MyRefineryDefinition rd && rd.Public)
                        foreach (var o in CalcOres(rd))
                            if (!list.Contains(o.Ore)) list.Add(o.Ore);
            }
            catch { }
            return list;
        }

        static string RefName(MyRefineryDefinition def)
        {
            string name = "";
            try { name = def.DisplayNameText ?? ""; } catch { }
            return string.IsNullOrEmpty(name) ? def.Id.SubtypeName : name;
        }

        /// <summary>Rodzaje rafinerii (Id definicji » nazwa): na tym gridzie, a gdy brak grida — wszystkie w grze.</summary>
        public static List<KeyValuePair<string, string>> RefineryKinds()
        {
            var list = new List<KeyValuePair<string, string>>();
            var seen = new HashSet<string>();
            try
            {
                var c = Collect();
                if (c != null)
                    foreach (var b in c.Blocks)
                        if (b is Ing.IMyRefinery && b.BlockDefinition is MyRefineryDefinition rd && seen.Add(rd.Id.ToString()))
                            list.Add(new KeyValuePair<string, string>(rd.Id.ToString(), RefName(rd)));
                if (list.Count == 0)
                    foreach (var def in MyDefinitionManager.Static.GetAllDefinitions())
                        if (def is MyRefineryDefinition rd && rd.Public && seen.Add(rd.Id.ToString()))
                            list.Add(new KeyValuePair<string, string>(rd.Id.ToString(), RefName(rd)));
            }
            catch { }
            return list;
        }

        /// <summary>Rafinerie grida pogrupowane wg rodzaju (moduły uśrednione; jak liczy MyRefinery: prędkość i uzysk).</summary>
        public List<RefineryCalcGroup> RefineryCalc(string filter, ICollection<string> hiddenKinds)
        {
            var groups = new Dictionary<string, RefineryCalcGroup>();
            var order = new List<RefineryCalcGroup>();
            float mult = 1f;
            try { mult = MySession.Static.RefinerySpeedMultiplier; } catch { }
            var src = string.IsNullOrWhiteSpace(filter) || filter.Trim() == "*" ? (IEnumerable<MyCubeBlock>)Blocks : Match(filter);
            foreach (var b in src)
            {
                if (!(b is Ing.IMyRefinery) || !b.IsFunctional) continue;
                var def = b.BlockDefinition as MyRefineryDefinition;
                if (def == null) continue;
                string key = def.Id.ToString();
                if (hiddenKinds != null && hiddenKinds.Contains(key)) continue;
                float prod = 0f, eff = 1f;
                try
                {
                    if (b.UpgradeValues.TryGetValue("Productivity", out var pv)) prod = pv;
                    if (b.UpgradeValues.TryGetValue("Effectiveness", out var ev)) eff = ev;
                }
                catch { }
                double speed = (def.RefineSpeed + prod) * mult;     // MyRefinery.ProcessQueueItems
                double yield = def.MaterialEfficiency * eff;        // MyRefinery.ChangeRequirementsToResults
                if (!groups.TryGetValue(key, out var g))
                {
                    g = new RefineryCalcGroup { Name = RefName(def), DefId = key, Ores = CalcOres(def), Subtype = def.Id.SubtypeName ?? "" };
                    groups[key] = g;
                    order.Add(g);
                }
                g.Count++;
                g.SumSpeed += speed;
                g.SumYield += yield;
                g.SumSpeedYield += speed * yield;
            }
            ApplyBonus(order);
            return order;
        }

        // ------------------------------------------------------------------ LCD

        public List<Ing.IMyTextPanel> Panels(string keyword)
        {
            var list = new List<Ing.IMyTextPanel>();
            if (string.IsNullOrEmpty(keyword)) return list;
            foreach (var b in Blocks)
                if (b is Ing.IMyTextPanel tp && (tp.CustomName ?? "").Contains(keyword)) list.Add(tp);
            // jak u Isy: kolejność wg numeru po słowie kluczowym ("Autocrafting 1", "Autocrafting 2")
            var rx = new Regex("(" + Regex.Escape(keyword) + @" *)(\d*)");
            return list.OrderBy(p => { var g = rx.Match(p.CustomName ?? "").Groups[2].Value; return g.Length == 0 ? 0 : int.Parse(g); })
                       .ThenBy(p => p.CustomName).ToList();
        }

        static readonly Regex AutoLine = new Regex(@"^\s*(-?)(\S+)\s+(\d+(?:[.,]\d+)?)\s*([=<>])\s*(\d+(?:[.,]\d+)?)(.*)$");

        Dictionary<string, List<AutoEntry>> autoCache = new Dictionary<string, List<AutoEntry>>();

        /// <summary>Wpisy autocraftingu Isy z LCD z danym słowem w nazwie (null = brak takiego LCD).</summary>
        public List<AutoEntry> Autocrafting(string keyword)
        {
            if (autoCache.TryGetValue(keyword ?? "", out var cached)) return cached;
            List<AutoEntry> res = null;
            var panels = Panels(keyword);
            if (panels.Count > 0)
            {
                res = new List<AutoEntry>();
                var seen = new HashSet<string>();
                foreach (var p in panels)
                {
                    string text;
                    try { text = p.GetText() ?? ""; } catch { continue; }
                    foreach (var raw in text.Split('\n'))
                    {
                        var m = AutoLine.Match(raw.TrimEnd('\r'));
                        if (!m.Success || m.Groups[1].Value == "-") continue;
                        string name = m.Groups[2].Value;
                        if (!seen.Add(name)) continue;
                        res.Add(new AutoEntry
                        {
                            Name = name,
                            Current = ParseNum(m.Groups[3].Value),
                            Op = m.Groups[4].Value,
                            Wanted = ParseNum(m.Groups[5].Value),
                            Extra = m.Groups[6].Value.Trim(),
                        });
                    }
                }
            }
            autoCache[keyword ?? ""] = res;
            return res;
        }

        static double ParseNum(string s)
        {
            double.TryParse(s.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v);
            return v;
        }

        static readonly Dictionary<string, string> gameNameCache = new Dictionary<string, string>();

        /// <summary>Nazwa z gry dla nazwy używanej przez Isy (subtype), np. SteelPlate → Steel Plate.</summary>
        internal static string GameName(string subtype)
        {
            if (gameNameCache.TryGetValue(subtype, out var n)) return n;
            n = subtype;
            try
            {
                MyPhysicalItemDefinition best = null;
                foreach (var d in MyDefinitionManager.Static.GetPhysicalItemDefinitions())
                {
                    if (d.Id.SubtypeName != subtype) continue;
                    if (best == null || d.Id.TypeId.ToString() == "MyObjectBuilder_Component") best = d;
                }
                if (best != null && !string.IsNullOrEmpty(best.DisplayNameText)) n = best.DisplayNameText;
            }
            catch { }
            gameNameCache[subtype] = n;
            return n;
        }
    }
}
