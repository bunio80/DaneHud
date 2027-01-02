using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Sandbox.Definitions;
using Sandbox.Graphics;
using Sandbox.Graphics.GUI;
using VRage.Game;
using VRage.Utils;
using VRageMath;

namespace DaneHud
{
    // ====================================================================== Magazyn (zamiast Isy)

    internal class MagazynScreen : DialogBase
    {
        readonly GridProfile g;
        readonly Action onClose;
        MagazynCfg M => g.Magazyn ?? (g.Magazyn = new MagazynCfg());

        public MagazynScreen(GridProfile g, Action onClose) : base(new Vector2(0.84f, 0.99f))
        {
            this.g = g;
            this.onClose = onClose;
            EnabledBackgroundFade = true;
            RecreateControls(true);
        }

        public override string GetFriendlyName() => "DaneHudMagazyn";
        string installMsg = "";

        static List<Ctx.GridEntry> mainSources;   // v39: gridy do wyboru bazy głównej

        public override void RecreateControls(bool constructor)
        {
            base.RecreateControls(constructor);
            if (constructor) try { mainSources = Ctx.FindGrids(0); } catch (Exception e) { Plugin.LogOnce("findgrids", e); mainSources = null; }
            var m = M;
            AddCaption(T("Logistyka: ", "Logistics: ") + g.GridName);
            const float x = -0.39f, row = 0.04f;
            float y = -0.4f;

            Check(x, y, T("Logistyka włączona dla tego grida", "Logistics enabled for this grid"), m.Enabled, v => m.Enabled = v); y += row * 0.8f;
            Label(x + 0.035f, y, T("Działa, gdy siedzisz w tym gridzie albo jesteś w pobliżu. Wyłącz wtedy PB Isy (inaczej będą się kłócić).", "Works while you sit in this grid or are nearby. Turn Isy's PB off then (or they will fight)."), 0.64f); y += row * 0.8f;
            // v35: zasięg (wspólny dla wszystkich gridów)
            Label(x + 0.035f, y, T("Też w pobliżu, zasięg w km (0 = tylko kokpit; od 15 m potrzebna antena; wszystkie gridy):", "Also nearby, range in km (0 = cockpit only; past 15 m needs an antenna link; all grids):"), 0.6f);
            var cfgAll = Plugin.Cfg;
            Slider(x + 0.55f, y, 0.22f, 0f, 100f, (float)cfgAll.LogisticsRangeKm, "{0} km", 1, v => cfgAll.LogisticsRangeKm = Math.Round(v, 1)); y += row * 1.05f;
            // v39: baza poboczna — czeka, gdy połączona z główną
            Label(x, y, T("Baza poboczna dla (główna):", "Secondary base of (main):"), 0.7f);
            var found = (mainSources ?? new List<Ctx.GridEntry>()).Where(e => e.Id != g.GridId).ToList();
            var items = new List<string> { T("— brak (ta baza: samodzielna albo główna)", "— none (this base: standalone or main)") };
            int cur = 0;
            if (m.MainGridId != 0 || !string.IsNullOrEmpty(m.MainGridName))
            {
                int k = found.FindIndex(e => e.Id == m.MainGridId);
                if (k < 0) { items.Add(m.MainGridName + T("  (nie widać)", "  (not visible)")); cur = 1; }
                else cur = -(k + 1);
            }
            int offset = items.Count;
            if (cur < 0) cur = offset + (-cur - 1);
            items.AddRange(found.Select(e => e.Name + "  " + Fmt.Distance(e.Dist) + (e.Static ? "" : T("  (statek)", "  (ship)"))));
            Combo(x + 0.3f, y, 0.32f, items, cur, v =>
            {
                if (v == 0) { m.MainGridId = 0; m.MainGridName = ""; }
                else if (v >= offset) { var e = found[v - offset]; m.MainGridId = e.Id; m.MainGridName = e.Name; }
                RecreateControls(false);
            });
            Button(x + 0.675f, y, T("Szukaj", "Search"), () => { mainSources = Ctx.FindGrids(0); RecreateControls(false); }, 0.08f, 0.032f); y += row * 0.9f;
            Label(x + 0.035f, y, T("Połączona konektorem z główną: Logistyka tej bazy czeka (rafinerie same biorą rudę), a główna działa dalej.",
                                   "Connected to the main base: this base's Logistics waits (refineries pull ore themselves), the main one keeps running."), 0.6f); y += row;

            // --- sortowanie
            Check(x, y, T("Sortowanie do kontenerów ze słowem w nazwie", "Sort into containers with a keyword in the name"), m.Sort, v => m.Sort = v);
            Check(x + 0.5f, y, T("też z zadokowanych gridów", "also from docked grids"), m.Docked, v => m.Docked = v); y += row;
            Kw(x + 0.035f, y, T("Rudy", "Ores"), m.OreKw, v => m.OreKw = v);
            Kw(x + 0.28f, y, T("Sztabki", "Ingots"), m.IngotKw, v => m.IngotKw = v);
            Kw(x + 0.525f, y, T("Komponenty", "Components"), m.ComponentKw, v => m.ComponentKw = v); y += row;
            Kw(x + 0.035f, y, T("Narzędzia", "Tools"), m.ToolKw, v => m.ToolKw = v, 0.08f, 0.09f);
            Kw(x + 0.22f, y, T("Amunicja", "Ammo"), m.AmmoKw, v => m.AmmoKw = v, 0.08f, 0.09f);
            Kw(x + 0.405f, y, T("Butle", "Bottles"), m.BottleKw, v => m.BottleKw = v, 0.08f, 0.09f);
            Kw(x + 0.59f, y, T("Jedzenie", "Food"), m.FoodKw, v => m.FoodKw = v, 0.08f, 0.09f); y += row;
            Label(x + 0.035f, y, T("Pomijane bloki:", "Skipped blocks:"), 0.7f);
            TextBox(x + 0.17f, y, 0.16f, m.LockedKw, 300, v => m.LockedKw = v);
            Check(x + 0.35f, y, T("zadokowane: też inne bazy", "docked: other bases too"), m.DockedStations, v => m.DockedStations = v);   // v39
            Check(x + 0.6f, y, T("też jako magazyn", "also as storage"), m.DockedStorage, v => m.DockedStorage = v)   // v33.2
                .SetToolTip(T("Wyłączone: zadokowane statki i bazy są tylko rozładowywane.\nWłączone: ich kontenery ze słowem typu (Ores, Ingots...) przyjmują towar po zapełnieniu\nkontenerów tej bazy, a ich montażownie i zbiorniki też pracują.",
                              "Off: docked ships and bases are only unloaded.\nOn: their containers with a keyword (Ores, Ingots...) take items once this base's own\nare full, and their assemblers and tanks work too.")); y += row;

            // --- kontenery specjalne
            Check(x, y, T("Kontenery specjalne, słowo w nazwie:", "Special containers, keyword:"), m.Specials, v => m.Specials = v);
            TextBox(x + 0.38f, y, 0.12f, m.SpecialKw, 40, v => m.SpecialKw = v);
            Check(x + 0.53f, y, T("biorą z niższych [p]", "take from lower [p]"), m.SpecialSteal, v => m.SpecialSteal = v); y += row * 0.8f;
            Label(x + 0.035f, y, T("Jak u Isy: zawartość w CustomData (item=100, 100M, 100L, All), priorytet [p1] [pmax] [pmin] w nazwie.", "Like Isy: contents in CustomData (item=100, 100M, 100L, All), priority [p1] [pmax] [pmin] in the name."), 0.62f); y += row;

            // --- rafinerie
            Check(x, y, T("Rafinerie: podział rudy wg prędkości", "Refineries: split ore by speed"), m.Refineries, v => m.Refineries = v);
            // v87: przy skrypcie PB sztabki z rafinerii zbiera tylko on (pomiar uzysku); przełącznik dla wolnego PB
            Check(x + 0.45f, y, T("plugin też zbiera sztabki przy skrypcie PB", "plugin also collects ingots with PB script"), m.PluginIngots, v => m.PluginIngots = v); y += row * 0.8f;
            Label(x + 0.035f, y, T("Rafinerie dalej same pobierają rudę konwejerem; Logistyka ustala kolejność i wyrównuje. Skrypt PB (niżej) robi to 24/7 i liczy zlecenia.", "Refineries still pull ore themselves; Logistics sets the order and evens it out. The PB script (below) does it 24/7 and counts ore orders."), 0.56f); y += row * 0.8f;
            Label(x + 0.035f, y, T("Kolejność rud:", "Ore order:"), 0.7f);
            var tg0 = Magazyn.ParseTargets(m.OreTargets);
            var im0 = Magazyn.IngotModes(m);
            var mk0 = Magazyn.ParseTargets(m.OreTargetRatios);
            string order = string.IsNullOrWhiteSpace(m.OrePriority) ? T("(brak — po równo wg ilości)", "(none — by amount)")
                : string.Join(", ", m.OrePriority.Split(',').Select(z => z.Trim()).Where(z => z.Length > 0)
                    .Select(z => tg0.TryGetValue(z, out var lim) ? z + " " + (mk0.TryGetValue(z, out var r9) ? "+" + Fmt.Amount(lim * r9) : Fmt.Amount(lim)).Replace(" ", "") + (im0.Contains(z) ? T(" zapas", " stock") : "") : z));
            Button(x + 0.4f, y, order + "  ...", () => MyGuiSandbox.AddScreen(new OrePriorityScreen(m, g, () => RecreateControls(false))), 0.42f, 0.032f); y += row;

            // --- skrypt rafinerii 24/7
            Ctx here0 = Magazyn.GridCtx(g);   // v45: też grid w zasięgu, nie tylko ten, w którym siedzisz
            var spb = Magazyn.RefineryScript(here0);
            Label(x + 0.035f, y, T("Rafinerie 24/7 (skrypt PB): ", "Refineries 24/7 (PB script): ") +
                (here0 == null ? Ctx.NoLink : spb != null ? T("działa w ", "running in ") + ((Sandbox.ModAPI.Ingame.IMyTerminalBlock)spb).CustomName : T("brak", "none")), 0.66f);
            Button(0.25f, y, T("Wgraj / zaktualizuj skrypt", "Install / update script"), () =>
            {
                Ctx cc = Magazyn.GridCtx(g);
                installMsg = Magazyn.InstallScript(cc, M);
                RecreateControls(false);
            }, 0.24f, 0.032f); y += row * 0.8f;
            Label(x + 0.035f, y, string.IsNullOrEmpty(installMsg)
                ? T("Pracuje na serwerze także bez Ciebie (Nexus, offline). Wgrywa do PB z „Rafinerie” w nazwie albo do pustego PB.",
                    "Runs on the server without you too (Nexus, offline). Installs into a PB named \"Refineries\" or an empty PB.")
                : installMsg, 0.62f); y += row;

            // --- lód, uran
            Check(x, y, T("Lód do generatorów H2/O2, wypełnienie %:", "Ice into H2/O2 generators, fill %:"), m.Ice, v => m.Ice = v);
            Number(x + 0.45f, y, 0.08f, m.IceFillPct, v => m.IceFillPct = (int)Math.Max(5, Math.Min(100, v)));
            Check(x + 0.58f, y, T("napełniaj butle", "fill bottles"), m.FillBottles, v => m.FillBottles = v); y += row;
            Check(x, y, T("Uran do reaktorów: duże / małe:", "Uranium into reactors: large / small:"), m.Uranium, v => m.Uranium = v);
            Number(x + 0.45f, y, 0.08f, m.UraniumLarge, v => m.UraniumLarge = Math.Max(0, v));
            Number(x + 0.54f, y, 0.08f, m.UraniumSmall, v => m.UraniumSmall = Math.Max(0, v)); y += row;
            Check(x, y, T("Amunicja do broni (też statku), wypełnienie %:", "Ammo into weapons (docked too), fill %:"), m.AmmoWeapons, v => m.AmmoWeapons = v);
            Number(x + 0.45f, y, 0.08f, m.AmmoFillPct, v => m.AmmoFillPct = (int)Math.Max(5, Math.Min(100, v)));
            Check(x + 0.58f, y, T("% zapełnienia w nazwach", "fill % in names"), m.FillLevel, v => m.FillLevel = v); y += row;

            // --- autocrafting
            Check(x, y, T("Autocrafting wg limitów", "Autocrafting by limits"), m.Autocraft, v =>
            {
                m.Autocraft = v;
                if (v)
                    foreach (var w in g.Windows)
                        foreach (var e in w.Elements)
                            if (e.Kind == ElementKind.Autocrafting) e.FromPlugin = true;
            });
            int set = m.Quotas.Count(q => q.Amount > 0);
            Button(0.2f, y, T($"Limity autocraftingu... ({set})", $"Autocrafting limits... ({set})"), () => MyGuiSandbox.AddScreen(new QuotaScreen(g, () => RecreateControls(false))), 0.24f, 0.032f); y += row * 0.8f;
            Label(x + 0.035f, y, T("Nauka jak u Isy: \"!learn\" w nazwie montażowni + przedmiot w jej kolejce = nowy limit (\"!learnMany\" uczy dalej).",
                                   "Learning like Isy: \"!learn\" in an assembler name + item in its queue = new limit (\"!learnMany\" keeps learning)."), 0.62f); y += row * 0.9f;

            Label(x, y, T("Przeniesień na sekundę:", "Moves per second:"), 0.7f);
            Number(x + 0.2f, y, 0.08f, m.MovesPerSecond, v => m.MovesPerSecond = (int)Math.Max(2, Math.Min(120, v)));
            // v87: skrypt PB — dosypka od progu i tempo (lżej dla serwerów z limitem PB)
            Label(x + 0.32f, y, T("Skrypt PB: dosypka poniżej %", "PB script: refill below %"), 0.7f);
            Number(x + 0.56f, y, 0.06f, m.RefillPct, v => m.RefillPct = (int)Math.Max(5, Math.Min(95, v)));
            Label(x + 0.63f, y, T("tempo", "pace"), 0.7f);
            Number(x + 0.7f, y, 0.05f, m.ScriptTempo, v => m.ScriptTempo = (int)Math.Max(1, Math.Min(10, v))); y += row;

            // --- stan
            var mg = Magazyn.I;
            bool here = Plugin.ActiveProfile == g;
            if (!here && here0 != null)
            {
                // v45: ustawienia innego grida z daleka
                var lr = Label(x, y, T("Ustawiasz zdalnie. Skrypt PB rafinerii tego grida dostaje zmiany od razu po OK; sortowanie, lód, uran i autocrafting ruszą, gdy będziesz w tym gridzie (fotel albo zasięg).", "Remote settings. This grid's refinery PB script gets the changes right after OK; sorting, ice, uranium and autocrafting start when you are at this grid (seat or range)."), 0.58f);
                lr.ColorMask = new Vector4(0.55f, 0.85f, 1f, 1f); y += row * 0.75f;
            }
            Label(x, y, T("Stan: ", "State: ") + (!m.Enabled ? T("wyłączony", "off") : !here ? (here0 == null ? Ctx.NoLink : T("usiądź w tym gridzie, żeby ruszył", "sit in this grid to start it")) : mg.State)
                + "   " + T("przeniesienia: ", "moves: ") + mg.Moved + "   " + T("kolejka: ", "queued: ") + mg.Queued, 0.7f); y += row * 0.8f;
            if (!string.IsNullOrEmpty(mg.Warning)) { var l = Label(x, y, mg.Warning, 0.7f); l.ColorMask = new Vector4(1f, 0.35f, 0.35f, 1f); y += row * 0.8f; }
            if (mg.Unreachable.Count > 0)
            {
                var l2 = Label(x, y, T("Bez połączenia konwejerem (skąd » dokąd): ", "Not connected by conveyor (from » to): ") + string.Join(", ", mg.Unreachable.Take(5)), 0.64f);
                l2.ColorMask = new Vector4(1f, 0.6f, 0.3f, 1f); y += row * 0.7f;
            }
            foreach (var r in mg.Recent.Take(2)) { if (y > 0.482f) break; Label(x, y, r, 0.6f); y += row * 0.6f; }

            Button(0.31f, 0.455f, "OK", () => CloseScreen(false), 0.14f, 0.036f);   // v40: w rogu, nie zasłania stanu
        }

        void Kw(float x, float y, string label, string value, Action<string> set, float dx = 0.105f, float w = 0.115f)
        {
            Label(x, y, label + ":", 0.68f);
            TextBox(x + dx, y, w, value, 40, set);
        }

        protected override void OnClosed()
        {
            Plugin.Cfg?.Save();
            Plugin.Dirty = true;
            // v45: grid zdalny — ustawienia rafinerii od razu do jego skryptu PB
            if (Plugin.ActiveProfile != g)
                try
                {
                    var c = Magazyn.GridCtx(g);
                    if (c == null)
                        Sandbox.ModAPI.MyAPIGateway.Utilities?.ShowNotification(g.GridName + ": " + Ctx.NoLink + T(" — ustawienia zapisane tylko u Ciebie.", " - settings saved on your side only."), 3000);
                    else if (Magazyn.PushScriptConfig(c, M))
                        Sandbox.ModAPI.MyAPIGateway.Utilities?.ShowNotification(T("Ustawienia rafinerii wysłane do skryptu PB: ", "Refinery settings sent to the PB script: ") + g.GridName, 2500);
                }
                catch (Exception e) { Plugin.LogOnce("push", e); }
            try { onClose?.Invoke(); } catch { }
            base.OnClosed();
        }
    }

    // ====================================================================== kolejność rud w rafineriach

    internal class OrePriorityScreen : DialogBase
    {
        readonly MagazynCfg m;
        readonly GridProfile g;
        readonly Action onClose;
        readonly List<string> order;
        readonly Dictionary<string, double> tgt;            // v62: ilość dla rudy (0 / brak = bez zlecenia)
        readonly HashSet<string> ingMode;                   // v62: ilość = cel sztabek w bazie (inaczej kg rudy do przetopienia)
        Dictionary<string, double[]> jobs = new Dictionary<string, double[]>();   // postęp ze skryptu PB
        readonly Dictionary<string, double> make;           // v66: „dorobić”: ruda -> kg sztabek z 1 kg rudy (tgt trzyma wtedy kg rudy)
        Dictionary<string, ItemAmount> hereItems;   // v65: ruda w bazie (null = nie widać)
        bool hasScript;
        string msg = "";
        bool msgBad;
        List<GridProfile> calcs = new List<GridProfile>();   // v65: gridy, z których kalkulatora można wziąć braki
        int calcSel;
        int selAll = -1, selOrder = -1;

        public OrePriorityScreen(MagazynCfg m, GridProfile g, Action onClose) : base(new Vector2(0.96f, 0.96f))
        {
            this.m = m;
            this.g = g;
            this.onClose = onClose;
            order = (m.OrePriority ?? "").Split(',').Select(z => z.Trim()).Where(z => z.Length > 0).ToList();
            tgt = Magazyn.ParseTargets(m.OreTargets);
            ingMode = Magazyn.IngotModes(m);
            make = Magazyn.ParseTargets(m.OreTargetRatios);
            try
            {
                var c = g != null ? Magazyn.GridCtx(g) : null;
                var pb = c != null ? Magazyn.RefineryScript(c) : null;
                hasScript = pb != null;
                jobs = Magazyn.JobsFrom(pb);
                hereItems = c?.Items(false);
            }
            catch { }
            // v65: kalkulator może być w innej bazie niż ta, w której przetapiasz (np. limity w głównej)
            calcs = (Plugin.Cfg?.Grids ?? new List<GridProfile>()).Where(p => p?.Magazyn != null && (p == g || p.Magazyn.Quotas.Any(q => q.Amount > 0))).ToList();
            calcs = calcs.OrderBy(p => p == g ? 0 : 1).ThenBy(p => Magazyn.GridCtx(p) != null ? 0 : 1).ThenByDescending(p => p.Magazyn.Quotas.Count(q => q.Amount > 0)).ToList();
            calcSel = calcs.FindIndex(p => p.Magazyn.Quotas.Any(q => q.Amount > 0));
            if (calcSel < 0) calcSel = 0;
            EnabledBackgroundFade = true;
            RecreateControls(true);
        }

        static string CalcName(GridProfile p)
        {
            var c = Magazyn.GridCtx(p);
            int n = p.Magazyn.Quotas.Count(q => q.Amount > 0);
            return (c?.Grid?.CustomName ?? p.GridName) + T("  (limity: ", "  (limits: ") + n + ")" + (c == null ? "  " + Ctx.NoLink : "");
        }

        public override string GetFriendlyName() => "DaneHudOreOrder";

        /// <summary>Wszystkie rudy z definicji gry i modów (czytane na bieżąco, nic nie jest wpisane na stałe).</summary>
        static List<MyPhysicalItemDefinition> AllOres()
        {
            try
            {
                return MyDefinitionManager.Static.GetPhysicalItemDefinitions()
                    .Where(d => d != null && d.Public && d.Id.TypeId.ToString() == "MyObjectBuilder_Ore")
                    .OrderBy(d => d.DisplayNameText).ToList();
            }
            catch { return new List<MyPhysicalItemDefinition>(); }
        }

        static string Show(MyPhysicalItemDefinition d) => (d.DisplayNameText ?? d.Id.SubtypeName) + (d.DisplayNameText == d.Id.SubtypeName ? "" : "  (" + d.Id.SubtypeName + ")");

        MyGuiControlListbox List(float x, float y, IEnumerable<string> items, int sel, Action<int> onSel, Action<int> onDouble)
        {
            var lb = new MyGuiControlListbox(new Vector2(x, y), MyGuiControlListboxStyleEnum.Default)
            {
                OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
                VisibleRowsCount = 14,
                MultiSelect = false,
            };
            lb.Size = new Vector2(0.3f, lb.Size.Y);
            int i = 0;
            foreach (var t in items)
            {
                var it = new MyGuiControlListbox.Item(new System.Text.StringBuilder(t), t, null, i);
                lb.Add(it);
                if (i == sel) lb.SelectSingleItem(it);
                i++;
            }
            lb.ItemsSelected += l => { if (l.SelectedItems.Count > 0) onSel((int)l.SelectedItems[0].UserData); };
            lb.ItemDoubleClicked += l => { if (l.SelectedItems.Count > 0) onDouble((int)l.SelectedItems[0].UserData); };
            Controls.Add(lb);
            return lb;
        }

        public override void RecreateControls(bool constructor)
        {
            base.RecreateControls(constructor);
            AddCaption(T("Kolejność rud w rafineriach", "Ore order in refineries"));
            var all = AllOres();
            var free = all.Where(d => !order.Contains(d.Id.SubtypeName)).ToList();
            const float lx = -0.45f, rx = -0.11f, tx = 0.135f, mx = 0.27f, hx = 0.315f, top = -0.37f;
            Label(lx, top, T("Wszystkie rudy w grze:", "All ores in the game:"), 0.68f);
            Label(rx, top, T("Kolejność (pierwsza na górze):", "Order (first at the top):"), 0.68f);
            Label(tx, top, T("Ilość (kg)", "Amount (kg)"), 0.6f);
            Label(mx - 0.03f, top, T("czego", "of"), 0.6f);
            Label(hx, top, T("Postęp", "Progress"), 0.6f);
            List(lx, top + 0.025f, free.Select(Show), selAll, i => selAll = i, i => { selAll = i; Add(free); });

            // v62: kolejka jako wiersze: ruda (kliknij = zaznacz) | ilość | ruda/sztabki | postęp
            float step = order.Count > 12 ? 0.53f / order.Count : 0.044f;
            for (int i = 0; i < order.Count; i++)
            {
                int idx = i;
                string o = order[i];
                float y = top + 0.05f + i * step;
                var d = all.FirstOrDefault(z => z.Id.SubtypeName == o);
                string nm = (i + 1) + ". " + (d != null ? (d.DisplayNameText ?? o) : o);
                Button(rx + 0.115f, y, (i == selOrder ? "» " : "") + nm + (i == selOrder ? " «" : ""), () => { selOrder = idx; RecreateControls(false); }, 0.23f, Math.Min(0.038f, step * 0.9f));
                tgt.TryGetValue(o, out var lim);
                var st = Label(hx, y, "", 0.56f);
                ShowJob(st, o, lim);
                make.TryGetValue(o, out var rt);
                TextBox(tx, y, 0.095f, lim > 0 ? Fmt.Amount(rt > 0 ? lim * rt : lim).Replace(" ", "") : "0", 12, s =>
                {
                    if (!Fmt.TryParseAmount(s, out var v)) return;
                    if (v > 0 && make.TryGetValue(o, out var rr) && rr > 0) v = Math.Ceiling(v / rr);   // wpisane sztabki -> kg rudy
                    if (v > 0) tgt[o] = v; else tgt.Remove(o);
                    Store();
                    ShowJob(st, o, v);
                });
                Button(mx, y, make.ContainsKey(o) ? T("dorobić", "make") : ingMode.Contains(o) ? T("zapas", "stock") : T("ruda", "ore"), () =>
                {
                    // ruda -> dorobić -> zapas -> ruda; wpisana liczba zostaje ta sama
                    tgt.TryGetValue(o, out var cur);
                    if (make.TryGetValue(o, out var r0)) { if (cur > 0) tgt[o] = Math.Round(cur * r0); make.Remove(o); ingMode.Add(o); }
                    else if (ingMode.Remove(o)) { }
                    else
                    {
                        double r1 = RowBuilder.IngotPerOre(o, g != null ? Magazyn.GridCtx(g) : null);
                        if (r1 > 0) { make[o] = r1; if (cur > 0) tgt[o] = Math.Ceiling(cur / r1); }
                        else ingMode.Add(o);   // nie wiadomo, ile sztabek z rudy
                    }
                    Save();
                }, 0.075f, Math.Min(0.036f, step * 0.85f));
            }
            if (order.Count == 0) Label(rx, top + 0.05f, T("(pusta — rudy idą wg ilości)", "(empty — ores go by amount)"), 0.62f);

            const float by = 0.3f;
            Label(lx, by - 0.052f, T("Kalkulator z:", "Calculator of:"), 0.62f);
            if (calcs.Count > 0)
                Combo(lx + 0.11f, by - 0.052f, 0.3f, calcs.Select(CalcName).ToList(), calcSel, v => { calcSel = v; msg = ""; });
            Button(-0.39f, by, T("Dodaj »", "Add »"), () => Add(free), 0.11f);
            Button(-0.215f, by, T("Braki z kalkulatora", "Shortages from calculator"), Import, 0.2f);
            Button(-0.05f, by, T("W górę", "Up"), () => MoveSel(-1), 0.1f);
            Button(0.06f, by, T("W dół", "Down"), () => MoveSel(1), 0.1f);
            Button(0.17f, by, T("« Usuń", "« Remove"), Remove, 0.1f);
            Button(0.32f, by, T("Zlecenia od nowa", "Restart jobs"), () => { m.OreJobId++; jobs.Clear(); Plugin.Dirty = true; RecreateControls(false); }, 0.16f);
            Label(lx, by + 0.043f, T("Ilość: np. 62k, 750k, 7.5M. „ruda” = tyle kg rudy przetopić, „dorobić” = tyle sztabek wyprodukować, „zapas” = aż w bazie będzie tyle sztabek. 0 = aż skończy się ruda.",
                                    "Amount: e.g. 62k, 750k, 7.5M. \"ore\" = refine that many kg of ore, \"make\" = produce that many ingots, \"stock\" = until the base has that many ingots. 0 = until the ore runs out."), 0.55f);
            Label(lx, by + 0.069f, T("Rafinerie idą w dół listy: pozycja zrobiona albo bez rudy = następna, bez powrotu na górę. Zrobione spadają na koniec. Liczy skrypt PB (24/7).",
                                    "Refineries go down the list: position done or out of ore = next one, never back to the top. Done ones drop to the end. Counted by the PB script (24/7)."), 0.55f);
            Label(lx, by + 0.095f, T("„Braki z kalkulatora” = brakujące sztabki (kolumna „Brak”) wybranej bazy, po kolei, jako „dorobić” tutaj.", "\"Shortages from calculator\" = missing ingots (\"Missing\") of the chosen base, in order, as \"make\" here."), 0.55f);
            if (msg.Length > 0)
            {
                // długi komunikat w dwóch wierszach, nad przyciskiem OK
                string m1 = msg, m2 = "";
                if (m1.Length > 95) { int sp = m1.LastIndexOf(' ', 95); if (sp > 0) { m2 = m1.Substring(sp + 1); m1 = m1.Substring(0, sp); } }
                var mc = msgBad ? new Vector4(1f, 0.6f, 0.3f, 1f) : new Vector4(0.5f, 1f, 0.5f, 1f);
                Label(lx, by + 0.123f, m1, 0.66f).ColorMask = mc;
                if (m2.Length > 0) Label(lx, by + 0.149f, m2, 0.66f).ColorMask = mc;
            }
            Button(0.38f, 0.43f, "OK", () => CloseScreen(false), 0.12f, 0.04f);
        }

        // postęp zlecenia ze skryptu PB: zielone = gotowe, niebieskie = teraz przerabiane
        void ShowJob(MyGuiControlLabel l, string ore, double lim)
        {
            l.ColorMask = Vector4.One;
            if (lim <= 0) { l.Text = ""; return; }
            if (!hasScript) { l.Text = T("brak skryptu PB", "no PB script"); return; }
            bool im = ingMode.Contains(ore);
            double f = make.TryGetValue(ore, out var rf) && rf > 0 ? rf : 1;   // „dorobić”: skrypt liczy rudę, pokazujemy sztabki
            if (!jobs.TryGetValue(ore, out var j) || Math.Abs(j[0] - lim) > 0.5 || (j.Length > 3 && j[3] > 0) != im) { l.Text = T("nowe (ruszy po OK)", "new (starts after OK)"); return; }
            bool done = j[1] >= j[0];
            if (!done && j[2] <= 0 && hereItems != null && hereItems.Count > 0 && (!hereItems.TryGetValue("MyObjectBuilder_Ore/" + ore, out var oa) || oa.Amount < 1))
            {
                l.Text = Fmt.Amount(j[1] * f) + T("  brak rudy w bazie", "  no ore in base");
                l.ColorMask = new Vector4(1f, 0.6f, 0.3f, 1f);
                return;
            }
            l.Text = done ? T("gotowe ", "done ") + Fmt.Amount(j[1] * f)
                : Fmt.Amount(j[1] * f) + " (" + Math.Floor(100 * j[1] / Math.Max(1, j[0])).ToString("0", CultureInfo.InvariantCulture) + "%)" + (j[2] > 0 ? T(" teraz", " now") : "");
            l.ColorMask = done ? new Vector4(0.45f, 1f, 0.45f, 1f) : j[2] > 0 ? new Vector4(0.55f, 0.85f, 1f, 1f) : Vector4.One;
        }

        void Fail(string text) { msg = text; msgBad = true; RecreateControls(false); }

        // v65: brakujące sztabki z kalkulatora wybranej bazy -> zlecenia na górze kolejki, w kolejności kalkulatora
        void Import()
        {
            try
            {
                var here = g != null ? Magazyn.GridCtx(g) : null;
                if (here == null) { Fail(T("Brak połączenia antenowego z tym gridem — nie widać jego rafinerii.", "No antenna link to this grid — its refineries are not visible.")); return; }
                if (calcSel < 0 || calcSel >= calcs.Count) { Fail(T("Żadna baza nie ma limitów autocraftingu.", "No base has autocrafting limits.")); return; }
                var sp = calcs[calcSel];
                var c = Magazyn.GridCtx(sp);
                if (c == null) { Fail(T("Brak połączenia antenowego z wybraną bazą — nie widać jej zapasów.", "No antenna link to the chosen base — its stock is not visible.")); return; }
                string name = c.Grid?.CustomName ?? sp.GridName;
                var el = sp.Windows.SelectMany(w => w.Elements).FirstOrDefault(e => e.Kind == ElementKind.ProductionCalc)
                      ?? new ElementCfg { Kind = ElementKind.ProductionCalc, Filter = "*", FromPlugin = true, Text = "Autocrafting" };
                var unknown = new List<string>();
                var needs = RowBuilder.ProductionNeeds(el, c, here, unknown);
                if (needs == null) { Fail(name + T(": brak limitów autocraftingu. Wybierz inną bazę w „Kalkulator z”.", ": no autocrafting limits. Choose another base in \"Calculator of\".")); return; }
                string unk = unknown.Count > 0 ? T("; rafinerie tutaj nie robią: ", "; refineries here can't make: ") + string.Join(", ", unknown.Select(Fmt.Symbol)) : "";
                if (needs.Count == 0)
                {
                    if (unknown.Count > 0) Fail(name + T(": brakuje tylko sztabek, których nie zrobią rafinerie tutaj: ", ": only ingots these refineries can't make are missing: ") + string.Join(", ", unknown.Select(Fmt.Symbol)));
                    else { msg = name + T(": sztabek nie brakuje.", ": no ingots missing."); msgBad = false; RecreateControls(false); }
                    return;
                }
                bool empty = !c.Items(false).Values.Any(i => i.Amount > 0);
                var hereAll = here.Items(false);
                tgt.Clear();
                ingMode.Clear();
                make.Clear();
                var front = new List<string>();
                foreach (var n in needs)
                {
                    if (front.Contains(n.Ore)) continue;
                    if (n.OreKg < 1) continue;
                    tgt[n.Ore] = Math.Ceiling(n.OreKg);        // skrypt PB liczy przetopioną rudę…
                    make[n.Ore] = n.Missing / n.OreKg;         // …a okno pokazuje sztabki: dokładnie kolumna „Brak”
                    front.Add(n.Ore);
                }
                order.RemoveAll(front.Contains);
                order.InsertRange(0, front);
                selOrder = -1;
                m.OreJobId++;
                jobs.Clear();
                var noOre = front.Where(o => !hereAll.TryGetValue("MyObjectBuilder_Ore/" + o, out var oa) || oa.Amount < 1).ToList();
                msg = T("Braki z ", "Shortages of ") + name + ": " + string.Join(", ", needs.Select(n => Fmt.Symbol(n.Ingot) + " " + Fmt.Amount(n.Missing)))
                    + (noOre.Count > 0 ? T("; tu nie ma rudy: ", "; no ore here: ") + string.Join(", ", noOre.Select(Fmt.Symbol)) : "") + unk
                    + (empty ? T("; UWAGA: gra nie pokazuje zapasów tej bazy, braki mogą być zawyżone", "; NOTE: the game shows no stock of that base, shortages may be too high") : "");
                msgBad = empty || noOre.Count > 0 || unknown.Count > 0;
                Save();
            }
            catch (Exception e) { Plugin.LogOnce("calcimport", e); Fail(T("Nie wyszło: ", "Failed: ") + e.Message); }
        }

        void Store()
        {
            m.OreTargets = Magazyn.TargetsText(order.Where(z => tgt.ContainsKey(z)).Select(z => new KeyValuePair<string, double>(z, tgt[z])));
            m.OreTargetRatios = string.Join(", ", order.Where(z => make.ContainsKey(z)).Select(z => z + "=" + make[z].ToString("R", CultureInfo.InvariantCulture)));
            m.OreTargetIngots = string.Join(", ", order.Where(z => ingMode.Contains(z)));
            Plugin.Dirty = true;
        }

        void Add(List<MyPhysicalItemDefinition> free)
        {
            if (selAll < 0 || selAll >= free.Count) return;
            order.Add(free[selAll].Id.SubtypeName);
            selAll = Math.Min(selAll, free.Count - 2);
            selOrder = order.Count - 1;
            Save();
        }

        void Remove()
        {
            if (selOrder < 0 || selOrder >= order.Count) return;
            tgt.Remove(order[selOrder]);
            ingMode.Remove(order[selOrder]);
            make.Remove(order[selOrder]);
            order.RemoveAt(selOrder);
            selOrder = Math.Min(selOrder, order.Count - 1);
            Save();
        }

        void MoveSel(int d)
        {
            int j = selOrder + d;
            if (selOrder < 0 || selOrder >= order.Count || j < 0 || j >= order.Count) return;
            var t = order[selOrder]; order[selOrder] = order[j]; order[j] = t;
            selOrder = j;
            Save();
        }

        void Save()
        {
            m.OrePriority = string.Join(", ", order);
            Store();
            RecreateControls(false);
        }

        protected override void OnClosed()
        {
            Plugin.Cfg?.Save();
            try { onClose?.Invoke(); } catch { }
            base.OnClosed();
        }
    }

    // ====================================================================== limity autocraftingu

    internal class QuotaScreen : DialogBase
    {
        readonly GridProfile g;
        readonly Action onClose;
        static int cat = 0;
        static bool onlySet = false;
        static readonly ItemCat[] Cats = { ItemCat.Component, ItemCat.Tool, ItemCat.Ammo, ItemCat.Bottle, ItemCat.Ingot, ItemCat.Consumable, ItemCat.Other, ItemCat.All };
        Dictionary<string, ItemAmount> have;
        string info = "";

        public QuotaScreen(GridProfile g, Action onClose) : base(new Vector2(0.84f, 0.95f))
        {
            this.g = g;
            this.onClose = onClose;
            EnabledBackgroundFade = true;
            try { have = Magazyn.GridCtx(g)?.Items(false); } catch { }   // v45: też grid zdalny
            RecreateControls(true);
        }

        public override string GetFriendlyName() => "DaneHudQuota";

        static string NameOf(MyPhysicalItemDefinition d) => d.DisplayNameText ?? d.Id.SubtypeName;

        List<MyPhysicalItemDefinition> Defs(bool filterSet, int? catIdx = null)
        {
            var c = Cats[Math.Max(0, Math.Min(Cats.Length - 1, catIdx ?? cat))];
            var m = g.Magazyn;
            var list = new List<MyPhysicalItemDefinition>();
            try
            {
                foreach (var d in MyDefinitionManager.Static.GetPhysicalItemDefinitions())
                {
                    if (d == null || !d.Public) continue;
                    if (c != ItemCat.All && Ctx.CatOf(d.Id.TypeId.ToString()) != c) continue;
                    if (Magazyn.BlueprintFor(d.Id) == null) continue;
                    if (filterSet)
                    {
                        string key = d.Id.ToString();
                        var q = m.Quotas.FirstOrDefault(z => z.Id == key);
                        if (q == null || (q.Amount <= 0 && !q.Hide && !q.Priority)) continue;
                    }
                    list.Add(d);
                }
            }
            catch { }
            var order = m.OrderMap();
            return list.OrderBy(d => order.TryGetValue(d.Id.ToString(), out var r) ? r : int.MaxValue)
                       .ThenBy(NameOf, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Przesuwa przedmiot o jedno miejsce wśród widocznych (dir -1 = w górę). Zapisuje pełną kolejność wszystkich przedmiotów.</summary>
        void MoveItem(List<MyPhysicalItemDefinition> shown, int index, int dir) => MoveTo(shown, index, index + dir);

        /// <summary>Przesuwa przedmiot na miejsce innego z widocznych (0 = na samą górę, Count-1 = na sam dół).</summary>
        void MoveTo(List<MyPhysicalItemDefinition> shown, int index, int other)
        {
            if (other < 0 || other >= shown.Count || other == index) return;
            var m = g.Magazyn;
            int keep = cat; cat = Cats.Length - 1;              // pełna lista (Wszystko) w obecnej kolejności
            var all = Defs(false).Select(d => d.Id.ToString()).ToList();
            cat = keep;
            foreach (var k in m.AutoOrder) if (!all.Contains(k)) all.Add(k);   // przedmioty spoza obecnych definicji zostają
            string a = shown[index].Id.ToString(), b = shown[other].Id.ToString();
            int ia = all.IndexOf(a), ib = all.IndexOf(b);
            if (ia < 0 || ib < 0) return;
            all.RemoveAt(ia);
            ib = all.IndexOf(b);
            all.Insert(other < index ? ib : ib + 1, a);
            m.AutoOrder = all;
            Plugin.Dirty = true;
            scroll = panelRef?.ScrollbarVPosition ?? 0;
            RecreateControls(false);
        }

        float scroll;
        MyGuiControlScrollablePanel panelRef;

        /// <summary>Wpis limitu (tworzy go, gdy trzeba); pusty wpis bez flag znika.</summary>
        Quota Get(string key, bool create)
        {
            var m = g.Magazyn;
            var q = m.Quotas.FirstOrDefault(z => z.Id == key);
            if (q == null && create) m.Quotas.Add(q = new Quota { Id = key });
            return q;
        }

        void Tidy(string key)
        {
            var q = Get(key, false);
            if (q != null && q.Amount <= 0 && !q.Hide && !q.Priority) g.Magazyn.Quotas.Remove(q);
            Plugin.Dirty = true;
        }

        public override void RecreateControls(bool constructor)
        {
            base.RecreateControls(constructor);
            var m = g.Magazyn;
            AddCaption(T("Limity autocraftingu: ", "Autocrafting limits: ") + g.GridName);
            Label(-0.39f, -0.39f, T("Rodzaj:", "Kind:"), 0.72f);
            Combo(-0.31f, -0.39f, 0.22f, Cats.Select(ElementCfg.CatName).ToList(), cat, v => { cat = v; RecreateControls(false); });
            Button(0.07f, -0.39f, T("Importuj z LCD Isy", "Import from Isy's LCD"), () =>
            {
                Ctx c = Magazyn.GridCtx(g);
                if (c == null) { info = T("Brak połączenia antenowego z gridem z LCD Isy.", "No antenna link to the grid with Isy's LCD."); RecreateControls(false); return; }
                int n = Magazyn.ImportFromIsy(c, m, "Autocrafting", out int unknown);
                info = n == 0 ? T("Nie znaleziono LCD „Autocrafting” albo jest pusty.", "No \"Autocrafting\" LCD found, or it is empty.")
                              : T($"Wczytano {n} limitów", $"Imported {n} limits") + (unknown > 0 ? T($", nierozpoznane: {unknown}", $", unrecognized: {unknown}") : "");
                Plugin.Dirty = true;
                RecreateControls(false);
            }, 0.2f);
            Button(0.285f, -0.39f, T("Wyzeruj ten rodzaj", "Clear this kind"), () =>
            {
                var keys = new HashSet<string>(Defs(false).Select(d => d.Id.ToString()));
                m.Quotas.RemoveAll(q => keys.Contains(q.Id));
                Plugin.Dirty = true;
                RecreateControls(false);
            }, 0.19f);
            Check(-0.39f, -0.345f, T("Tylko z limitem", "Only with a limit"), onlySet, v => { onlySet = v; RecreateControls(false); });
            Label(-0.15f, -0.345f, string.IsNullOrEmpty(info)
                ? T("Limit = ile ma być (puste = 0). ^^ ^ v vv = kolejność na HUD.", "Limit = how many (empty = 0). ^^ ^ v vv = HUD order.")
                : info, 0.62f);

            // kolumny (przesunięcia od lewej krawędzi wiersza)
            const float oHave = 0.325f, oQueue = 0.405f, oLimit = 0.42f, oPrio = 0.523f, oHide = 0.568f, oTop = 0.61f, oUp = 0.643f, oDown = 0.676f, oBottom = 0.709f;
            const float hx = -0.375f, hy = -0.3f;
            Label(hx, hy, T("Przedmiot", "Item"), 0.64f);
            HeadRight(hx + oHave, hy, T("Jest", "Have"));
            HeadRight(hx + oQueue, hy, T("W kolejce", "Queued"));
            Label(hx + oLimit, hy, T("Limit", "Limit"), 0.64f);
            Label(hx + oPrio - 0.012f, hy, T("Prio.", "Prio."), 0.64f);
            Label(hx + oHide - 0.012f, hy, T("Ukryj", "Hide"), 0.64f);
            Button(hx + oUp + 0.031f, hy, "A-Z", () =>
            {
                g.Magazyn.AutoOrder.Clear();
                Plugin.Dirty = true;
                info = T("Kolejność: alfabetycznie.", "Order: alphabetical.");
                RecreateControls(false);
            }, 0.06f, 0.032f);

            var defs = Defs(onlySet);
            // v80: limity spoza listy — przedmioty z !learn, których lista nie pokazuje, oraz przedmioty z usuniętych modów
            var listed = new HashSet<string>(Defs(false, Cats.Length - 1).Select(d => d.Id.ToString()));
            var curCat = Cats[Math.Max(0, Math.Min(Cats.Length - 1, cat))];
            var extraKnown = new List<(Quota q, MyDefinitionId id)>();
            var extraGone = new List<(Quota q, MyDefinitionId id)>();
            foreach (var q in m.Quotas.ToList())
            {
                if (q == null || listed.Contains(q.Id) || !MyDefinitionId.TryParse(q.Id, out var qid)) continue;
                bool exists = Ctx.ItemExists(qid);
                var qc = exists ? Ctx.CatOf(qid) : Ctx.CatOf(qid.TypeId.ToString());
                if (curCat != ItemCat.All && qc != curCat) continue;
                if (exists) { if (q.Amount > 0 || q.Priority || q.Hide) extraKnown.Add((q, qid)); }
                else if (q.Amount > 0 || q.Priority) extraGone.Add((q, qid));
            }
            int goneAll = m.Quotas.Count(q => q != null && MyDefinitionId.TryParse(q.Id, out var gid) && !Ctx.ItemExists(gid));
            extraKnown = extraKnown.OrderBy(x => Ctx.ItemName(x.id), StringComparer.CurrentCultureIgnoreCase).ToList();
            extraGone = extraGone.OrderBy(x => x.id.SubtypeName, StringComparer.CurrentCultureIgnoreCase).ToList();
            int extraRows = (extraKnown.Count > 0 ? extraKnown.Count + 1 : 0) + (extraGone.Count > 0 || goneAll > 0 ? extraGone.Count + 1 : 0);

            const float width = 0.78f, itemRow = 0.038f;
            float visibleH = 0.66f;
            float contentH = Math.Max(visibleH, (defs.Count + extraRows) * itemRow + 0.01f);
            float pw = width - 0.02f;
            var parent = new MyGuiControlParent { Size = new Vector2(pw, contentH) };
            var inv = CultureInfo.InvariantCulture;
            Dictionary<string, double> queued = Plugin.ActiveProfile == g ? Magazyn.I.QueuedNow : null;
            float x0 = -pw / 2f + 0.01f;
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                var key = d.Id.ToString();
                float yy = -contentH / 2f + itemRow / 2f + 0.005f + i * itemRow;
                var q = Get(key, false);
                double hv = 0;
                if (have != null && have.TryGetValue(key, out var h)) hv = h?.Amount ?? 0;
                bool low = q != null && q.Amount > 0 && hv < q.Amount;
                string name = NameOf(d);
                if (name.Length > 28) name = name.Substring(0, 27) + "…";
                int idx = i;
                parent.Controls.Add(new MyGuiControlButton(position: new Vector2(x0 + oTop, yy), visualStyle: MyGuiControlButtonStyleEnum.Rectangular,
                    size: new Vector2(0.03f, 0.03f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    text: new System.Text.StringBuilder("^^"), textScale: 0.62f, onButtonClick: _ => MoveTo(defs, idx, 0),
                    toolTip: T("Na samą górę listy HUD", "To the top of the HUD list")) { Enabled = i > 0 });
                parent.Controls.Add(new MyGuiControlButton(position: new Vector2(x0 + oBottom, yy), visualStyle: MyGuiControlButtonStyleEnum.Rectangular,
                    size: new Vector2(0.03f, 0.03f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    text: new System.Text.StringBuilder("vv"), textScale: 0.62f, onButtonClick: _ => MoveTo(defs, idx, defs.Count - 1),
                    toolTip: T("Na sam dół listy HUD", "To the bottom of the HUD list")) { Enabled = i < defs.Count - 1 });
                parent.Controls.Add(new MyGuiControlButton(position: new Vector2(x0 + oUp, yy), visualStyle: MyGuiControlButtonStyleEnum.Rectangular,
                    size: new Vector2(0.03f, 0.03f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    text: new System.Text.StringBuilder("^"), textScale: 0.7f, onButtonClick: _ => MoveItem(defs, idx, -1),
                    toolTip: T("W górę na liście HUD", "Up on the HUD list")) { Enabled = i > 0 });
                parent.Controls.Add(new MyGuiControlButton(position: new Vector2(x0 + oDown, yy), visualStyle: MyGuiControlButtonStyleEnum.Rectangular,
                    size: new Vector2(0.03f, 0.03f), originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    text: new System.Text.StringBuilder("v"), textScale: 0.7f, onButtonClick: _ => MoveItem(defs, idx, 1),
                    toolTip: T("W dół na liście HUD", "Down on the HUD list")) { Enabled = i < defs.Count - 1 });
                parent.Controls.Add(new MyGuiControlLabel
                {
                    Position = new Vector2(x0, yy), Text = name, TextScale = 0.62f,
                    ColorMask = q != null && q.Hide ? new Vector4(0.6f, 0.6f, 0.6f, 1f) : Vector4.One,
                    OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                });
                if (have != null)
                    parent.Controls.Add(new MyGuiControlLabel
                    {
                        Position = new Vector2(x0 + oHave, yy), Text = Fmt.Amount(hv), TextScale = 0.6f,
                        ColorMask = low ? new Vector4(1f, 0.55f, 0.35f, 1f) : Vector4.One,
                        OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER,
                    });
                if (queued != null && queued.TryGetValue(key, out var qv) && qv > 0)
                    parent.Controls.Add(new MyGuiControlLabel
                    {
                        Position = new Vector2(x0 + oQueue, yy), Text = "+" + Fmt.Amount(qv), TextScale = 0.6f,
                        OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER,
                    });
                var tb = new MyGuiControlTextbox(new Vector2(x0 + oLimit, yy), q != null && q.Amount > 0 ? q.Amount.ToString("0.##", inv) : "", 12)
                {
                    OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                };
                tb.Size = new Vector2(0.09f, tb.Size.Y);
                tb.TextChanged += t =>
                {
                    double.TryParse((t.Text ?? "").Replace(',', '.').Trim(), NumberStyles.Float, inv, out var v);
                    Get(key, true).Amount = Math.Max(0, v);
                    Tidy(key);
                };
                parent.Controls.Add(tb);
                var cp = new MyGuiControlCheckbox(new Vector2(x0 + oPrio, yy), null, T("Zawsze pierwszy w kolejce (P u Isy)", "Always first in the queue (Isy's P)"),
                    q != null && q.Priority, MyGuiControlCheckboxStyleEnum.Default, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
                cp.IsCheckedChanged += cb => { Get(key, true).Priority = cb.IsChecked; Tidy(key); };
                parent.Controls.Add(cp);
                var ch = new MyGuiControlCheckbox(new Vector2(x0 + oHide, yy), null, T("Limit działa, ale nie pokazuj na HUD (H u Isy)", "Limit works but hide from the HUD (Isy's H)"),
                    q != null && q.Hide, MyGuiControlCheckboxStyleEnum.Default, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
                ch.IsCheckedChanged += cb => { Get(key, true).Hide = cb.IsChecked; Tidy(key); };
                parent.Controls.Add(ch);
            }

            // v80: sekcje „Inne limity” i „Z usuniętych modów”
            int row = defs.Count;
            Func<int, float> rowY = r => -contentH / 2f + itemRow / 2f + 0.005f + r * itemRow;
            Action<float, string, Vector4> sectionLabel = (yy, text, color) => parent.Controls.Add(new MyGuiControlLabel
            {
                Position = new Vector2(x0, yy), Text = text, TextScale = 0.62f, ColorMask = color,
                OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
            });
            Action<float, string> deleteButton = (yy, key) => parent.Controls.Add(new MyGuiControlButton(position: new Vector2(x0 + oTop, yy),
                visualStyle: MyGuiControlButtonStyleEnum.Rectangular, size: new Vector2(0.129f, 0.03f),
                originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                text: new System.Text.StringBuilder(T("Usuń limit", "Delete limit")), textScale: 0.62f,
                onButtonClick: _ =>
                {
                    m.Quotas.RemoveAll(z => z.Id == key);
                    m.AutoOrder.Remove(key);
                    Plugin.Dirty = true;
                    scroll = panelRef?.ScrollbarVPosition ?? 0;
                    RecreateControls(false);
                }));

            if (extraKnown.Count > 0)
            {
                sectionLabel(rowY(row++), T("— Inne limity (spoza listy, np. z !learn) —", "— Other limits (not on the list, e.g. from !learn) —"), new Vector4(0.6f, 0.85f, 1f, 1f));
                foreach (var (q, qid) in extraKnown)
                {
                    float yy = rowY(row++);
                    string key = q.Id;
                    double hv = 0;
                    if (have != null && have.TryGetValue(key, out var h)) hv = h?.Amount ?? 0;
                    string name = Ctx.ItemName(qid);
                    if (name.Length > 28) name = name.Substring(0, 27) + "…";
                    sectionLabel(yy, name, q.Hide ? new Vector4(0.6f, 0.6f, 0.6f, 1f) : Vector4.One);
                    if (have != null)
                        parent.Controls.Add(new MyGuiControlLabel
                        {
                            Position = new Vector2(x0 + oHave, yy), Text = Fmt.Amount(hv), TextScale = 0.6f,
                            ColorMask = q.Amount > 0 && hv < q.Amount ? new Vector4(1f, 0.55f, 0.35f, 1f) : Vector4.One,
                            OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER,
                        });
                    if (queued != null && queued.TryGetValue(key, out var qv) && qv > 0)
                        parent.Controls.Add(new MyGuiControlLabel
                        {
                            Position = new Vector2(x0 + oQueue, yy), Text = "+" + Fmt.Amount(qv), TextScale = 0.6f,
                            OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER,
                        });
                    var tb = new MyGuiControlTextbox(new Vector2(x0 + oLimit, yy), q.Amount > 0 ? q.Amount.ToString("0.##", inv) : "", 12)
                    {
                        OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    };
                    tb.Size = new Vector2(0.09f, tb.Size.Y);
                    tb.TextChanged += t =>
                    {
                        double.TryParse((t.Text ?? "").Replace(',', '.').Trim(), NumberStyles.Float, inv, out var v);
                        Get(key, true).Amount = Math.Max(0, v);
                        Plugin.Dirty = true;   // bez Tidy: wpis zostaje na liście do końca edycji
                    };
                    parent.Controls.Add(tb);
                    var cp = new MyGuiControlCheckbox(new Vector2(x0 + oPrio, yy), null, T("Zawsze pierwszy w kolejce (P u Isy)", "Always first in the queue (Isy's P)"),
                        q.Priority, MyGuiControlCheckboxStyleEnum.Default, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
                    cp.IsCheckedChanged += cb => { Get(key, true).Priority = cb.IsChecked; Plugin.Dirty = true; };
                    parent.Controls.Add(cp);
                    var ch = new MyGuiControlCheckbox(new Vector2(x0 + oHide, yy), null, T("Limit działa, ale nie pokazuj na HUD (H u Isy)", "Limit works but hide from the HUD (Isy's H)"),
                        q.Hide, MyGuiControlCheckboxStyleEnum.Default, MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER);
                    ch.IsCheckedChanged += cb => { Get(key, true).Hide = cb.IsChecked; Plugin.Dirty = true; };
                    parent.Controls.Add(ch);
                    deleteButton(yy, key);
                }
            }

            if (extraGone.Count > 0 || goneAll > 0)
            {
                float hy2 = rowY(row++);
                sectionLabel(hy2, T($"— Z usuniętych modów (gra ich nie zna, nie działają): {goneAll} —", $"— From removed mods (unknown to the game, inactive): {goneAll} —"), new Vector4(1f, 0.55f, 0.35f, 1f));
                parent.Controls.Add(new MyGuiControlButton(position: new Vector2(x0 + oTop, hy2),
                    visualStyle: MyGuiControlButtonStyleEnum.Rectangular, size: new Vector2(0.129f, 0.03f),
                    originAlign: MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    text: new System.Text.StringBuilder(T("Usuń wszystkie", "Delete all")), textScale: 0.62f,
                    toolTip: T("Usuwa wszystkie wpisy przedmiotów z usuniętych modów (też ukryte, we wszystkich rodzajach)", "Deletes every entry for items from removed mods (hidden ones too, all kinds)"),
                    onButtonClick: _ =>
                    {
                        var gone = new HashSet<string>(m.Quotas.Where(z => z != null && MyDefinitionId.TryParse(z.Id, out var zid) && !Ctx.ItemExists(zid)).Select(z => z.Id));
                        m.Quotas.RemoveAll(z => gone.Contains(z.Id));
                        m.AutoOrder.RemoveAll(k => gone.Contains(k));
                        info = T($"Usunięto wpisów z usuniętych modów: {gone.Count}", $"Deleted entries from removed mods: {gone.Count}");
                        Plugin.Dirty = true;
                        RecreateControls(false);
                    }));
                foreach (var (q, qid) in extraGone)
                {
                    float yy = rowY(row++);
                    sectionLabel(yy, qid.SubtypeName.Length > 28 ? qid.SubtypeName.Substring(0, 27) + "…" : qid.SubtypeName, new Vector4(0.6f, 0.6f, 0.6f, 1f));
                    parent.Controls.Add(new MyGuiControlLabel
                    {
                        Position = new Vector2(x0 + oLimit, yy), TextScale = 0.6f, ColorMask = new Vector4(0.6f, 0.6f, 0.6f, 1f),
                        Text = q.Amount.ToString("0.##", inv),
                        OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                    });
                    deleteButton(yy, q.Id);
                }
            }

            if (defs.Count == 0 && extraRows == 0)
                parent.Controls.Add(new MyGuiControlLabel
                {
                    Position = new Vector2(x0, -contentH / 2f + 0.03f), TextScale = 0.65f,
                    Text = onlySet ? T("Brak limitów w tym rodzaju.", "No limits of this kind.") : T("(pusto)", "(empty)"),
                    OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_CENTER,
                });
            var panel = new MyGuiControlScrollablePanel(parent)
            {
                Position = new Vector2(-0.39f, -0.28f),
                Size = new Vector2(width, visibleH),
                OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP,
                ScrollbarVEnabled = true,
                BackgroundTexture = MyGuiConstants.TEXTURE_SCROLLABLE_LIST,
                ScrolledAreaPadding = new MyGuiBorderThickness(0.005f),
            };
            Controls.Add(panel);
            panelRef = panel;
            if (scroll > 0) { try { panel.ScrollbarVPosition = scroll; } catch { } scroll = 0; }
            Button(-0.27f, 0.43f, T("Ukryj wszystkie", "Hide all"), () => SetHideAll(defs, true), 0.2f, 0.048f);
            Button(0f, 0.43f, "OK", () => CloseScreen(false), 0.18f, 0.048f);
            Button(0.27f, 0.43f, T("Pokaż wszystkie", "Show all"), () => SetHideAll(defs, false), 0.2f, 0.048f);
        }

        /// <summary>Ukryj / pokaż na HUD wszystko z widocznej listy (wybrany rodzaj i filtr). Limity działają dalej.</summary>
        void SetHideAll(List<MyPhysicalItemDefinition> shown, bool hide)
        {
            foreach (var d in shown)
            {
                string key = d.Id.ToString();
                if (hide) Get(key, true).Hide = true;
                else { var q = Get(key, false); if (q != null) q.Hide = false; }
                Tidy(key);
            }
            info = hide ? T($"Ukryto na HUD: {shown.Count}", $"Hidden on HUD: {shown.Count}") : T($"Pokazano na HUD: {shown.Count}", $"Shown on HUD: {shown.Count}");
            scroll = panelRef?.ScrollbarVPosition ?? 0;
            RecreateControls(false);
        }

        void HeadRight(float x, float y, string text)
        {
            Controls.Add(new MyGuiControlLabel
            {
                Position = new Vector2(x, y), Text = text, TextScale = 0.64f,
                OriginAlign = MyGuiDrawAlignEnum.HORISONTAL_RIGHT_AND_VERTICAL_CENTER,
            });
        }

        protected override void OnClosed()
        {
            Plugin.Cfg?.Save();
            Plugin.Dirty = true;
            try { onClose?.Invoke(); } catch { }
            base.OnClosed();
        }
    }
}
