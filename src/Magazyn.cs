using System;
using Sandbox.Game.World;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Definitions;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using Ing = Sandbox.ModAPI.Ingame;
using IngInv = VRage.Game.ModAPI.Ingame;

namespace DaneHud
{
    /// <summary>
    /// Magazyn: części skryptu Isy (sortowanie, równy podział rudy, lód, uran, autocrafting) wykonywane przez plugin.
    /// Działa tylko, gdy siedzisz w gridzie z włączonym magazynem. Przenosi przedmioty tak jak gracz w terminalu
    /// (MyInventory.TransferByUser » żądanie do serwera), kolejkuje montażownie przez AddQueueItem (też żądanie do serwera).
    /// </summary>
    internal class Magazyn
    {
        public static readonly Magazyn I = new Magazyn();

        public string State = "";
        public string Warning = "";
        public int Moved, Queued;
        public readonly List<string> Recent = new List<string>();
        public readonly HashSet<string> Unreachable = new HashSet<string>();   // bloki bez połączenia konwejerem z magazynem
        public readonly Dictionary<string, double> QueuedNow = new Dictionary<string, double>();   // klucz przedmiotu » w kolejce

        int cycle;
        int budget;
        readonly Dictionary<string, DateTime> cooldown = new Dictionary<string, DateTime>();
        readonly Dictionary<string, DateTime> queueCooldown = new Dictionary<string, DateTime>();
        // v32.1: plugin nie wyłącza konwejerów. Tu bloki, którym w tej sesji już je włączył (naprawa po v32 i starszych)
        readonly HashSet<long> conveyorChecked = new HashSet<long>();

        static string T(string pl, string en) => L.T(pl, en);

        void Note(string s)
        {
            Recent.Insert(0, DateTime.Now.ToString("HH:mm:ss ") + s);
            if (Recent.Count > 12) Recent.RemoveAt(Recent.Count - 1);
        }

        // ------------------------------------------------------------------ wywoływane z Plugin.Refresh (co ~0,5 s)

        MagazynCfg cfgNow;

        public void Run(Ctx c, MagazynCfg m)
        {
            cfgNow = m;
            cycle++;
            budget = Math.Max(1, m.MovesPerSecond / 2);
            Warning = "";
            if (IsyRunning(c))
            {
                State = T("wstrzymany", "paused");
                Warning = T("Działa PB Isy — wyłącz go, inaczej będą się kłócić.", "Isy's PB is running — turn it off or they will fight.");
                return;
            }
            State = T("działa", "running");
            var script = RefineryScript(c);
            var w = new World(c, m, script != null && !m.PluginIngots);
            ScriptName = script != null ? Ctx.NameOf((MyCubeBlock)script) : "";
            if (script != null)
            {
                // skrypt wyłącza konwejery bazy; gdy zniknie, plugin włączy je z powrotem (zadokowane statki: dalej raz na sesję)
                foreach (var b in w.Refineries.Concat(w.Reactors))
                    if (!w.DockedGrids.Contains(b.CubeGrid.EntityId)) conveyorChecked.Remove(b.EntityId);
                // rafinerie obsługuje skrypt PB 24/7 — plugin tylko podaje mu ustawienia
                if (cycle % 20 == 7) WriteScriptConfig(script, m, Speeds(w.Refineries), Recipes(w.Refineries));
                if (script is Sandbox.ModAPI.IMyProgrammableBlock spb && scriptChecked.Add(spb.EntityId))   // v48: każdy PB (każda baza) sprawdzany raz
                {
                    try
                    {
                        if ((spb.ProgramData ?? "").Replace("\r", "") != ScriptText().Replace("\r", ""))
                        {
                            spb.ProgramData = ScriptText();
                            Note(T("skrypt PB zaktualizowany: ", "PB script updated: ") + ScriptName);
                        }
                    }
                    catch (Exception e) { Plugin.LogOnce("script update", e); }
                }
            }
            else if (m.Refineries) Refineries(w, m);
            if (m.Ice && cycle % 6 == 1) Ice(w, m);
            if (m.Uranium && cycle % 6 == 3) Uranium(w, m, script != null);
            if (m.AmmoWeapons && cycle % 6 == 5) Ammo(w, m);
            if (cycle % 10 == 9) FillLevel(w, m);
            if (m.Specials && cycle % 4 == 2) Specials(w, m);
            if (m.Sort) Sort(w);
            if (cycle % 6 == 4) Learn(w, m);
            if (m.Autocraft && cycle % 10 == 5) Autocraft(c, w, m);
            if (cycle % 120 == 0) { Prune(cooldown); Prune(queueCooldown); }
            if (cycle % 240 == 0) Unreachable.Clear();
        }

        /// <summary>
        /// v39: baza poboczna połączona (konektor) z gridem głównym — zwraca nazwę głównego, inaczej null.
        /// Szuka po Id; po nazwie tylko wtedy, gdy grida o zapisanym Id już nie ma (wklejony na nowo).
        /// </summary>
        internal static string ConnectedMain(Ctx c, MagazynCfg m)
        {
            if (c?.Grid == null || m == null || (m.MainGridId == 0 && string.IsNullOrEmpty(m.MainGridName))) return null;
            var own = new HashSet<long>(c.Grids.Select(g => g.EntityId));
            if (own.Contains(m.MainGridId)) return null;      // to jest grid główny
            var logical = new List<VRage.Game.ModAPI.IMyCubeGrid>();
            try { Sandbox.ModAPI.MyAPIGateway.GridGroups.GetGroup(c.Grid, VRage.Game.ModAPI.GridLinkTypeEnum.Logical, logical); } catch { return null; }
            foreach (var g in logical)
                if (!own.Contains(g.EntityId) && g.EntityId == m.MainGridId) return g.CustomName ?? m.MainGridName;
            if (string.IsNullOrEmpty(m.MainGridName) || (m.MainGridId != 0 && MyEntities.TryGetEntityById(m.MainGridId, out _))) return null;
            foreach (var g in logical)
                if (!own.Contains(g.EntityId) && string.Equals(g.CustomName, m.MainGridName, StringComparison.OrdinalIgnoreCase))
                {
                    m.MainGridId = g.EntityId;
                    try { Plugin.Cfg?.Save(); } catch { }
                    return g.CustomName;
                }
            return null;
        }

        /// <summary>v39: Logistyka tej bazy czeka, bo jest połączona z główną (tam działa Logistyka).</summary>
        public void Pause(string mainName)
        {
            Release();
            State = T("wstrzymana", "paused");
            Warning = T("Połączona z bazą główną „" + mainName + "” — tam działa Logistyka.", "Connected to the main base \"" + mainName + "\" — Logistics runs there.");
        }

        /// <summary>Wstałeś z fotela albo wyłączyłeś magazyn. Nie ma czego przywracać: plugin nie zostawia zmienionych ustawień bloków.</summary>
        public void Release()
        {
            State = "";
        }

        /// <summary>
        /// v32.1: do v32 plugin wyłączał pobieranie z konwejera na czas pracy, a po wyjściu ze świata serwer nie dostawał
        /// prośby o włączenie i blok zostawał odcięty. Teraz nic nie wyłącza, a taki blok raz na sesję włącza z powrotem.
        /// </summary>
        void RestoreConveyor(MyCubeBlock b)
        {
            if (!conveyorChecked.Add(b.EntityId)) return;
            try
            {
                if (b is Ing.IMyRefinery rf && !rf.UseConveyorSystem) rf.UseConveyorSystem = true;
                else if (b is Ing.IMyReactor re && !re.UseConveyorSystem) re.UseConveyorSystem = true;
            }
            catch (Exception e) { Plugin.LogOnce("conveyor", e); }
        }

        // ------------------------------------------------------------------ skrypt PB rafinerii (24/7 na serwerze)

        internal const string ScriptTag = "[DaneHud-Rafinerie]";
        public string ScriptName = "";
        readonly HashSet<long> scriptChecked = new HashSet<long>();
        public string PrimaryOre = "";

        /// <summary>Działający PB z naszym skryptem rafinerii (znacznik w CustomData).</summary>
        /// <summary>Czy gracz ma dostęp do bloku (jak w terminalu). Bloki bez terminala — tak.</summary>
        internal static bool Access(MyCubeBlock b)
        {
            long me = Sandbox.ModAPI.MyAPIGateway.Session?.Player?.IdentityId ?? 0;
            try { return me == 0 || !(b is Sandbox.ModAPI.IMyTerminalBlock tb) || tb.HasPlayerAccess(me); } catch { return true; }
        }

        internal static Ing.IMyProgrammableBlock RefineryScript(Ctx c)
        {
            if (c == null) return null;
            foreach (var b in c.Blocks)
                if (Access(b) && b is Ing.IMyProgrammableBlock pb && b.IsFunctional && pb.Enabled && (pb.CustomData ?? "").Contains(ScriptTag)) return pb;
            return null;
        }

        /// <summary>v42: prędkość rafinerii bez mnożnika świata: RefineSpeed + Productivity z modułów (jak MyRefinery).</summary>
        internal static double RefSpeed(MyCubeBlock b)
        {
            var def = b.BlockDefinition as MyRefineryDefinition;
            double prod = 0;
            try { if (b.UpgradeValues.TryGetValue("Productivity", out var pv)) prod = pv; } catch { }
            return Math.Max(0.01, (def != null ? def.RefineSpeed : 1.0) + prod);
        }

        /// <summary>v42: bazowe prędkości typów rafinerii dla skryptu PB (PB nie zna definicji): "Subtyp:2.275;Subtyp2:11.375".</summary>
        static string Speeds(IEnumerable<MyCubeBlock> refs)
        {
            var d = new Dictionary<string, double>();
            foreach (var b in refs)
                if (b.BlockDefinition is MyRefineryDefinition def) d[def.Id.SubtypeName ?? ""] = def.RefineSpeed;
            return string.Join(";", d.Select(kv => kv.Key + ":" + kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        /// <summary>v45: stan grida edytowanego w ustawieniach: ten, w którym siedzisz, albo inny, z którym masz połączenie (po Id, potem po nazwie).</summary>
        internal static Ctx GridCtx(GridProfile g)
        {
            if (g == null) return null;
            if (Plugin.ActiveProfile == g) { try { var cc = Ctx.Collect(); if (cc != null) cc.Profile = g; return cc; } catch { return null; } }   // v65: z profilem (limity autocraftingu)
            try
            {
                VRage.Game.ModAPI.IMyCubeGrid grid = null;
                if (g.GridId != 0 && Sandbox.ModAPI.MyAPIGateway.Entities.TryGetEntityById(g.GridId, out var e)) grid = e as VRage.Game.ModAPI.IMyCubeGrid;
                if (grid == null && !string.IsNullOrEmpty(g.GridName))
                {
                    var all = new HashSet<VRage.ModAPI.IMyEntity>();
                    Sandbox.ModAPI.MyAPIGateway.Entities.GetEntities(all, x => x is VRage.Game.ModAPI.IMyCubeGrid gg && string.Equals(gg.CustomName, g.GridName, StringComparison.Ordinal));
                    grid = all.OfType<VRage.Game.ModAPI.IMyCubeGrid>().OrderByDescending(x => ((MyCubeGrid)x).BlocksCount).FirstOrDefault(Ctx.CanUse);
                    if (grid != null) g.GridId = grid.EntityId;
                }
                if (grid == null || grid.Closed || !Ctx.CanUse(grid)) return null;   // v33.2: bez połączenia nie widać danych i serwer nie przyjmie zmian
                var c = Ctx.ForGrid(grid, null);
                c.KeepAccessible();
                c.Remote = true;
                c.Profile = g;
                return c;
            }
            catch (Exception e) { Plugin.LogOnce("gridctx", e); return null; }
        }

        /// <summary>v45: po zmianie ustawień grida na odległość — skrypt PB rafinerii tego grida dostaje je od razu.</summary>
        internal static bool PushScriptConfig(Ctx c, MagazynCfg m)
        {
            var pb = RefineryScript(c);
            if (pb == null || m == null) return false;
            var rl = c.Blocks.Where(b => b is Ing.IMyRefinery && Access(b)).ToList();
            WriteScriptConfig(pb, m, Speeds(rl), Recipes(rl));
            return true;
        }

        internal static string ScriptConfig(MagazynCfg m, string speeds = "", string recipes = "") =>
            ScriptTag + "\npriority=" + (m.OrePriority ?? "") + "\nores=" + (m.OreKw ?? "") + "\ningots=" + (m.IngotKw ?? "") +
            "\nskip=" + (m.LockedKw ?? "") +
            "\nspecial=" + (m.Specials ? (m.SpecialKw ?? "") : "") +
            "\nuranium=" + (m.Uranium ? "true" : "false") +
            "\nularge=" + m.UraniumLarge.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            "\nusmall=" + m.UraniumSmall.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            "\nrefill=" + Math.Max(5, Math.Min(95, m.RefillPct)) + "\ntempo=" + Math.Max(1, Math.Min(10, m.ScriptTempo)) +   // v87
            "\nspeeds=" + (speeds ?? "") +
            "\nrecipes=" + (recipes ?? "") +
            "\ntargets=" + ScriptTargets(m) + "\njobid=" + m.OreJobId + "\n";

        /// <summary>v87: przepisy rafinerii dla pomiaru bonusu w skrypcie PB: "Ruda:s na kg:sztabki na kg:Sztabka;...".</summary>
        static string Recipes(IEnumerable<MyCubeBlock> refs)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parts = new List<string>();
            try
            {
                foreach (var def in refs.Select(b => b.BlockDefinition as MyRefineryDefinition).Where(d => d != null).Distinct())
                    foreach (var o in Ctx.CalcOres(def))
                    {
                        if (o.OrePerRun <= 0 || o.SecondsPerRun <= 0 || o.Results.Count == 0 || !seen.Add(o.Ore)) continue;
                        string ing = IngotOf(o.Ore);
                        var res = o.Results.Where(r => string.Equals(r.Key, ing, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(o.Results.OrderByDescending(r => r.Value).First()).First();
                        parts.Add(o.Ore + ":" + (o.SecondsPerRun / o.OrePerRun).ToString("R", ic) + ":" + (res.Value / o.OrePerRun).ToString("R", ic) + ":" + res.Key);
                    }
            }
            catch (Exception e) { Plugin.LogOnce("recipes", e); }
            return string.Join(";", parts);
        }

        // ------------------------------------------------------------------ v62: cele sztabek dla rud z kolejki

        /// <summary>"Gold=1000000, Platinum=300000" -> ruda (subtyp) -> kg sztabek w bazie.</summary>
        internal static Dictionary<string, double> ParseTargets(string s)
        {
            var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (s ?? "").Split(','))
            {
                int e = part.IndexOf('=');
                if (e <= 0) continue;
                if (double.TryParse(part.Substring(e + 1).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0)
                    d[part.Substring(0, e).Trim()] = v;
            }
            return d;
        }

        internal static string TargetsText(IEnumerable<KeyValuePair<string, double>> d) =>
            string.Join(", ", d.Where(kv => kv.Value > 0).Select(kv => kv.Key + "=" + kv.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)));

        /// <summary>Dla skryptu PB, w kolejności kolejki: "ruda:kg;ruda:kg"</summary>
        static string ScriptTargets(MagazynCfg m)
        {
            var t = ParseTargets(m.OreTargets);
            var ing = IngotModes(m);
            return string.Join(";", (m.OrePriority ?? "").Split(',').Select(z => z.Trim()).Where(z => t.ContainsKey(z))
                .Select(z => z + ":" + t[z].ToString("0", System.Globalization.CultureInfo.InvariantCulture) + (ing.Contains(z) ? ":" + IngotOf(z) : "")));
        }

        /// <summary>v62: rudy, dla których ilość to cel sztabek w bazie.</summary>
        internal static HashSet<string> IngotModes(MagazynCfg m) =>
            new HashSet<string>((m.OreTargetIngots ?? "").Split(',').Select(z => z.Trim()).Where(z => z.Length > 0), StringComparer.OrdinalIgnoreCase);

        /// <summary>Postęp zleceń ze skryptu PB (linie JOB|ruda|cel|przetopiono|aktywne): ruda -> [cel, przetopiono, aktywne].</summary>
        internal static Dictionary<string, double[]> JobsFrom(Ing.IMyProgrammableBlock pb)
        {
            var d = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            if (pb == null) return d;
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var line in StatsText(pb).Split('\n'))
            {
                if (!line.StartsWith("JOB|")) continue;
                var p = line.Trim().Split('|');
                if (p.Length < 5) continue;
                double.TryParse(p[2], System.Globalization.NumberStyles.Float, ic, out var lim);
                double.TryParse(p[3], System.Globalization.NumberStyles.Float, ic, out var done);
                d[p[1]] = new[] { lim, done, p[4] == "1" ? 1.0 : 0.0, p.Length > 5 && p[5] == "i" ? 1.0 : 0.0 };
            }
            return d;
        }

        static readonly Dictionary<string, string> ingotOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Jaka sztabka powstaje z rudy (przepis rafinerii; przy kilku wynikach — największy). Złom -> Iron.</summary>
        internal static string IngotOf(string ore)
        {
            if (string.IsNullOrEmpty(ore)) return "";
            if (ingotOf.TryGetValue(ore, out var r)) return r;
            string best = ore; double bestAmt = -1;
            try
            {
                foreach (var bp in MyDefinitionManager.Static.GetBlueprintDefinitions())
                {
                    if (bp?.Prerequisites == null || bp.Prerequisites.Length != 1 || bp.Results == null) continue;
                    var pre = bp.Prerequisites[0].Id;
                    if (pre.TypeId.ToString() != "MyObjectBuilder_Ore" || !string.Equals(pre.SubtypeName, ore, StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var res in bp.Results)
                    {
                        double a = (double)(float)res.Amount;
                        if (res.Id.TypeId.ToString() == "MyObjectBuilder_Ingot" && a > bestAmt) { bestAmt = a; best = res.Id.SubtypeName; }
                    }
                }
            }
            catch { }
            ingotOf[ore] = best;
            return best;
        }

        static void WriteScriptConfig(Ing.IMyProgrammableBlock pb, MagazynCfg m, string speeds, string recipes = "")
        {
            string cfg = ScriptConfig(m, speeds, recipes);
            // v60: za ustawieniami skrypt pisze statystyki ([DaneHud-Stats]) — porównujemy i podmieniamy tylko ustawienia
            var cur = (pb.CustomData ?? "").Replace("\r", "");
            int mk = cur.IndexOf("\n[DaneHud-Stats]");
            string head = mk >= 0 ? cur.Substring(0, mk + 1) : cur, tail = mk >= 0 ? cur.Substring(mk + 1) : "";
            if (head == cfg) return;
            try { pb.CustomData = cfg + tail; } catch { }
        }

        internal static string ScriptText() => RafinerieScript.Text;

        /// <summary>v60: tekst statystyk skryptu bazy — z CustomData (sekcja [DaneHud-Stats]), a gdy jej nie ma — z ekranu PB.</summary>
        internal static string StatsText(Ing.IMyProgrammableBlock pb)
        {
            var cd = pb.CustomData ?? "";
            int mk = cd.IndexOf("[DaneHud-Stats]");
            if (mk >= 0) return cd.Substring(mk);
            try
            {
                var sp = pb as Ing.IMyTextSurfaceProvider;
                if (sp != null && sp.SurfaceCount > 0) return sp.GetSurface(sp.SurfaceCount > 1 ? 1 : 0).GetText() ?? "";
            }
            catch { }
            return "";
        }

        /// <summary>
        /// Wgrywa skrypt rafinerii do PB: najpierw PB, który już go ma, potem PB z „Rafinerie”/„Refiner” w nazwie,
        /// potem pusty PB. Nigdy nie nadpisuje innego skryptu (np. Isy).
        /// </summary>
        internal static string InstallScript(Ctx c, MagazynCfg m)
        {
            if (c == null) return T("Brak połączenia antenowego — usiądź w tym gridzie albo podejdź do niego.", "No antenna link — sit in this grid or walk up to it.");
            var pbs = c.Blocks.Where(Access).OfType<Sandbox.ModAPI.IMyProgrammableBlock>().Where(p => ((MyCubeBlock)p).IsFunctional).ToList();
            var pb = pbs.FirstOrDefault(p => (p.CustomData ?? "").Contains(ScriptTag))
                  ?? pbs.FirstOrDefault(p => (p.CustomName ?? "").IndexOf("Rafinerie", StringComparison.OrdinalIgnoreCase) >= 0
                                          || (p.CustomName ?? "").IndexOf("Refiner", StringComparison.OrdinalIgnoreCase) >= 0)
                  ?? pbs.FirstOrDefault(p => string.IsNullOrWhiteSpace(p.ProgramData));
            if (pb == null) return T("Brak wolnego PB. Postaw PB albo nazwij go „PB Rafinerie”.", "No free PB. Build one or name it \"PB Refineries\".");
            string text = ScriptText();
            if (string.IsNullOrEmpty(text)) return T("Błąd: brak skryptu w pluginie.", "Error: script missing in plugin.");
            try
            {
                pb.CustomData = ScriptConfig(m);
                pb.ProgramData = text;
                pb.Enabled = true;
                return T("Skrypt wgrany do: ", "Script installed in: ") + pb.CustomName;
            }
            catch (Exception e) { Plugin.Log("install script: " + e); return T("Nie udało się: ", "Failed: ") + e.Message; }
        }

        static void Prune(Dictionary<string, DateTime> d)
        {
            var now = DateTime.UtcNow;
            foreach (var k in d.Where(kv => kv.Value < now).Select(kv => kv.Key).ToList()) d.Remove(k);
        }

        static bool IsyRunning(Ctx c)
        {
            foreach (var b in c.Blocks)
                if (b is Ing.IMyProgrammableBlock pb && pb.Enabled && b.IsWorking)
                {
                    var n = pb.CustomName ?? "";
                    if ((pb.CustomData ?? "").Contains(ScriptTag)) continue;   // nasz skrypt rafinerii to nie Isy
                    if (n.IndexOf("Isy", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("IIM", StringComparison.Ordinal) >= 0) return true;
                }
            return false;
        }

        // ------------------------------------------------------------------ obraz grida

        class Inv
        {
            public MyCubeBlock Block;
            public MyInventory I;
            public string Name;
            public bool Output;            // wyjście rafinerii/montażowni — przenosić dopiero większe ilości
            public Func<MyDefinitionId, bool> Keep;   // przedmioty, które mają zostać w bloku (paliwo, lód, ruda w rafinerii)
            public double Fill => (double)I.MaxVolume > 0 ? (double)I.CurrentVolume / (double)I.MaxVolume : 1;
        }

        // ------------------------------------------------------------------ kontenery specjalne (format Isy)

        internal const string SpecialHeader = "Special Container modes:";

        class Rule
        {
            public MyDefinitionId Id;
            public double Amount;
            public char Mode;       // N = trzymaj tyle i oddawaj nadmiar, M = minimum, L = tylko oddawaj nadmiar, A = wszystko
        }

        class Special
        {
            public readonly Inv Inv;
            public readonly int Priority;
            public readonly List<Rule> Rules = new List<Rule>();
            public readonly bool HasHeader;

            static readonly System.Text.RegularExpressions.Regex PrioRx =
                new System.Text.RegularExpressions.Regex(@"\[p(\d+|max|min)\]", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            public Special(Inv inv)
            {
                Inv = inv;
                var pm = PrioRx.Match(inv.Name);
                string p = pm.Success ? pm.Groups[1].Value.ToLowerInvariant() : "";
                Priority = p == "max" ? int.MinValue : p == "min" ? int.MaxValue : int.TryParse(p, out var n) ? n : 1000000;
                string cd = (inv.Block as Ing.IMyTerminalBlock)?.CustomData ?? "";
                HasHeader = cd.Contains(SpecialHeader);
                bool body = !HasHeader;       // bez nagłówka Isy: czytamy wszystkie linie przedmiot=ilość
                foreach (var raw in cd.Replace("\r", "").Split('\n'))
                {
                    var line = raw.Trim();
                    if (!body) { if (line.Contains(SpecialHeader)) body = true; continue; }
                    if (line.Length == 0 || line.StartsWith("-")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim();
                    if (!key.StartsWith("MyObjectBuilder_")) key = "MyObjectBuilder_" + key;
                    if (!MyDefinitionId.TryParse(key, out var id)) continue;
                    var r = new Rule { Id = id, Mode = 'N' };
                    if (val.Equals("All", StringComparison.OrdinalIgnoreCase)) r.Mode = 'A';
                    else
                    {
                        char last = val.Length > 0 ? char.ToUpperInvariant(val[val.Length - 1]) : ' ';
                        if (last == 'M' || last == 'L') { r.Mode = last; val = val.Substring(0, val.Length - 1); }
                        if (!double.TryParse(val.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r.Amount)) continue;
                        if (r.Amount <= 0) continue;
                    }
                    Rules.Add(r);
                }
            }

            public Rule RuleFor(MyDefinitionId id) => Rules.FirstOrDefault(r => r.Id == id);
        }

        static List<MyDefinitionId> specialItems;

        /// <summary>Wszystkie przedmioty do listy kontenera specjalnego (kolejność jak u Isy: komponenty, rudy, sztabki, amunicja, butle, narzędzia).</summary>
        static List<MyDefinitionId> SpecialItems()
        {
            if (specialItems != null) return specialItems;
            var list = new List<MyDefinitionId>();
            var cats = new[] { ItemCat.Component, ItemCat.Ore, ItemCat.Ingot, ItemCat.Ammo, ItemCat.Bottle, ItemCat.Tool, ItemCat.Consumable };
            try
            {
                var defs = MyDefinitionManager.Static.GetPhysicalItemDefinitions().Where(x => x != null && x.Public).ToList();
                foreach (var cat in cats)
                    foreach (var x in defs.Where(x => Ctx.CatOf(x.Id) == cat).OrderBy(x => x.Id.SubtypeName, StringComparer.OrdinalIgnoreCase))
                        if (!list.Contains(x.Id)) list.Add(x.Id);
            }
            catch { }
            return specialItems = list;
        }

        static string Short(MyDefinitionId id) => id.TypeId.ToString().Replace("MyObjectBuilder_", "") + "/" + id.SubtypeName;

        /// <summary>
        /// CustomData kontenera specjalnego jak u Isy (ù): tekst przed nagłówkiem zostaje, potem nagłówek, opis trybów
        /// i KAŻDY przedmiot z jego wartością (nowe = 0, wpisane przez gracza zostają). Też przedmioty leżące w kontenerze.
        /// </summary>
        static string SpecialData(string existing, IEnumerable<MyDefinitionId> extra)
        {
            var lines = (existing ?? "").Replace("\r", "").Replace("\n\n\n", "\n\n").Split('\n').ToList();
            var before = new List<string>();
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var after = new List<string>();
            int head = -1;
            bool inList = false, ended = false;
            for (int k = 0; k < lines.Count; k++)
            {
                string ln = lines[k];
                if (head == -1)
                {
                    if (ln.Contains(SpecialHeader)) { head = k; continue; }
                    before.Add(ln); continue;
                }
                if (ln.StartsWith("- ")) continue;
                var p = ln.Split('=');
                if (!inList && p.Length != 2) continue;
                if (inList && p.Length != 2) ended = true;
                if (ended) { after.Add(ln); continue; }
                inList = true;
                values[p[0].Trim()] = p[1].Trim();
            }
            if (head == -1)
            {
                // bez nagłówka: linie przedmiot=ilość też traktujemy jak listę
                var keep = new List<string>();
                foreach (var ln in before)
                {
                    var p = ln.Split('=');
                    if (p.Length == 2 && p[0].Contains("/")) values[p[0].Trim()] = p[1].Trim(); else keep.Add(ln);
                }
                before = keep;
            }
            while (before.Count > 0 && before[before.Count - 1].Trim().Length == 0) before.RemoveAt(before.Count - 1);
            while (before.Count > 0 && before[0].Trim().Length == 0) before.RemoveAt(0);

            var outl = new List<string>(before);
            if (before.Count > 0) outl.Add("");
            outl.Add("@" + SpecialHeader);
            outl.Add("");
            outl.Add("- item=100   keep exactly 100: bring in what is missing, send the rest back to storage");
            outl.Add("- item=100M  keep at least 100: bring in what is missing, leave any surplus here");
            outl.Add("- item=100L  allow up to 100: never bring anything in, send the surplus back to storage");
            outl.Add("- item=All   bring in everything available, as long as there is room");
            outl.Add("");
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in SpecialItems().Concat(extra))
            {
                string key = Short(id);
                if (!done.Add(key)) continue;
                outl.Add(key + "=" + (values.TryGetValue(key, out var v) ? v : "0"));
            }
            foreach (var kv in values)
                if (done.Add(kv.Key)) outl.Add(kv.Key + "=" + kv.Value);   // wpisy spoza listy (np. przedmiot z wyłączonego modu)
            if (after.Count > 0) outl.AddRange(after);
            return string.Join("\n", outl);
        }

        /// <summary>v32.2: sam inny opis trybów (linie "- ") to nie powód do zapisu - inaczej dwa programy nadpisywałyby się w kółko.</summary>
        static string WithoutHelp(string cd) =>
            string.Join("\n", cd.Replace("\r", "").Split('\n').Where(l => !l.StartsWith("- ")));

        void Specials(World w, MagazynCfg m)
        {
            // v86: najpierw lista w CustomData wszystkich kontenerów (bez limitu przeniesień), dopiero potem przenoszenie
            foreach (var sp in w.Specials)
            {
                var tb = sp.Inv.Block as Sandbox.ModAPI.IMyTerminalBlock;
                if (tb != null && (cycle % 40 == 2 || !sp.HasHeader))
                {
                    // jak u Isy: CustomData zawsze z pełną listą przedmiotów (nowe przedmioty dopisywane z =0)
                    try
                    {
                        var inside = sp.Inv.I.GetItems().Select(x => new MyDefinitionId(x.Content.TypeId, x.Content.SubtypeId)).ToList();
                        string cd = tb.CustomData ?? "";
                        string nd = SpecialData(cd, inside);
                        if (WithoutHelp(nd) != WithoutHelp(cd))
                        {
                            tb.CustomData = nd;
                            if (!sp.HasHeader) Note(T("lista w CustomData: ", "CustomData list: ") + sp.Inv.Name);
                        }
                    }
                    catch (Exception e) { Plugin.LogOnce("special data", e); }
                }
            }

            for (int si = 0; si < w.Specials.Count; si++)
            {
                if (budget <= 0) return;
                var sp = w.Specials[si];
                if (!sp.HasHeader) continue;   // lista dopiero wpisana — reguły od następnego obiegu

                // 1) wyrzuć to, czego ma nie być albo jest za dużo
                // (reaktor z włączonym konwejerem: tylko dokładamy — nadmiar paliwa zaraz wciągnąłby z powrotem)
                bool selfPull = sp.Inv.Block is Ing.IMyReactor sr && sr.UseConveyorSystem;
                foreach (var item in selfPull ? new List<MyPhysicalInventoryItem>() : sp.Inv.I.GetItems().ToList())
                {
                    if (budget <= 0) return;
                    var id = new MyDefinitionId(item.Content.TypeId, item.Content.SubtypeId);
                    var r = sp.RuleFor(id);
                    double have = (double)sp.Inv.I.GetItemAmount(id);
                    double excess = r == null ? have : (r.Mode == 'N' || r.Mode == 'L') ? have - r.Amount : 0;
                    if (excess <= (IsFractional(id) ? 0.01 : 0.5)) continue;
                    var dst = (w.Targets(Ctx.CatOf(id)) ?? w.Cargo).FirstOrDefault(x => x.Fill < 0.99);
                    if (dst != null) Move(sp.Inv.I, item, dst.I, excess, T("nadmiar ze specjalnego", "special excess"));
                }

                // 2) dołóż brakujące
                foreach (var r in sp.Rules)
                {
                    if (budget <= 0) return;
                    if (r.Mode == 'L') continue;
                    double have = (double)sp.Inv.I.GetItemAmount(r.Id);
                    double need = r.Mode == 'A' ? 1e12 : r.Amount - have;
                    if (need <= (IsFractional(r.Id) ? 0.01 : 0.5)) continue;
                    var cat = Ctx.CatOf(r.Id);
                    var from = new List<Inv>();
                    var typed = w.Targets(cat);
                    if (typed != null) from.AddRange(typed);
                    from.AddRange(w.Cargo.Where(x => !from.Contains(x)));
                    from.AddRange(w.Sources.Where(x => x.Output && !from.Contains(x)));
                    if (m.SpecialSteal) from.AddRange(w.Specials.Skip(si + 1).Where(o => o.Priority > sp.Priority).Select(o => o.Inv));
                    Fill(from, sp.Inv.I, r.Id, need, T("specjalny", "special"));
                }
            }
        }

        class World
        {
            public readonly Dictionary<ItemCat, List<Inv>> Typed = new Dictionary<ItemCat, List<Inv>>();
            public readonly List<Inv> Cargo = new List<Inv>();           // wszystkie kontenery (bez zablokowanych)
            public readonly List<Inv> Sources = new List<Inv>();         // skąd sortować
            public readonly List<MyCubeBlock> Refineries = new List<MyCubeBlock>();
            public readonly List<MyCubeBlock> Generators = new List<MyCubeBlock>();
            public readonly List<MyCubeBlock> Tanks = new List<MyCubeBlock>();          // zbiorniki O2/H2 (napełnianie butli)
            public readonly HashSet<long> DockedGrids = new HashSet<long>();
            public readonly List<MyCubeBlock> Reactors = new List<MyCubeBlock>();
            public readonly List<MyCubeBlock> Weapons = new List<MyCubeBlock>();        // broń bazy i zadokowanych statków (amunicja)
            public readonly List<MyCubeBlock> Assemblers = new List<MyCubeBlock>();
            public readonly List<MyCubeBlock> AllAssemblers = new List<MyCubeBlock>();
            public readonly List<Special> Specials = new List<Special>();
            public readonly List<MyCubeBlock> ConnectedBlocks = new List<MyCubeBlock>();   // v86: bloki podłączonych gridów (zapas do autocraftingu)
            readonly string[] locked;
            readonly Dictionary<ItemCat, string> kw;

            public World(Ctx c, MagazynCfg m, bool scriptRefs = false)
            {
                locked = (m.LockedKw ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                kw = new Dictionary<ItemCat, string>
                {
                    { ItemCat.Ore, m.OreKw }, { ItemCat.Ingot, m.IngotKw }, { ItemCat.Component, m.ComponentKw },
                    { ItemCat.Tool, m.ToolKw }, { ItemCat.Ammo, m.AmmoKw }, { ItemCat.Bottle, m.BottleKw },
                    { ItemCat.Consumable, m.FoodKw },   // v33: jedzenie, nasiona, apteczki
                };
                foreach (var k in kw.Keys) Typed[k] = new List<Inv>();

                var docked = m.Docked ? DockedBlocks(c, m) : new List<MyCubeBlock>();
                foreach (var d in docked) DockedGrids.Add(d.CubeGrid.EntityId);
                foreach (var b in docked.OrderBy(Ctx.NameOf, StringComparer.OrdinalIgnoreCase))
                {
                    // statek zadokowany do bazy (jak u Isy): wszystko z jego ładowni, konektorów, wierteł i kokpitów
                    // idzie do kontenerów bazy; reaktory i generatory oddają tylko to, czego nie zużyją
                    if (b.InventoryCount == 0 || !b.IsFunctional) continue;
                    string name = Ctx.NameOf(b);
                    if (IsLocked(name)) continue;
                    var inv0 = b.GetInventory(0) as MyInventory;
                    if (inv0 == null) { continue; }
                    bool dOn = !(b is Ing.IMyFunctionalBlock dfb) || dfb.Enabled;
                    // v86: blok „Special” (dowolny) na podłączonym gridzie zbierany niżej; tu tylko wyjście produkcji do magazynu
                    if (IsSpecialName(b, inv0, name, m)) { SpecialOutputs(b, name); continue; }
                    if (IsWeapon(b, inv0)) { Weapons.Add(b); continue; }
                    // v86 (jak Isy — widzi wszystko podłączone): kontener ze słowem typu (Ores/Ingots/...) na podłączonym gridzie
                    // jest częścią magazynu — przyjmuje towar, liczy się do zapasu i %; bez słowa — jak dotąd rozładowywany
                    // v33.2: tylko przy włączonej opcji; domyślnie (jak do v32) zadokowany grid jest wyłącznie rozładowywany
                    if (m.DockedStorage) ConnectedBlocks.Add(b);
                    if (m.DockedStorage && b is Ing.IMyCargoContainer && kw.Any(kv => !string.IsNullOrEmpty(kv.Value) && name.IndexOf(kv.Value, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        var x = new Inv { Block = b, I = inv0, Name = name };
                        Cargo.Add(x);
                        foreach (var kv in kw)
                            if (!string.IsNullOrEmpty(kv.Value) && name.IndexOf(kv.Value, StringComparison.OrdinalIgnoreCase) >= 0) Typed[kv.Key].Add(x);
                        Sources.Add(x);
                    }
                    else if (m.DockedStorage && b is Ing.IMyGasTank)
                    {
                        // v86: zbiorniki podłączonych gridów — napełnianie butli, pełne butle wychodzą
                        Tanks.Add(b);
                        Sources.Add(new Inv { Block = b, I = inv0, Name = name, Keep = id => !IsBottle(id) });
                    }
                    else if (b is Ing.IMyAssembler)
                    {
                        if (m.DockedStorage) AddAssembler(b, inv0, name, dOn);   // v86: montażownie podłączonych gridów pracują w autocraftingu
                    }
                    else if (b is Ing.IMyCargoContainer || b is Ing.IMyShipConnector || b is Ing.IMyShipDrill || b is Ing.IMyShipGrinder || b is Ing.IMyCollector || b is Ing.IMyShipController)
                        Sources.Add(new Inv { Block = b, I = inv0, Name = name });
                    else if (b is Ing.IMyGasGenerator && MakesGas(b))
                    {
                        Sources.Add(new Inv { Block = b, I = inv0, Name = name, Keep = id => id == IceId });
                        if (dOn) Generators.Add(b);      // jak u Isy: lód także do generatorów statku
                    }
                    else if (b is Ing.IMyReactor)
                    {
                        var rd = b.BlockDefinition as MyReactorDefinition;
                        var f = rd?.FuelInfos != null && rd.FuelInfos.Length > 0 ? rd.FuelInfos[0].FuelId : default(MyDefinitionId);
                        Sources.Add(new Inv { Block = b, I = inv0, Name = name, Keep = id => id == f });
                        if (dOn) Reactors.Add(b);        // jak u Isy: uran także do reaktorów statku
                    }
                    else if (b is Ing.IMyRefinery && b.InventoryCount > 1 && b.GetInventory(1) is MyInventory dro)
                        Sources.Add(new Inv { Block = b, I = dro, Name = name, Output = true });   // v43: sztabki z wyjść rafinerii baz pobocznych (ich logistyka stoi, skrypt PB ma za mało miejsca/ruchów)
                    else if (b is Ing.IMyProductionBlock && !(b is Ing.IMyAssembler) && !(b is Ing.IMyRefinery) && b.InventoryCount > 1 && b.GetInventory(1) is MyInventory dpo)
                        Sources.Add(new Inv { Block = b, I = dpo, Name = name, Output = true });
                }

                foreach (var b in c.Blocks.OrderBy(Ctx.NameOf, StringComparer.OrdinalIgnoreCase))
                {
                    if (!Access(b)) continue;   // v30: jak terminal — bloki bez dostępu (wspólna baza, frakcja) pomijane
                    // v86: „Special” na DOWOLNYM bloku z inwentarzem (jak u Isy): reaktor, rafineria, montażownia, generator,
                    // broń, zbiornik, kokpit, konektor... — zawartość (inwentarz 0) wg CustomData, inne funkcje go nie ruszają
                    if (b.InventoryCount > 0 && b.IsFunctional && b.GetInventory(0) is MyInventory sInv)
                    {
                        string sName = Ctx.NameOf(b);
                        if (!IsLocked(sName) && IsSpecialName(b, sInv, sName, m))
                        {
                            Specials.Add(new Special(new Inv { Block = b, I = sInv, Name = sName }));
                            SpecialOutputs(b, sName);
                            continue;
                        }
                    }
                    if (b is Ing.IMyGasTank tank && b.IsFunctional && !IsLocked(Ctx.NameOf(b)) && b.InventoryCount > 0)
                    {
                        Tanks.Add(b);
                        // butle w zbiorniku: pełne wychodzą (sortowanie), niepełne czekają na napełnienie
                        if (b.GetInventory(0) is MyInventory ti) Sources.Add(new Inv { Block = b, I = ti, Name = Ctx.NameOf(b), Keep = id => !IsBottle(id) });
                        continue;
                    }
                    if (b.InventoryCount == 0 || !b.IsFunctional) continue;
                    string name = Ctx.NameOf(b);
                    if (IsLocked(name)) continue;
                    var inv0 = b.GetInventory(0) as MyInventory;
                    if (inv0 == null) continue;

                    if (IsWeapon(b, inv0)) { Weapons.Add(b); continue; }


                    if (b is Ing.IMyCargoContainer)
                    {
                        var x = new Inv { Block = b, I = inv0, Name = name };
                        Cargo.Add(x);
                        bool typed = false;
                        foreach (var kv in kw)
                            if (!string.IsNullOrEmpty(kv.Value) && name.IndexOf(kv.Value, StringComparison.OrdinalIgnoreCase) >= 0) { Typed[kv.Key].Add(x); typed = true; }
                        Sources.Add(x);   // też kontenery typowe — źle odłożone przedmioty wyjdą z nich
                        if (!typed) { }
                    }
                    else if (b is Ing.IMyShipConnector || b is Ing.IMyShipDrill || b is Ing.IMyShipGrinder || b is Ing.IMyCollector || b is Ing.IMyShipController)
                        Sources.Add(new Inv { Block = b, I = inv0, Name = name });

                    var fb = b as Ing.IMyFunctionalBlock;
                    bool on = fb == null || fb.Enabled;
                    if (b is Ing.IMyRefinery)
                    {
                        // v87: gdy rafinerie obsługuje skrypt PB, sztabki z wyjść zabiera tylko on (liczy je do pomiaru uzysku)
                        if (!scriptRefs && b.InventoryCount > 1 && b.GetInventory(1) is MyInventory o) Sources.Add(new Inv { Block = b, I = o, Name = name, Output = true });
                        // wejście: wynieś to, czego rafineria nie przerobi
                        var ri = inv0;
                        Sources.Add(new Inv { Block = b, I = inv0, Name = name, Keep = id => ri.CheckConstraint(id) });
                        if (on) Refineries.Add(b);
                    }
                    else if (b is Ing.IMyAssembler)
                        AddAssembler(b, inv0, name, on);
                    else if (b is Ing.IMyGasGenerator)
                    {
                        if (MakesGas(b))
                        {
                            // zostaje lód; butle: niepełne czekają na napełnienie, pełne wychodzą (patrz Sort)
                            Sources.Add(new Inv { Block = b, I = inv0, Name = name, Keep = id => id == IceId });
                            if (on) Generators.Add(b);
                        }
                    }
                    else if (b is Ing.IMyProductionBlock && b.InventoryCount > 1 && b.GetInventory(1) is MyInventory po)
                        Sources.Add(new Inv { Block = b, I = po, Name = name, Output = true });   // inne bloki produkcji (mody): wyjście do magazynu
                    else if (b is Ing.IMyReactor)
                    {
                        var rdef = b.BlockDefinition as MyReactorDefinition;
                        var fuel = rdef?.FuelInfos != null && rdef.FuelInfos.Length > 0 ? rdef.FuelInfos[0].FuelId : default(MyDefinitionId);
                        Sources.Add(new Inv { Block = b, I = inv0, Name = name, Keep = id => id == fuel });
                        if (on) Reactors.Add(b);
                    }
                }
                // v33.2: najpierw kontenery bazy, dopiero po nich kontenery podłączonych gridów
                if (m.DockedStorage && DockedGrids.Count > 0)
                    foreach (var l in Typed.Values.Concat(new[] { Cargo }))
                    {
                        var baseFirst = l.OrderBy(x => DockedGrids.Contains(x.Block.CubeGrid.EntityId)).ToList();
                        l.Clear();
                        l.AddRange(baseFirst);
                    }
                // v86: jak u Isy — kontenery specjalne też na gridach podłączonych konektorem (statki, inne stacje);
                // v33.2: tylko tych, które obejmują opcje Docked/DockedStations
                if (m.Specials && !string.IsNullOrEmpty(m.SpecialKw))
                {
                    var seen = new HashSet<long>(Specials.Select(s => s.Inv.Block.EntityId));
                    foreach (var b in docked.OrderBy(Ctx.NameOf, StringComparer.OrdinalIgnoreCase))
                    {
                        if (b.InventoryCount == 0 || !b.IsFunctional || seen.Contains(b.EntityId)) continue;
                        string name = Ctx.NameOf(b);
                        if (IsLocked(name)) continue;
                        var inv0 = b.GetInventory(0) as MyInventory;
                        if (inv0 == null || !IsSpecialName(b, inv0, name, m)) continue;
                        Specials.Add(new Special(new Inv { Block = b, I = inv0, Name = name }));
                    }
                }
                Specials.Sort((a, b2) => a.Priority.CompareTo(b2.Priority));
            }

            /// <summary>
            /// v86: blok ze słowem „Special” w nazwie. Ładownie/konektory/kokpity jak dawniej zawsze (nie są sortowane),
            /// pozostałe bloki (reaktory, produkcja, broń, zbiorniki...) tylko przy włączonych kontenerach specjalnych.
            /// </summary>
            static bool IsSpecialName(MyCubeBlock b, MyInventory inv0, string name, MagazynCfg m)
            {
                if (string.IsNullOrEmpty(m.SpecialKw) || name.IndexOf(m.SpecialKw, StringComparison.OrdinalIgnoreCase) < 0) return false;
                bool other = b is Ing.IMyProductionBlock || b is Ing.IMyReactor || b is Ing.IMyGasGenerator || b is Ing.IMyGasTank || IsWeapon(b, inv0);
                return m.Specials || !other;
            }

            void AddAssembler(MyCubeBlock b, MyInventory inv0, string name, bool on)
            {
                bool kit = b.BlockDefinition.Id.TypeId.ToString() == "MyObjectBuilder_SurvivalKit";
                var asm = (Ing.IMyAssembler)b;
                bool disasm = asm.Mode == Ing.MyAssemblerMode.Disassembly;
                // v37: przy rozbieraniu gra bierze komponenty z wyjścia, a sztabki odkłada na wejście — odwrotnie niż przy składaniu
                if (!disasm && b.InventoryCount > 1 && b.GetInventory(1) is MyInventory o) Sources.Add(new Inv { Block = b, I = o, Name = name, Output = true });
                if (disasm) Sources.Add(new Inv { Block = b, I = inv0, Name = name, Output = true, Keep = id => id.TypeId.ToString() != "MyObjectBuilder_Ingot" });
                // sprzątanie montażowni jak u Isy: bezczynna, pusta kolejka — sztabki wracają do magazynu
                else if (asm.IsQueueEmpty && !asm.IsProducing)
                    Sources.Add(new Inv { Block = b, I = inv0, Name = name });
                // v37: przy pracy na wejściu zostają tylko sztabki — komponenty i inne rzeczy zatykały sloty na sztabki
                else
                    Sources.Add(new Inv { Block = b, I = inv0, Name = name, Keep = id => id.TypeId.ToString() == "MyObjectBuilder_Ingot" });
                if (!kit) AllAssemblers.Add(b);
                bool learning = name.IndexOf("!learn", StringComparison.OrdinalIgnoreCase) >= 0;
                if (on && !kit && !learning) Assemblers.Add(b);
            }

            /// <summary>v86: blok produkcji ustawiony jako Special — jego wyjście (sztabki, komponenty) dalej idzie do magazynu.</summary>
            void SpecialOutputs(MyCubeBlock b, string name)
            {
                if (!(b is Ing.IMyProductionBlock) || b.InventoryCount < 2 || !(b.GetInventory(1) is MyInventory o)) return;
                if (b is Ing.IMyAssembler a && a.Mode == Ing.MyAssemblerMode.Disassembly) return;
                Sources.Add(new Inv { Block = b, I = o, Name = name, Output = true });
            }

            /// <summary>Sztabki w kontenerach (subtype → ilość).</summary>
            public Dictionary<string, double> IngotsIn()
            {
                var d = new Dictionary<string, double>();
                foreach (var x in Cargo)
                    foreach (var it in x.I.GetItems())
                        if (it.Content.TypeId.ToString() == "MyObjectBuilder_Ingot")
                        {
                            d.TryGetValue(it.Content.SubtypeName, out var v); d[it.Content.SubtypeName] = v + (double)it.Amount;
                        }
                return d;
            }

            /// <summary>
            /// Broń z własnym magazynkiem: wieżyczki i działa (IMyUserControllableGun) albo bloki broni z modów
            /// (np. WeaponCore jako sorter), których magazyn przyjmuje tylko amunicję. Narzędzia statku (wiertła, szlifierki) nie.
            /// </summary>
            public static bool IsWeapon(MyCubeBlock b, MyInventory inv)
            {
                if (b is Ing.IMyShipDrill || b is Ing.IMyShipGrinder || b is Ing.IMyShipWelder) return false;
                if (b is Ing.IMyUserControllableGun) return true;
                if (b is Ing.IMyCargoContainer || b is Ing.IMyProductionBlock || b is Ing.IMyShipConnector || b is Ing.IMyShipController
                    || b is Ing.IMyReactor || b is Ing.IMyGasGenerator || b is Ing.IMyGasTank) return false;
                try
                {
                    var con = inv?.Constraint;
                    if (con == null) return false;
                    int n = 0;
                    foreach (var i in con.ConstrainedIds) { if (Ctx.CatOf(i) != ItemCat.Ammo) return false; n++; }
                    return n > 0;
                }
                catch { return false; }
            }

            public bool IsLocked(string name)
            {
                foreach (var k in locked) if (name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                return false;
            }

            public bool IsTyped(Inv x, ItemCat cat) => Typed.TryGetValue(cat, out var l) && l.Contains(x);

            /// <summary>Gdzie odkładać daną kategorię: kontenery z jej słowem, a gdy ich nie ma — null (nie sortujemy).</summary>
            public List<Inv> Targets(ItemCat cat) => Typed.TryGetValue(cat, out var l) && l.Count > 0 ? l : null;

            /// <summary>Skąd brać rudę/lód/sztabki: kontenery typowe, a gdy ich nie ma — wszystkie kontenery.</summary>
            public List<Inv> Storage(ItemCat cat) => Targets(cat) ?? Cargo;

            /// <summary>
            /// Bloki gridów zadokowanych konektorem (grupa logiczna minus grupa mechaniczna bazy), jak GridTerminalSystem u Isy.
            /// Pomija: grid za konektorem z [No Sorting] / [No IIM] w nazwie (po dowolnej stronie), grid z tym słowem w nazwie,
            /// bloki, do których gracz nie ma dostępu.
            /// </summary>
            static List<MyCubeBlock> DockedBlocks(Ctx c, MagazynCfg m)
            {
                var res = new List<MyCubeBlock>();
                var logical = new List<VRage.Game.ModAPI.IMyCubeGrid>();
                try { Sandbox.ModAPI.MyAPIGateway.GridGroups.GetGroup(c.Grid, VRage.Game.ModAPI.GridLinkTypeEnum.Logical, logical); } catch { return res; }
                var main = new HashSet<long>(c.Grids.Select(g => g.EntityId));
                var others = logical.OfType<MyCubeGrid>().Where(g => !main.Contains(g.EntityId)).ToList();
                if (others.Count == 0) return res;
                Func<string, bool> excl = n => n != null && (n.IndexOf("[No Sorting]", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("[No IIM]", StringComparison.OrdinalIgnoreCase) >= 0);
                var skip = new HashSet<long>();
                foreach (var g in logical.OfType<MyCubeGrid>())
                {
                    if (!main.Contains(g.EntityId) && excl(g.DisplayName)) skip.Add(g.EntityId);
                    foreach (var con in g.GetFatBlocks().OfType<Sandbox.ModAPI.IMyShipConnector>())
                    {
                        if (con.Status != Ing.MyShipConnectorStatus.Connected || con.OtherConnector == null || !excl(con.CustomName)) continue;
                        // wyklucz stronę, która nie jest bazą
                        var other = main.Contains(con.CubeGrid.EntityId) ? con.OtherConnector.CubeGrid : con.CubeGrid;
                        if (main.Contains(other.EntityId)) continue;
                        var mech = new List<VRage.Game.ModAPI.IMyCubeGrid>();
                        try { Sandbox.ModAPI.MyAPIGateway.GridGroups.GetGroup(other, VRage.Game.ModAPI.GridLinkTypeEnum.Mechanical, mech); } catch { }
                        skip.Add(other.EntityId);
                        foreach (var x in mech) skip.Add(x.EntityId);
                    }
                }
                long me = Sandbox.ModAPI.MyAPIGateway.Session?.Player?.IdentityId ?? 0;
                foreach (var g in others)
                {
                    if (skip.Contains(g.EntityId)) continue;
                    if (!m.DockedStations && IsStation(g)) continue;   // v39: inna baza (stacja) — jej ładowni nie ruszamy
                    foreach (var b in g.GetFatBlocks())
                    {
                        if (b == null || b.Closed || !b.HasInventory) continue;
                        if (b is Sandbox.ModAPI.IMyTerminalBlock tb && me != 0 && !tb.HasPlayerAccess(me)) continue;
                        res.Add(b);
                    }
                }
                return res;
            }

            /// <summary>v39: grid (albo jego grupa mechaniczna) jest stacją.</summary>
            static bool IsStation(MyCubeGrid g)
            {
                if (g.IsStatic) return true;
                var mech = new List<VRage.Game.ModAPI.IMyCubeGrid>();
                try { Sandbox.ModAPI.MyAPIGateway.GridGroups.GetGroup(g, VRage.Game.ModAPI.GridLinkTypeEnum.Mechanical, mech); } catch { }
                return mech.Any(x => x.IsStatic);
            }

            internal static bool IsBottle(MyDefinitionId id)
            {
                string t = id.TypeId.ToString();
                return t == "MyObjectBuilder_OxygenContainerObject" || t == "MyObjectBuilder_GasContainerObject";
            }

            static bool MakesGas(MyCubeBlock b)
            {
                var src = b.Components.Get<MyResourceSourceComponent>();
                if (src == null) return false;
                foreach (var t in src.ResourceTypes)
                    if (t.SubtypeName == "Hydrogen" || t.SubtypeName == "Oxygen") return true;
                return false;
            }
        }

        // ------------------------------------------------------------------ przenoszenie

        static IngInv.MyItemType ItemType(MyDefinitionId id) => new IngInv.MyItemType(id.TypeId.ToString(), id.SubtypeName);

        /// <summary>Przenosi do `amount` sztuk przedmiotu; zwraca ile poszło (0 = nic).</summary>
        double Move(MyInventory src, MyPhysicalInventoryItem item, MyInventory dst, double amount, string why)
        {
            if (budget <= 0 || amount <= 0 || src == dst) return 0;
            var id = new MyDefinitionId(item.Content.TypeId, item.Content.SubtypeId);
            string key = src.Entity.EntityId + ":" + item.ItemId + ">" + dst.Entity.EntityId;
            if (cooldown.TryGetValue(key, out var until) && until > DateTime.UtcNow) return 0;
            try
            {
                if (!((IngInv.IMyInventory)src).CanTransferItemTo(dst, ItemType(id)))
                {
                    // gra (i serwer) nie pozwala przenosić między blokami bez połączenia konwejerem
                    Unreachable.Add(Ctx.NameOf((MyCubeBlock)src.Entity) + " » " + Ctx.NameOf((MyCubeBlock)dst.Entity));
                    cooldown[key] = DateTime.UtcNow.AddSeconds(30);
                    return 0;
                }
                double fits = (double)dst.ComputeAmountThatFits(id, 0f, 0f);
                double a = Math.Min(Math.Min(amount, (double)item.Amount), fits);
                if (!IsFractional(id)) a = Math.Floor(a);
                if (a < (IsFractional(id) ? 0.01 : 1)) return 0;
                MyInventory.TransferByUser(src, dst, item.ItemId, -1, (MyFixedPoint)a);
                budget--;
                Moved++;
                cooldown[key] = DateTime.UtcNow.AddSeconds(4);
                Note($"{Fmt.Amount(a)} {Ctx.ItemName(id)} » {Ctx.NameOf((MyCubeBlock)dst.Entity)} ({why})");
                return a;
            }
            catch (Exception e) { Plugin.LogOnce("move", e); return 0; }
        }

        static bool IsFractional(MyDefinitionId id)
        {
            string t = id.TypeId.ToString();
            return t == "MyObjectBuilder_Ore" || t == "MyObjectBuilder_Ingot";
        }

        // ------------------------------------------------------------------ sortowanie

        /// <summary>Poziom gazu w butli (0..1); -1 = to nie butla.</summary>
        static double GasLevel(MyPhysicalInventoryItem item) =>
            item.Content is Sandbox.Common.ObjectBuilders.Definitions.MyObjectBuilder_GasContainerObject g ? g.GasLevel : -1;

        /// <summary>
        /// Gdzie napełnić butlę (jak u Isy): najpierw zbiornik z tym samym gazem, który ma gaz i miejsce (włączamy mu
        /// „Auto-Refill Bottles”), potem generator O2/H2 z lodem (włączamy „Auto-Refill”). null = nie ma gdzie.
        /// </summary>
        MyCubeBlock BottleFiller(World w, MyDefinitionId bottle)
        {
            bool hydrogen = bottle.TypeId.ToString() == "MyObjectBuilder_GasContainerObject";
            foreach (var b in w.Tanks)
            {
                if (!(b is Ing.IMyGasTank t) || !t.Enabled) continue;
                bool h2 = (b.BlockDefinition.Id.SubtypeName ?? "").IndexOf("Hydrogen", StringComparison.OrdinalIgnoreCase) >= 0;
                if (h2 != hydrogen || t.FilledRatio <= 0.01) continue;
                var inv = b.GetInventory(0) as MyInventory;
                if (inv == null || (double)(inv.MaxVolume - inv.CurrentVolume) < 0.12) continue;
                if (b is Sandbox.ModAPI.IMyGasTank mt && !mt.AutoRefillBottles) try { mt.AutoRefillBottles = true; } catch { }
                return b;
            }
            foreach (var b in w.Generators)
            {
                var inv = b.GetInventory(0) as MyInventory;
                if (inv == null || (double)inv.GetItemAmount(IceId) <= 100) continue;
                if ((double)(inv.MaxVolume - inv.CurrentVolume) < 0.12) continue;
                if (b is Sandbox.ModAPI.IMyGasGenerator g && !g.AutoRefill) try { g.AutoRefill = true; } catch { }
                return b;
            }
            return null;
        }

        int sortPos;   // v44: od którego źródła zaczyna następny cykl (po kolei, żadne nie czeka w nieskończoność)

        void Sort(World w)
        {
            var fillers = new Dictionary<MyDefinitionId, MyCubeBlock>();
            // v44: kolejka okrężna — wcześniej każdy cykl zaczynał od pierwszego źródła, więc przy 60 rafineriach w bazach
            // pobocznych budżet kończył się na pierwszej bazie, a druga nie oddawała sztabek
            int n = w.Sources.Count;
            if (n == 0) return;
            int start = sortPos % n;
            for (int k = 0; k < n; k++)
            {
                var src = w.Sources[(start + k) % n];
                if (budget <= 0) { sortPos = (start + k) % n; return; }
                foreach (var item in src.I.GetItems().ToList())
                {
                    if (budget <= 0) { sortPos = (start + k) % n; return; }
                    var id = new MyDefinitionId(item.Content.TypeId, item.Content.SubtypeId);
                    var cat = Ctx.CatOf(id);

                    // butle (jak u Isy): niepełna do zbiornika / generatora, który ją napełni; pełna do kontenera Bottles
                    if (cat == ItemCat.Bottle && cfgNow?.FillBottles != false)
                    {
                        double lvl = GasLevel(item);
                        if (lvl >= 0 && lvl < 0.99)
                        {
                            if (!fillers.TryGetValue(id, out var filler)) fillers[id] = filler = BottleFiller(w, id);
                            if (filler != null)
                            {
                                if (src.Block == filler) continue;                      // napełnia się — czekamy
                                var fi = filler.GetInventory(0) as MyInventory;
                                if (fi != null) Move(src.I, item, fi, 1, T("napełnianie butli", "filling bottle"));
                                continue;
                            }
                            // nie ma gdzie napełnić: zostaw w zbiorniku/generatorze, z innych miejsc normalnie do kontenera
                            if (src.Block is Ing.IMyGasTank || src.Block is Ing.IMyGasGenerator) continue;
                        }
                    }
                    // v33: składniki na wejściu kuchni (FoodProcessor to montażownia) zostają — do Food idzie tylko to, co gotowe
                    if (cat == ItemCat.Consumable && src.Block is Ing.IMyProductionBlock && ReferenceEquals(src.I, src.Block.GetInventory(0))) continue;
                    var targets = w.Targets(cat);
                    // wyjście produkcji opróżniamy zawsze: bez kontenera danego typu — do zwykłych kontenerów (najpierw bez słowa typu)
                    if (targets == null && src.Output)
                        targets = w.Cargo.Where(x => !w.Typed.Values.Any(l => l.Contains(x))).Concat(w.Cargo).Distinct().ToList();
                    if (targets == null || targets.Count == 0 || w.IsTyped(src, cat)) continue;
                    if (src.Keep != null && src.Keep(id)) continue;
                    // zbiorniki i generatory: zostaw butle, gdy napełnianie wyłączone (gra sama je tam napełnia)
                    if (cat == ItemCat.Bottle && cfgNow?.FillBottles == false && (src.Block is Ing.IMyGasTank || src.Block is Ing.IMyGasGenerator)) continue;
                    // z wyjść produkcji co kilka sekund większymi porcjami, nie po 0,4 kg co pół sekundy —
                    // tylko komponenty i sztabki (robione masowo); butle, narzędzia, amunicja wychodzą od razu
                    // v37: ale co ~10 s (i od razu, gdy blok stoi) zabieramy wszystko — w modowanych montażowniach
                    // (wyjście 20 000 L) próg 50% nie przychodził nigdy i resztki < 20 szt. zostawały na zawsze
                    bool idle = src.Block is Ing.IMyProductionBlock pb && (pb.IsQueueEmpty || !pb.IsProducing);
                    if (src.Output && !idle && cycle % 20 != 0 && src.Fill < 0.5 && (cat == ItemCat.Component || cat == ItemCat.Ingot)
                        && (double)item.Amount < (IsFractional(id) ? 100 : 20)) continue;
                    foreach (var dst in targets)
                    {
                        if (dst.Fill > 0.995) continue;
                        if (Move(src.I, item, dst.I, (double)item.Amount, T("sortowanie", "sorting")) > 0) break;
                    }
                }
            }
            sortPos = start;   // cały obieg zmieścił się w budżecie
        }

        // ------------------------------------------------------------------ rafinerie: każda ruda po równo

        void Refineries(World w, MagazynCfg m)
        {
            var refs = w.Refineries;
            if (refs.Count == 0) return;

            foreach (var r in refs) RestoreConveyor(r);

            if (cycle % 4 != 0) return;
            // Tryb bez skryptu PB: gra dalej sama pobiera rudę konwejerem (gdy rafineria spadnie poniżej progu wypełnienia),
            // dlatego nadmiar NIE wraca do magazynu — rafineria zaraz wciągnęłaby go z powrotem.
            //  lista rud: najpierw kolejność z ustawień, potem rudy, których sztabek jest najmniej
            //  pełna rafineria bez pierwszej dostępnej rudy z listy robi na nią tylko tyle miejsca, ile trzeba (najwyżej 30%)
            //  każda ruda wg listy, udział wg prędkości rafinerii: z magazynu, a gdy tam jej nie ma — z rafinerii, które mają jej za dużo
            //  pierwsza ruda z listy, którą rafineria ma, idzie na początek jej kolejki
            var storage = w.Storage(ItemCat.Ore);
            var ins = refs.Select(r => r.GetInventory(0) as MyInventory).Where(i => i != null).ToList();
            // v42: udział rudy wg prędkości rafinerii (Industrial z modułami dostaje więcej niż starter) — wszystkie kończą razem
            var wt = new Dictionary<MyInventory, double>();
            foreach (var r in refs) if (r.GetInventory(0) is MyInventory ri) wt[ri] = RefSpeed(r);
            if (ins.Count == 0) return;
            Func<MyInventory, bool> hasSpace = i => (double)i.CurrentVolume < (double)i.MaxVolume * 0.98;   // ư(inventoryFullBuffer)

            // ile jest każdej rudy (magazyn + rafinerie; stored = sam magazyn) i sztabek
            var stored = new Dictionary<MyDefinitionId, double>();
            foreach (var z in storage)
                foreach (var it in z.I.GetItems())
                {
                    var id = new MyDefinitionId(it.Content.TypeId, it.Content.SubtypeId);
                    stored.TryGetValue(id, out var t); stored[id] = t + (double)it.Amount;
                }
            var total = new Dictionary<MyDefinitionId, double>();
            var ingots = new Dictionary<string, double>();
            foreach (var x in storage.Select(z => z.I).Concat(ins))
                foreach (var it in x.GetItems())
                {
                    var id = new MyDefinitionId(it.Content.TypeId, it.Content.SubtypeId);
                    if (id.TypeId.ToString() != "MyObjectBuilder_Ore") continue;
                    total.TryGetValue(id, out var t); total[id] = t + (double)it.Amount;
                }
            foreach (var kv in w.IngotsIn())
            {
                ingots.TryGetValue(kv.Key, out var t); ingots[kv.Key] = t + kv.Value;
            }

            // kolejność rud
            var prio = (m.OrePriority ?? "").Split(',').Select(z => z.Trim()).Where(z => z.Length > 0).ToList();
            var allOres = AllOreIds();
            var order = new List<MyDefinitionId>();
            foreach (var name in prio)
            {
                var id = allOres.FirstOrDefault(o => string.Equals(o.SubtypeName, name, StringComparison.OrdinalIgnoreCase));
                if (id.TypeId.IsNull == false && !order.Contains(id)) order.Add(id);
            }
            foreach (var id in allOres.Where(o => !order.Contains(o)).OrderBy(o => ingots.TryGetValue(o.SubtypeName, out var v) ? v : 0))
                order.Add(id);
            order = order.Where(o => ins.Any(i => i.CheckConstraint(o))).ToList();
            Func<MyDefinitionId, double> amount = id => total.TryGetValue(id, out var v) ? v : 0;

            Func<MyDefinitionId, double> inStore = id => stored.TryGetValue(id, out var v) ? v : 0;
            Func<MyInventory, double> weight = i => wt.TryGetValue(i, out var x) ? x : 1.0;
            const double MinChunk = 50;   // plugin wysyła żądania przez sieć: nie dosypuj po kilka kg

            // pierwsza ruda z listy, której starczy po 50 kg dla każdej rafinerii — pełna rafineria bez niej robi na nią miejsce
            var top = order.FirstOrDefault(o => amount(o) >= MinChunk * ins.Count);
            PrimaryOre = top.TypeId.IsNull ? "" : Ctx.ItemName(top);
            if (!top.TypeId.IsNull)
            {
                double topSum = amount(top), wAll = ins.Sum(weight);
                Func<MyInventory, double> topShare = i => Math.Ceiling(topSum * weight(i) / wAll);
                // tylko gdy zaraz będzie co dosypać — inaczej opróżniałaby się w kółko
                if (inStore(top) >= MinChunk * 2 || ins.Any(i => (double)i.GetItemAmount(top) > topShare(i) * 1.1 + MinChunk))
                    foreach (var inv in ins)
                    {
                        if (budget <= 0) break;
                        if (hasSpace(inv) || (double)inv.GetItemAmount(top) > 0 || topShare(inv) < MinChunk) continue;
                        double max = (double)inv.MaxVolume;
                        double free = Math.Max(max * 0.05, Math.Min(max * 0.3, topShare(inv) * UnitVolume(top)));
                        foreach (var item in inv.GetItems().Reverse<MyPhysicalInventoryItem>().ToList())   // od końca kolejki
                        {
                            var dst = storage.FirstOrDefault(z => z.Fill < 0.99);
                            if (dst == null || budget <= 0 || free <= max * 0.001) break;
                            double vol = UnitVolume(new MyDefinitionId(item.Content.TypeId, item.Content.SubtypeId));
                            if (vol <= 0) continue;
                            free -= Move(inv, item, dst.I, free / vol, T("miejsce dla ", "room for ") + Ctx.ItemName(top)) * vol;
                        }
                    }
            }

            foreach (var ore in order)
            {
                double sum = amount(ore);
                if (sum <= 0) continue;
                // v34: mała resztka (np. 134 kg uranu na 20 rafinerii = 7 kg) idzie do tylu rafinerii, żeby każda dostała
                // co najmniej 50 kg (albo całość do jednej), najpierw do tych, które już ją mają; pozostałe jej nie oddają
                int k = ins.Count;
                if (sum < MinChunk * ins.Count) k = Math.Max(1, Math.Min(ins.Count, (int)Math.Floor(sum / MinChunk)));
                bool leftover = k < ins.Count;
                var targets = leftover
                    ? ins.OrderByDescending(i => (double)i.GetItemAmount(ore)).ThenBy(i => i.Entity.EntityId).Take(k).ToList()
                    : ins;
                double wsum = targets.Sum(weight);
                bool fromStore = inStore(ore) >= (leftover ? 1 : MinChunk);
                // nadmiar w rafineriach (> 10%) — tylko gdy magazyn jest pusty; bez magazynu rafineria nie wciągnie go z powrotem
                var extra = new Dictionary<MyInventory, double>();
                if (!fromStore && !leftover)
                    foreach (var i in ins)
                    {
                        double sh = Math.Ceiling(sum * weight(i) / wsum), over = (double)i.GetItemAmount(ore) - sh;
                        if (over > Math.Max(MinChunk, sh * 0.1)) extra[i] = over;
                    }
                if (!fromStore && extra.Count == 0) continue;
                foreach (var inv in targets)
                {
                    if (budget <= 0) return;
                    double share = Math.Ceiling(sum * weight(inv) / wsum);
                    double minMove = leftover ? Math.Min(MinChunk, Math.Max(1, share * 0.5)) : Math.Max(MinChunk, share * 0.05);
                    double need = share - (double)inv.GetItemAmount(ore);
                    if (need < minMove) continue;
                    if (!hasSpace(inv))
                    {
                        if (!leftover) continue;
                        var list = inv.GetItems();
                        if (list.Count == 0) continue;
                        var last = list[list.Count - 1];
                        if (last.Content.TypeId == ore.TypeId && last.Content.SubtypeId == ore.SubtypeId) continue;
                        var dst = storage.FirstOrDefault(z => z.Fill < 0.99);
                        if (dst != null) Move(inv, last, dst.I, Math.Min((double)last.Amount, need * 1.2), T("miejsce dla ", "room for ") + Ctx.ItemName(ore));
                        continue;   // dosypiemy w następnym cyklu
                    }
                    if (fromStore)
                    {
                        foreach (var src in storage)
                        {
                            if (need <= 1 || budget <= 0) break;
                            foreach (var item in src.I.GetItems().Where(z => z.Content.TypeId == ore.TypeId && z.Content.SubtypeId == ore.SubtypeId).ToList())
                            {
                                need -= Move(src.I, item, inv, need, T("podział rudy", "ore balancing"));
                                if (need <= 1) break;
                            }
                        }
                        continue;
                    }
                    foreach (var from in extra.Keys.ToList())
                    {
                        if (need < MinChunk || budget <= 0) break;
                        if (extra[from] < MinChunk) continue;
                        var item = from.GetItems().FirstOrDefault(z => z.Content.TypeId == ore.TypeId && z.Content.SubtypeId == ore.SubtypeId);
                        if (item.Amount <= 0) continue;
                        double a = Move(from, item, inv, Math.Min(need, extra[from]), T("podział rudy", "ore balancing"));
                        need -= a; extra[from] -= a;
                    }
                }
            }

            // pierwsza ruda z listy, którą rafineria ma, na początek kolejki
            foreach (var inv in ins)
            {
                var list = inv.GetItems();
                if (list.Count < 2) continue;
                int idx = -1;
                foreach (var ore in order)
                {
                    idx = list.FindIndex(z => z.Content.TypeId == ore.TypeId && z.Content.SubtypeId == ore.SubtypeId);
                    if (idx >= 0) break;
                }
                if (idx <= 0) continue;
                string key = "order:" + inv.Entity.EntityId;
                if (cooldown.TryGetValue(key, out var until) && until > DateTime.UtcNow) continue;
                try
                {
                    MyInventory.TransferByUser(inv, inv, list[idx].ItemId, 0, null);
                    cooldown[key] = DateTime.UtcNow.AddSeconds(4);
                    Note(Ctx.ItemName(new MyDefinitionId(list[idx].Content.TypeId, list[idx].Content.SubtypeId)) + T(" na początek kolejki: ", " to the front: ") + Ctx.NameOf((MyCubeBlock)inv.Entity));
                }
                catch (Exception e) { Plugin.LogOnce("order", e); }
            }
        }

        /// <summary>Objętość 1 kg / 1 sztuki w m³ (jak MyInventory.MaxVolume); 0 = nieznany przedmiot.</summary>
        static double UnitVolume(MyDefinitionId id) =>
            MyDefinitionManager.Static.TryGetPhysicalItemDefinition(id, out var d) && d != null ? d.Volume : 0;

        static List<MyDefinitionId> oreIds;

        /// <summary>Wszystkie rudy z definicji gry i modów.</summary>
        static List<MyDefinitionId> AllOreIds()
        {
            if (oreIds != null) return oreIds;
            try
            {
                oreIds = MyDefinitionManager.Static.GetPhysicalItemDefinitions()
                    .Where(d => d != null && d.Public && d.Id.TypeId.ToString() == "MyObjectBuilder_Ore").Select(d => d.Id).ToList();
            }
            catch { oreIds = new List<MyDefinitionId>(); }
            return oreIds;
        }

        // ------------------------------------------------------------------ lód i uran

        static readonly MyDefinitionId IceId = MyDefinitionId.Parse("MyObjectBuilder_Ore/Ice");

        void Ice(World w, MagazynCfg m)
        {
            if (w.Generators.Count == 0) return;
            float vol = 0.00037f;
            try { vol = MyDefinitionManager.Static.GetPhysicalItemDefinition(IceId).Volume; } catch { }
            var storage = w.Storage(ItemCat.Ore);
            foreach (var g in w.Generators)
            {
                var inv = g.GetInventory(0) as MyInventory;
                if (inv == null || !inv.CheckConstraint(IceId)) continue;
                double targetKg = (double)inv.MaxVolume * Math.Max(5, Math.Min(100, m.IceFillPct)) / 100.0 / vol;
                double have = (double)inv.GetItemAmount(IceId);
                if (have >= targetKg * 0.75) continue;
                Fill(storage, inv, IceId, targetKg - have, T("lód", "ice"));
            }
        }

        /// <summary>
        /// Uran bez skryptu PB: plugin tylko dokłada do ustawionej ilości. Reaktory dalej pobierają też same z konwejera,
        /// więc nadmiaru nie zabiera (zaraz wróciłby). Gdy w magazynie nie ma uranu, reaktory z większym zapasem dzielą się
        /// z tymi, którym brakuje. Także reaktory zadokowanych statków. Dokładnej ilości w bazie pilnuje skrypt PB.
        /// </summary>
        void Uranium(World w, MagazynCfg m, bool scriptOnBase = false)
        {
            // reaktorów bazy pilnuje skrypt PB (24/7) — plugin obsługuje tylko zadokowane statki
            var reactors = scriptOnBase ? w.Reactors.Where(r => w.DockedGrids.Contains(r.CubeGrid.EntityId)).ToList() : w.Reactors;
            if (reactors.Count == 0) return;
            var list = new List<KeyValuePair<MyCubeBlock, double>>();
            MyDefinitionId fuel = default(MyDefinitionId);
            double sumHave = 0, sumTarget = 0;
            bool lacking = false;
            foreach (var r in reactors)
            {
                var def = r.BlockDefinition as MyReactorDefinition;
                if (def?.FuelInfos == null || def.FuelInfos.Length == 0) continue;
                fuel = def.FuelInfos[0].FuelId;
                var inv = r.GetInventory(0) as MyInventory;
                if (inv == null) continue;
                RestoreConveyor(r);
                double target = r.CubeGrid.GridSizeEnum == MyCubeSize.Large ? m.UraniumLarge : m.UraniumSmall;
                if (target <= 0) continue;
                double have = (double)inv.GetItemAmount(fuel);
                double tol = Math.Max(0.05, target * 0.01);
                if (have < target - tol)
                {
                    lacking = true;
                    Fill(w.Storage(ItemCat.Ingot), inv, fuel, target - have, T("paliwo reaktora", "reactor fuel"));
                }
                have = (double)inv.GetItemAmount(fuel);
                sumHave += have; sumTarget += target;
                list.Add(new KeyValuePair<MyCubeBlock, double>(r, target));
            }
            // komuś brakuje, a w magazynie nie ma: reszta oddaje, co ma ponad cel; przy ogólnym braku każdy ten sam % celu
            if (sumTarget <= 0 || !lacking) return;
            if (w.Storage(ItemCat.Ingot).Sum(x => (double)x.I.GetItemAmount(fuel)) > 1) return;
            double ratio = Math.Min(1, sumHave / sumTarget);
            foreach (var a in list)
            {
                var ai = a.Key.GetInventory(0) as MyInventory;
                double aHave = (double)ai.GetItemAmount(fuel), aWant = ratio * a.Value;
                if (aHave <= aWant + 0.05) continue;
                foreach (var b in list)
                {
                    if (b.Key == a.Key || budget <= 0) continue;
                    var bi = b.Key.GetInventory(0) as MyInventory;
                    double bHave = (double)bi.GetItemAmount(fuel), bWant = ratio * b.Value;
                    if (bHave >= bWant - 0.05) continue;
                    double give = Math.Min(bWant - bHave, (double)ai.GetItemAmount(fuel) - aWant);
                    if (give <= 0.05) break;
                    var items = ai.GetItems().Where(x => x.Content.TypeId == fuel.TypeId && x.Content.SubtypeId == fuel.SubtypeId).ToList();
                    if (items.Count == 0) break;
                    Move(ai, items[0], bi, give, T("wyrównanie paliwa", "fuel balancing"));
                }
            }
        }

        // ------------------------------------------------------------------ amunicja do broni

        /// <summary>
        /// Amunicja do broni bazy i zadokowanych statków (Isy broni nie obsługiwał): każda broń dostaje swoją amunicję
        /// do AmmoFillPct % objętości. Najpierw rodzaj, który już ma; inaczej pierwszy pasujący, który jest w magazynie.
        /// </summary>
        void Ammo(World w, MagazynCfg m)
        {
            if (w.Weapons.Count == 0) return;
            var storage = w.Storage(ItemCat.Ammo);
            var stock = new List<MyDefinitionId>();
            foreach (var s in storage.Concat(w.Cargo).Distinct())
                foreach (var it in s.I.GetItems())
                {
                    var id = new MyDefinitionId(it.Content.TypeId, it.Content.SubtypeId);
                    if (Ctx.CatOf(id) == ItemCat.Ammo && !stock.Contains(id)) stock.Add(id);
                }
            if (stock.Count == 0) return;
            double pct = Math.Max(5, Math.Min(100, m.AmmoFillPct)) / 100.0;
            foreach (var b in w.Weapons)
            {
                if (budget <= 0) return;
                var inv = b.GetInventory(0) as MyInventory;
                if (inv == null || (double)inv.MaxVolume <= 0) continue;
                if ((double)inv.CurrentVolume >= (double)inv.MaxVolume * pct * 0.75) continue;
                MyDefinitionId ammo = default(MyDefinitionId);
                bool found = false;
                foreach (var it in inv.GetItems().OrderByDescending(x => (double)x.Amount))
                {
                    var id = new MyDefinitionId(it.Content.TypeId, it.Content.SubtypeId);
                    if (stock.Contains(id)) { ammo = id; found = true; break; }
                }
                if (!found)
                    foreach (var id in stock)
                        if (inv.CheckConstraint(id)) { ammo = id; found = true; break; }
                if (!found) continue;
                float vol = 0.016f;
                try { vol = Math.Max(0.0001f, MyDefinitionManager.Static.GetPhysicalItemDefinition(ammo).Volume); } catch { }
                double need = Math.Floor(((double)inv.MaxVolume * pct - (double)inv.CurrentVolume) / vol);
                if (need < 1) continue;
                Fill(storage.Concat(w.Cargo).Distinct().ToList(), inv, ammo, need, T("amunicja", "ammo"));
            }
        }

        // ------------------------------------------------------------------ zapełnienie w nazwach (showFillLevel u Isy)

        static readonly System.Text.RegularExpressions.Regex FillRx = new System.Text.RegularExpressions.Regex(@"\s*\(\d+\.?\d*\%\)");

        /// <summary>Jak u Isy: kontenery typowe i specjalne mają w nazwie „(73.4%)”; wyłączone — procent znika.</summary>
        void FillLevel(World w, MagazynCfg m)
        {
            var list = w.Typed.Values.SelectMany(l => l).Concat(w.Specials.Select(sp => sp.Inv)).Distinct();
            foreach (var x in list)
            {
                if (!(x.Block is Sandbox.ModAPI.IMyTerminalBlock tb)) continue;
                string old = tb.CustomName ?? "";
                string name = FillRx.Replace(old, "").TrimEnd(' ');
                if (m.FillLevel)
                {
                    double max = (double)x.I.MaxVolume;
                    double pct = max > 0 ? Math.Round((double)x.I.CurrentVolume / max * 100, 1) : 0;
                    name = (name + " (" + pct.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%)").Replace("  ", " ");
                }
                if (name != old)
                    try { tb.CustomName = name; } catch (Exception e) { Plugin.LogOnce("fill level", e); }
            }
        }

        void Fill(List<Inv> storage, MyInventory dst, MyDefinitionId id, double amount, string why)
        {
            foreach (var s in storage)
            {
                if (amount <= 0 || budget <= 0) return;
                foreach (var item in s.I.GetItems().Where(x => x.Content.TypeId == id.TypeId && x.Content.SubtypeId == id.SubtypeId).ToList())
                {
                    amount -= Move(s.I, item, dst, amount, why);
                    if (amount <= 0) return;
                }
            }
        }

        // ------------------------------------------------------------------ autocrafting

        static readonly Dictionary<string, HashSet<string>> asmMakes = new Dictionary<string, HashSet<string>>();

        /// <summary>Przedmioty (Id), które da się zrobić w montażowniach tego grida — z klas receptur ich definicji.</summary>
        internal static HashSet<string> Craftable(Ctx c)
        {
            var all = new HashSet<string>();
            if (c == null) return all;
            foreach (var b in c.Blocks)
            {
                if (!(b is Ing.IMyAssembler) || !(b.BlockDefinition is MyAssemblerDefinition ad)) continue;
                string key = ad.Id.ToString();
                if (!asmMakes.TryGetValue(key, out var set))
                {
                    set = new HashSet<string>();
                    try
                    {
                        foreach (var cls in ad.BlueprintClasses)
                            foreach (var bp in cls)
                                if (bp?.Results != null)
                                    foreach (var r in bp.Results) set.Add(r.Id.ToString());
                    }
                    catch { }
                    asmMakes[key] = set;
                }
                all.UnionWith(set);
            }
            return all;
        }

        internal static MyBlueprintDefinitionBase BlueprintFor(MyDefinitionId item)
        {
            try { if (MyDefinitionManager.Static.TryGetBlueprintDefinitionByResultId(item, out var bp)) return bp; } catch { }
            return null;
        }

        /// <summary>
        /// Nauka jak u Isy: „!learn” w nazwie montażowni — to, co wrzucisz do jej kolejki, trafia do limitów
        /// (limit = ilość z kolejki), kolejka jest czyszczona, słowo znika z nazwy. „!learnMany” zostaje i uczy dalej.
        /// </summary>
        void Learn(World w, MagazynCfg m)
        {
            string one = string.IsNullOrEmpty(m.LearnKw) ? "!learn" : m.LearnKw;
            string many = string.IsNullOrEmpty(m.LearnManyKw) ? "!learnMany" : m.LearnManyKw;
            var q = new List<Ing.MyProductionItem>();
            foreach (var a in w.AllAssemblers)
            {
                var asm = (Ing.IMyAssembler)a;
                string name = asm.CustomName ?? "";
                bool isMany = name.IndexOf(many, StringComparison.OrdinalIgnoreCase) >= 0;
                bool isOne = !isMany && name.IndexOf(one, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isOne && !isMany) continue;
                q.Clear();
                try { asm.GetQueue(q); } catch { continue; }
                if (q.Count == 0) continue;
                foreach (var it in q)
                {
                    MyBlueprintDefinitionBase bp = null;
                    try { bp = MyDefinitionManager.Static.GetBlueprintDefinition(it.BlueprintId); } catch { }
                    if (bp?.Results == null || bp.Results.Length == 0) continue;
                    var res = bp.Results[0];
                    string key = res.Id.ToString();
                    double amount = Math.Round((double)it.Amount * (double)res.Amount);
                    if (amount <= 0) continue;
                    var quota = m.Quotas.FirstOrDefault(z => z.Id == key);
                    if (quota == null) m.Quotas.Add(quota = new Quota { Id = key });
                    quota.Amount = amount;
                    Note(T("nauka: ", "learned: ") + Ctx.ItemName(res.Id) + " = " + Fmt.Amount(amount));
                }
                try { asm.ClearQueue(); } catch { }
                if (isOne)
                    try
                    {
                        int i = name.IndexOf(one, StringComparison.OrdinalIgnoreCase);
                        asm.CustomName = (name.Substring(0, i) + name.Substring(i + one.Length)).Replace("  ", " ").Trim();
                    }
                    catch { }
                Plugin.Cfg?.Save();
            }
        }

        /// <summary>Przedmioty, które plugin sam wrzucił do kolejki (jak stan „[A:” u Isy) — tylko te zdejmuje, gdy jest ich dość.</summary>
        readonly HashSet<string> crafting = new HashSet<string>();
        public string AsmWarning = "";
        readonly Dictionary<long, KeyValuePair<double, DateTime>> asmProgress = new Dictionary<long, KeyValuePair<double, DateTime>>();

        /// <summary>
        /// Autocrafting według tych samych zasad co Isy's Inventory Manager (wzorowane na jego skrypcie, napisane od nowa):
        ///  brak = chciane − jest − w kolejkach; dokłada także wtedy, gdy przedmiot już jest w kolejce, ale za mało,
        ///     gdy jest już dość — zdejmuje go z kolejek
        ///  brakującą ilość dzieli po równo na wszystkie montażownie, które umieją ją zrobić (na początek kolejki)
        ///  część każdego zadania przechodzi do pustych montażowni, które umieją je zrobić (osobno dla każdego przedmiotu)
        ///  przedmioty z priorytetem (P) na początek kolejki, inaczej najpierw ten, którego jest najmniej
        /// </summary>
        void Autocraft(Ctx c, World w, MagazynCfg m)
        {
            AsmWarning = "";
            if (m.Quotas == null || w.Assemblers.Count == 0) return;
            // v86: jak Isy — zapas liczony także z podłączonych gridów (statki, stacje)
            var items = w.ConnectedBlocks.Count > 0 ? Ctx.CountItems(c.Blocks.Concat(w.ConnectedBlocks).Concat(w.Specials.Select(s => s.Inv.Block)).Distinct()) : c.Items(false);
            var asms = w.Assemblers.Where(a => !w.IsLocked(Ctx.NameOf(a))).Select(a => (Ing.IMyAssembler)a).ToList();
            if (asms.Count == 0) return;
            var now = DateTime.UtcNow;
            Func<MyDefinitionId, double> stock = id => items.TryGetValue(id.ToString(), out var h) ? (h?.Amount ?? 0) : 0;

            // co jest w kolejkach (w przebiegach) + montażownie z kolejką, które stoją
            var inQueue = new Dictionary<MyDefinitionId, double>();
            var perAsm = new Dictionary<long, Dictionary<MyDefinitionId, double>>();   // v33.1: ile czego ma każda montażownia
            var q = new List<Ing.MyProductionItem>();
            var idle = new List<string>();
            var missing = new HashSet<string>();
            foreach (var asm in asms)
            {
                q.Clear();
                try { asm.GetQueue(q); } catch { continue; }
                double qsum = 0;
                var mine = perAsm[asm.EntityId] = new Dictionary<MyDefinitionId, double>();
                foreach (var it in q)
                {
                    inQueue.TryGetValue(it.BlueprintId, out var v);
                    inQueue[it.BlueprintId] = v + (double)it.Amount;
                    mine.TryGetValue(it.BlueprintId, out var mv);
                    mine[it.BlueprintId] = mv + (double)it.Amount;
                    qsum += (double)it.Amount;
                }
                long aid = ((MyCubeBlock)asm).EntityId;
                if (q.Count == 0 || asm.Mode != Ing.MyAssemblerMode.Assembly || !asm.Enabled) { asmProgress.Remove(aid); continue; }
                // stoi = suma kolejki nie zmalała od 90 s (dokładanie przez autocrafting nie resetuje licznika)
                if (!asmProgress.TryGetValue(aid, out var pr) || qsum < pr.Key - 1e-6) asmProgress[aid] = new KeyValuePair<double, DateTime>(qsum, now);
                else
                {
                    asmProgress[aid] = new KeyValuePair<double, DateTime>(qsum, pr.Value);
                    if ((now - pr.Value).TotalSeconds > 90)
                    {
                        idle.Add(asm.CustomName);
                        try
                        {
                            var bp = MyDefinitionManager.Static.GetBlueprintDefinition(q[0].BlueprintId);
                            float eff = 1f;
                            try { eff = Math.Max(1f, MySession.Static.AssemblerEfficiencyMultiplier); } catch { }
                            if (bp?.Prerequisites != null)
                                foreach (var pre in bp.Prerequisites)
                                    if (stock(pre.Id) < (double)pre.Amount / eff) missing.Add(Ctx.ItemName(pre.Id));
                        }
                        catch { }
                    }
                }
            }
            if (idle.Count > 0)
                AsmWarning = (missing.Count > 0
                        ? T("Kolejka stoi, brak: ", "Queue not moving, missing: ") + string.Join(", ", missing.Take(4)) + "  » "
                        : T("Kolejka stoi (brak sztabek?): ", "Queue not moving (no ingots?): "))
                    + string.Join(", ", idle.Take(3)) + (idle.Count > 3 ? " ..." : "");

            // każdy limit
            QueuedNow.Clear();
            var prio = new List<MyDefinitionId>();
            foreach (var quota in m.Quotas)
            {
                if (quota.Amount <= 0) continue;
                if (!MyDefinitionId.TryParse(quota.Id, out MyDefinitionId id)) continue;
                if (!Ctx.ItemExists(id)) continue;   // v80: przedmiot z usuniętego modu
                var bp = BlueprintFor(id);
                if (bp == null) continue;
                double perRun = 1;
                try { perRun = Math.Max(0.0001, (double)bp.Results.First(r => r.Id == id).Amount); } catch { }
                inQueue.TryGetValue(bp.Id, out var queuedRuns);
                QueuedNow[quota.Id] = queuedRuns * perRun;
                if (quota.Priority) prio.Add(bp.Id);
                double have = Math.Floor(stock(id) + 1e-6);   // v37: jak na HUD (Floor) — Ceiling przy 19999,4 dawał „jest 20000” i kolejka stała
                double wanted = quota.Amount;

                // jest dość, a plugin to kolejkował — zdejmij z kolejek
                if (have >= wanted)
                {
                    if (queuedRuns > 0 && crafting.Contains(quota.Id)) { RemoveFromQueues(asms, bp.Id); Note(T("z kolejki: ", "unqueued: ") + Ctx.ItemName(id)); }
                    crafting.Remove(quota.Id);
                    shortSince.Remove(quota.Id);
                    continue;
                }
                crafting.Add(quota.Id);
                double runs = Math.Ceiling((wanted - have) / perRun) - queuedRuns;   // v33.1: tylko to, czego nie ma jeszcze w kolejkach
                if (!TopUpNeeded(runs, queuedRuns)) { shortSince.Remove(quota.Id); continue; }
                if (queueCooldown.TryGetValue(quota.Id, out var until) && until > now) continue;   // serwer jeszcze nie odesłał kolejki
                if (queuedRuns > 0)
                {
                    // v33.1: dokładanie dopiero, gdy brak trwa 30 s — stan ładowni w MP przychodzi później niż kolejka
                    if (!shortSince.TryGetValue(quota.Id, out var since)) { shortSince[quota.Id] = now; continue; }
                    if ((now - since).TotalSeconds < 30) continue;
                }
                shortSince.Remove(quota.Id);
                runs = Math.Ceiling(runs);

                // po równo na wszystkie montażownie, które umieją to zrobić
                var able = asms.Where(a =>
                {
                    try { return a.Mode == Ing.MyAssemblerMode.Assembly && a.CanUseBlueprint(bp.Id); } catch { return false; }
                }).ToList();
                if (able.Count == 0) continue;
                // v33.1: więcej dostają te, które mają tego przedmiotu mniej (przy pustych kolejkach = po równo)
                var share = Spread(able.Select(a => perAsm.TryGetValue(a.EntityId, out var pa) && pa.TryGetValue(bp.Id, out var cur) ? cur : 0).ToArray(), runs);
                double left = runs;
                int used = 0;
                for (int k = 0; k < able.Count; k++)
                {
                    if (share[k] < 1) continue;
                    try { able[k].InsertQueueItem(QueueIndex(able[k], bp.Id), bp.Id, (MyFixedPoint)share[k]); left -= share[k]; used++; }
                    catch (Exception e) { Plugin.LogOnce("queue", e); }
                }
                if (used == 0) continue;
                queueCooldown[quota.Id] = now.AddSeconds(20);
                queueCooldown["bp:" + bp.Id] = now.AddSeconds(10);   // v33.1: podział poczeka, aż serwer odeśle nową kolejkę
                Queued++;
                Note($"{T("kolejka", "queue")}: {Fmt.Amount((runs - left) * perRun)} {Ctx.ItemName(id)} » {used} {T("montażownie", "assemblers")}");
            }

            SplitTasks(asms, prio, now);
            SortQueues(asms, prio, stock, now);
        }

        /// <summary>zdejmuje blueprint ze wszystkich kolejek.</summary>
        void RemoveFromQueues(List<Ing.IMyAssembler> asms, MyDefinitionId bp)
        {
            var q = new List<Ing.MyProductionItem>();
            foreach (var a in asms)
            {
                q.Clear();
                try { a.GetQueue(q); } catch { continue; }
                for (int i = q.Count - 1; i >= 0; i--)
                    if (q[i].BlueprintId == bp)
                        try { a.RemoveQueueItem(i, q[i].Amount); } catch (Exception e) { Plugin.LogOnce("unqueue", e); }
            }
        }

        /// <summary>v33.1: od kiedy w kolejkach jest za mało sztuk (Id przedmiotu » czas).</summary>
        readonly Dictionary<string, DateTime> shortSince = new Dictionary<string, DateTime>();

        /// <summary>v33.1: pusta kolejka — od razu; niepusta — gdy brakuje w niej co najmniej 1 przebiegu i 10% potrzebnej ilości.</summary>
        internal static bool TopUpNeeded(double missing, double queued) =>
            missing >= 1 && (queued <= 0 || missing >= 0.1 * (missing + queued));

        /// <summary>v33.1: dzieli „add” całych przebiegów tak, żeby kolejki wyszły możliwie równe (najpierw najkrótsze).</summary>
        internal static double[] Spread(double[] cur, double add)
        {
            var res = new double[cur.Length];
            if (cur.Length == 0 || add < 1) return res;
            var order = Enumerable.Range(0, cur.Length).OrderBy(i => cur[i]).ToArray();
            // poziom, do którego wyrównać n najkrótszych kolejek
            double sum = 0, level = 0;
            for (int n = 1; n <= order.Length; n++)
            {
                sum += cur[order[n - 1]];
                level = (sum + add) / n;
                if (n == order.Length || level <= cur[order[n]]) break;
            }
            double left = Math.Floor(add);
            foreach (int i in order)
            {
                double n = Math.Min(left, Math.Ceiling(Math.Max(0, level - cur[i]) - 1e-9));
                res[i] = n; left -= n;
                if (left <= 0) break;
            }
            return res;
        }

        /// <summary>v33.1: pozycja tego przedmiotu w kolejce (gra dolicza sztuki do istniejącego wpisu), a gdy go nie ma — początek.</summary>
        static int QueueIndex(Ing.IMyAssembler a, MyDefinitionId bp)
        {
            var q = new List<Ing.MyProductionItem>();
            try { a.GetQueue(q); } catch { return 0; }
            return Math.Max(0, q.FindIndex(x => x.BlueprintId == bp));
        }

        /// <summary>
        /// v33.1: podział osobno dla każdego przedmiotu — puste montażownie, które umieją go zrobić, biorą część od tej,
        /// która ma go najwięcej (od 2 sztuk). Wcześniej dzielona była tylko jedna, najbardziej zajęta montażownia:
        /// gdy jej zadań puste nie umiały zrobić, nic się nie działo.
        /// </summary>
        void SplitTasks(List<Ing.IMyAssembler> asms, List<MyDefinitionId> prio, DateTime now)
        {
            if (queueCooldown.TryGetValue("split", out var until) && until > now) return;
            var empty = asms.Where(a => a.IsQueueEmpty && a.Mode == Ing.MyAssemblerMode.Assembly).ToList();
            if (empty.Count == 0) return;

            // największe zadanie każdego przedmiotu
            var donors = new Dictionary<MyDefinitionId, (Ing.IMyAssembler asm, int index, double amount)>();
            var q = new List<Ing.MyProductionItem>();
            foreach (var a in asms)
            {
                if (a.IsQueueEmpty || a.Mode != Ing.MyAssemblerMode.Assembly) continue;
                q.Clear();
                try { a.GetQueue(q); } catch { continue; }
                for (int i = 0; i < q.Count; i++)
                {
                    double amount = (double)q[i].Amount;
                    if (amount < 2) continue;
                    if (queueCooldown.TryGetValue("bp:" + q[i].BlueprintId, out var fresh) && fresh > now) continue;
                    if (!donors.TryGetValue(q[i].BlueprintId, out var d) || amount > d.amount) donors[q[i].BlueprintId] = (a, i, amount);
                }
            }

            bool moved = false;
            var touched = new HashSet<long>();   // z jednej montażowni jedno zadanie na raz — po zdjęciu wpisu numery by się przesunęły
            foreach (var kv in donors.OrderByDescending(d => prio.Contains(d.Key)).ThenByDescending(d => d.Value.amount))
            {
                if (empty.Count == 0) break;
                var from = kv.Value.asm;
                if (touched.Contains(from.EntityId)) continue;
                var able = empty.Where(a => { try { return a.CanUseBlueprint(kv.Key); } catch { return false; } }).ToList();
                if (able.Count == 0) continue;
                double part = Math.Max(1, Math.Floor(kv.Value.amount / (able.Count + 1)));
                double given = 0;
                int used = 0;
                foreach (var a in able)
                {
                    if (kv.Value.amount - given - part < 1) break;   // dawca zostaje z co najmniej 1 sztuką
                    try { a.AddQueueItem(kv.Key, (MyFixedPoint)part); given += part; used++; empty.Remove(a); }
                    catch (Exception e) { Plugin.LogOnce("split", e); break; }
                }
                if (used == 0) continue;
                try { from.RemoveQueueItem(kv.Value.index, (MyFixedPoint)given); } catch (Exception e) { Plugin.LogOnce("split", e); }
                touched.Add(from.EntityId);
                moved = true;
                Note(T("podział kolejki: ", "queue split: ") + from.CustomName + " » " + used);
            }
            if (moved) queueCooldown["split"] = now.AddSeconds(15);
        }

        /// <summary>priorytet na początek, inaczej przedmiot, którego jest najmniej (poniżej 100), albo największe zadanie.</summary>
        void SortQueues(List<Ing.IMyAssembler> asms, List<MyDefinitionId> prio, Func<MyDefinitionId, double> stock, DateTime now)
        {
            var q = new List<Ing.MyProductionItem>();
            Func<MyDefinitionId, MyDefinitionId> result = bp =>
            {
                try { var d = MyDefinitionManager.Static.GetBlueprintDefinition(bp); if (d?.Results?.Length > 0) return d.Results[0].Id; } catch { }
                return default(MyDefinitionId);
            };
            prio = prio.OrderBy(bp => stock(result(bp))).ToList();
            foreach (var a in asms)
            {
                if (a.Mode != Ing.MyAssemblerMode.Assembly) continue;
                string key = "aq:" + a.EntityId;
                if (queueCooldown.TryGetValue(key, out var until) && until > now) continue;
                q.Clear();
                try { a.GetQueue(q); } catch { continue; }
                if (q.Count < 2) continue;
                int best = -1;
                foreach (var bp in prio) { best = q.FindIndex(x => x.BlueprintId == bp); if (best >= 0) break; }
                if (best < 0)
                {
                    double low = double.MaxValue, big = double.MinValue;
                    for (int i = 0; i < q.Count; i++)
                    {
                        double st = stock(result(q[i].BlueprintId)), amt = (double)q[i].Amount;
                        if (st < 100 && st < low) { low = st; best = i; continue; }
                        if (low == double.MaxValue && amt > big) { big = amt; best = i; }
                    }
                }
                if (best <= 0) continue;
                try
                {
                    a.MoveQueueItemRequest(q[best].ItemId, 0);
                    queueCooldown[key] = now.AddSeconds(10);
                    Note(Ctx.ItemName(result(q[best].BlueprintId)) + T(" na początek: ", " to the front: ") + a.CustomName);
                }
                catch (Exception e) { Plugin.LogOnce("asmsort", e); }
            }
        }

        // ------------------------------------------------------------------ import limitów z LCD Isy

        /// <summary>Limity z LCD „Autocrafting” skryptu Isy (wartości „chciane”). Zwraca liczbę rozpoznanych pozycji.</summary>
        internal static int ImportFromIsy(Ctx c, MagazynCfg m, string keyword, out int unknown)
        {
            unknown = 0;
            var list = c?.Autocrafting(string.IsNullOrEmpty(keyword) ? "Autocrafting" : keyword);
            if (list == null) return 0;
            var defs = MyDefinitionManager.Static.GetPhysicalItemDefinitions().Where(d => d.Public && BlueprintFor(d.Id) != null).ToList();
            int n = 0;
            foreach (var e in list)
            {
                var d = defs.FirstOrDefault(x => x.Id.SubtypeName == e.Name)
                     ?? defs.FirstOrDefault(x => string.Equals(x.DisplayNameText, e.Name, StringComparison.OrdinalIgnoreCase));
                if (d == null)
                {
                    var pre = defs.Where(x => x.Id.SubtypeName.StartsWith(e.Name, StringComparison.Ordinal)).ToList();
                    if (pre.Count == 1) d = pre[0];
                }
                if (d == null) { unknown++; continue; }
                string key = d.Id.ToString();
                var q = m.Quotas.FirstOrDefault(x => x.Id == key);
                if (e.Wanted <= 0) { if (q != null) m.Quotas.Remove(q); n++; continue; }
                if (q == null) m.Quotas.Add(q = new Quota { Id = key });
                q.Amount = e.Wanted;
                string mods = (e.Extra ?? "").ToUpperInvariant();
                q.Priority = mods.Contains("P");
                n++;
            }
            // ukryte u Isy: CustomData pierwszego LCD, "-SteelPlate=300000" (H: limit w tle), "-SteelPlate" (I: bez limitu)
            try
            {
                var panels = c.Panels(string.IsNullOrEmpty(keyword) ? "Autocrafting" : keyword);
                var cd = panels.Count > 0 ? panels[0].CustomData ?? "" : "";
                foreach (var raw in cd.Split('\n'))
                {
                    var line = raw.Trim();
                    if (!line.StartsWith("-") || line.Length < 2) continue;
                    int eq = line.IndexOf('=');
                    string name = (eq > 0 ? line.Substring(1, eq - 1) : line.Substring(1)).Trim();
                    var d = defs.FirstOrDefault(x => x.Id.SubtypeName == name);
                    if (d == null) { unknown++; continue; }
                    string key = d.Id.ToString();
                    var q = m.Quotas.FirstOrDefault(x => x.Id == key);
                    if (q == null) m.Quotas.Add(q = new Quota { Id = key });
                    q.Hide = true;
                    if (eq > 0)
                    {
                        var num = System.Text.RegularExpressions.Regex.Match(line.Substring(eq + 1), @"\d+").Value;
                        double.TryParse(num, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v);
                        q.Amount = v;
                    }
                    else q.Amount = 0;
                    n++;
                }
            }
            catch { }
            return n;
        }
    }
}
