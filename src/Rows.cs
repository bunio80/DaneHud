using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Sandbox.Game.Entities;
using VRageMath;
using Ing = Sandbox.ModAPI.Ingame;

namespace DaneHud
{
    internal enum RowKind { Text, Pair, Bar, Space, Cols }

    internal struct Row
    {
        public RowKind Kind;
        public string Left, Right;
        public Color LeftColor, RightColor, BarColor;
        public float Fraction;
        public string[] Cols;
        public float First;                      // RowKind.Cols: szerokość 1. kolumny (część okna, 0 = domyślna)                    // RowKind.Cols: 1. kolumna do lewej, reszta do prawej w równych kolumnach
        public bool Center, AlignRight;
        public string Prefix;                    // v87: RowKind.Cols — początek 1. kolumny we własnym kolorze (symbol aktywnej rudy)
        public Color PrefixColor;
    }

    /// <summary>Zamienia elementy okna na wiersze do narysowania.</summary>
    internal class RowBuilder
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        readonly List<Row> rows = new List<Row>();
        readonly Color text, value, bar, warn, title, good;

        readonly WindowCfg win;
        // v40: wygładzanie (~15 s), żeby czas baterii i paliwa nie skakał
        static readonly Dictionary<long, double> emaBatt = new Dictionary<long, double>(), emaFuel = new Dictionary<long, double>();
        static double Ema(Dictionary<long, double> d, long id, double v)
        {
            double o;
            if (!d.TryGetValue(id, out o)) o = v; else o += (v - o) * 0.04;
            d[id] = o;
            return o;
        }

        RowBuilder(WindowCfg w)
        {
            win = w;
            text = WindowCfg.ParseColor(w.TextColor, Color.White);
            value = WindowCfg.ParseColor(w.ValueColor, Color.White);
            bar = WindowCfg.ParseColor(w.BarColor, Color.White);
            warn = WindowCfg.ParseColor(w.WarnColor, new Color(255, 64, 64));
            title = WindowCfg.ParseColor(w.TitleColor, Color.White);
            good = value;
        }

        static string T(string pl, string en) => L.T(pl, en);

        void Text(string s, Color c, bool center = false, bool right = false) =>
            rows.Add(new Row { Kind = RowKind.Text, Left = s, LeftColor = c, Center = center, AlignRight = right });
        void Pair(string l, string r) => Pair(l, r, value);
        void Pair(string l, string r, Color rc) => rows.Add(new Row { Kind = RowKind.Pair, Left = l, Right = r, LeftColor = text, RightColor = rc });
        void Bar(double f, Color? c = null)
        {
            float v = double.IsNaN(f) || double.IsInfinity(f) ? 0f : (float)f;
            rows.Add(new Row { Kind = RowKind.Bar, Fraction = Math.Max(0f, Math.Min(1f, v)), Right = Fmt.Pct(v), BarColor = c ?? bar, RightColor = value });
        }
        void Space() => rows.Add(new Row { Kind = RowKind.Space });
        void Cols(Color first, Color rest, params string[] cols) => ColsW(0f, first, rest, cols);
        void ColsW(float firstW, Color first, Color rest, params string[] cols) => rows.Add(new Row { Kind = RowKind.Cols, Cols = cols, First = firstW, LeftColor = first, RightColor = rest });

        /// <summary>Linia "klucz: wartość" do prawej albo cały tekst.</summary>
        void Line(string line, bool align, Color c)
        {
            int k = line.IndexOf(':');
            if (align && k > 0 && k < line.Length - 1 && line.Substring(k + 1).Trim().Length > 0)
                Pair(line.Substring(0, k + 1).Trim(), line.Substring(k + 1).Trim());
            else Text(line, c);
        }

        static int Limit(ElementCfg e, int count) => e.MaxLines > 0 ? Math.Min(e.MaxLines, count) : count;

        public static List<Row> Build(WindowCfg w, Ctx ctx) => Build(w, ctx, null);

        /// <summary>v38: okno z jednym ostrzezeniem (np. grid zrodlowy poza zasiegiem).</summary>
        public static List<Row> Message(WindowCfg w, string text) { var b = new RowBuilder(w); b.Text(text, b.warn); return b.rows; }

        /// <summary>v36: only = tylko elementy tego rodzaju (null = wszystkie); gdy żadnego nie ma — null (okno się nie rysuje).</summary>
        public static List<Row> Build(WindowCfg w, Ctx ctx, ElementKind? only)
        {
            if (only.HasValue && !w.Elements.Any(x => x.Kind == only.Value)) return null;
            var b = new RowBuilder(w);
            foreach (var e in w.Elements)
            {
                if (only.HasValue && e.Kind != only.Value) continue;
                try { b.Element(e, ctx); }
                catch (Exception ex) { b.Text(ElementCfg.KindName(e.Kind) + T(": błąd", ": error"), b.warn); Plugin.LogOnce("element " + e.Kind, ex); }
            }
            return b.rows;
        }

        void Element(ElementCfg e, Ctx c)
        {
            switch (e.Kind)
            {
                case ElementKind.Header: Text(e.Text ?? "", title, e.Center, e.Right); break;
                case ElementKind.Blank: Space(); break;
                case ElementKind.Items: Items(e, c); break;
                case ElementKind.CargoBar: Cargo(e, c); break;
                case ElementKind.Tank: Tank(e, c); break;
                case ElementKind.PowerSummary: PowerSummary(c); break;
                case ElementKind.PowerTime: PowerTime(c); break;
                case ElementKind.PowerDetails: PowerDetails(c); break;
                case ElementKind.PowerBalance: PowerBalance(c); break;
                case ElementKind.HydrogenBalance: HydrogenBalance(c); break;
                case ElementKind.Thrust: Thrust(e, c); break;
                case ElementKind.Refineries: Refineries(c); break;
                case ElementKind.Autocrafting: Autocrafting(e, c); break;
                case ElementKind.LcdText: Lcd(e, c); break;
                case ElementKind.Details: Details(e, c); break;
                case ElementKind.CustomData: CustomData(e, c); break;
                case ElementKind.Working: Working(e, c); break;
                case ElementKind.Count: Count(e, c); break;
                case ElementKind.Damage: Damage(e, c); break;
                case ElementKind.Ship: Ship(e, c); break;
                case ElementKind.Docked: Docked(c); break;
                case ElementKind.Charge: Charge(e, c); break;
                case ElementKind.Oxygen: Oxygen(e, c); break;
                case ElementKind.Amount: Amount(e, c); break;
                case ElementKind.PowerUsed: PowerUsed(e, c); break;
                case ElementKind.Clock: Clock(e); break;
                case ElementKind.Distance: Distance(e, c); break;
                case ElementKind.Property: Property(e, c); break;
                case ElementKind.Queue: Queue(e, c); break;
                case ElementKind.Magazyn: MagazynState(e); break;
                case ElementKind.LogisticsLight: LogisticsLight(); break;
                case ElementKind.RefineryCalc: RefineryCalc(e, c); break;
                case ElementKind.ProductionCalc: ProductionCalc(e, c); break;
            }
        }

        // ------------------------------------------------------------------ ładownie i przedmioty

        void Items(ElementCfg e, Ctx c)
        {
            var hidden = new HashSet<string>(e.Hidden ?? new List<string>());
            IEnumerable<ItemAmount> list = c.ItemsIn(e.Filter, e.OnlyCargo).Values
                .Where(i => (e.Category == ItemCat.All || i.Cat == e.Category) && i.Amount > 0.0001 && !hidden.Contains(i.Key));
            if (e.OnlyMissing && e.Quota > 0) list = list.Where(i => i.Amount < e.Quota);
            list = e.SortByName ? list.OrderBy(i => i.Name) : list.OrderByDescending(i => i.Amount);
            int n = 0;
            foreach (var i in list)
            {
                bool low = e.Quota > 0 && i.Amount < e.Quota;
                Pair(i.Name + ":", Fmt.Amount(i.Amount) + (e.Quota > 0 && e.ShowBars ? " / " + Fmt.Amount(e.Quota) : ""), low ? warn : value);
                if (e.ShowBars && e.Quota > 0) Bar(i.Amount / e.Quota, low ? warn : (Color?)null);
                n++;
                if (e.MaxLines > 0 && n >= e.MaxLines) break;
            }
            if (n == 0) Text(e.OnlyMissing ? T("(niczego nie brakuje)", "(nothing missing)") : T("(brak)", "(none)"), text);
        }

        void Cargo(ElementCfg e, Ctx c)
        {
            var blocks = c.Containers(e.Text);
            string label = string.IsNullOrEmpty(e.Label) ? T("Ładownia", "Cargo") : e.Label;
            if (blocks.Count == 0) { Pair(label + ":", T("brak kontenerów", "no containers"), warn); return; }
            Ctx.Volume(blocks, out var cur, out var max);
            double f = max > 0 ? cur / max : 0;
            Pair(label + ":", Fmt.Volume(cur) + " / " + Fmt.Volume(max));
            Bar(f, f >= 0.95 ? warn : (Color?)null);
        }

        void Tank(ElementCfg e, Ctx c)
        {
            string gas = e.Gas == "Oxygen" ? "Oxygen" : "Hydrogen";
            string label = string.IsNullOrEmpty(e.Label) ? (gas == "Oxygen" ? T("Tlen", "Oxygen") : T("Wodór", "Hydrogen")) : e.Label;
            c.Tanks(gas, out var stored, out var cap, out var n);
            if (n == 0) { Pair(label + ":", T("brak zbiorników", "no tanks"), warn); return; }
            double f = cap > 0 ? stored / cap : 0;
            Pair(label + ":", Fmt.Volume(stored) + " / " + Fmt.Volume(cap));
            Bar(f, f <= 0.1 ? warn : (Color?)null);
        }

        void Amount(ElementCfg e, Ctx c)
        {
            // zawartość wybranych bloków (amunicja w wieżyczkach, uran w reaktorach, lód w generatorach)
            string itemFilter = (e.Text ?? "").Trim();
            var blocks = c.Match(e.Filter).Where(b => b.InventoryCount > 0).ToList();
            if (blocks.Count == 0) { Text(T("Brak bloków: ", "No blocks: ") + e.Filter, warn); return; }
            var sum = new Dictionary<string, double>();
            int shown = 0;
            foreach (var b in blocks)
            {
                double total = 0;
                for (int i = 0; i < b.InventoryCount; i++)
                {
                    var inv = b.GetInventory(i);
                    if (inv == null) continue;
                    foreach (var it in inv.GetItems())
                    {
                        var id = new VRage.Game.MyDefinitionId(it.Content.TypeId, it.Content.SubtypeId);
                        string name = Ctx.ItemName(id);
                        if (itemFilter.Length > 0 && name.IndexOf(itemFilter, StringComparison.OrdinalIgnoreCase) < 0 &&
                            id.SubtypeName.IndexOf(itemFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        double a = (double)(float)it.Amount;
                        total += a;
                        sum.TryGetValue(name, out var have);
                        sum[name] = have + a;
                    }
                }
                if (e.Each && (e.MaxLines <= 0 || shown < e.MaxLines))
                {
                    Pair(Ctx.NameOf(b) + ":", Fmt.Amount(total), total <= 0 ? warn : value);
                    shown++;
                }
            }
            if (!e.Each)
            {
                if (sum.Count == 0) Pair(T("Zawartość:", "Contents:"), T("pusto", "empty"), warn);
                foreach (var kv in sum.OrderByDescending(k => k.Value)) Pair(kv.Key + ":", Fmt.Amount(kv.Value));
            }
        }

        // ------------------------------------------------------------------ moc

        void PowerSummary(Ctx c)
        {
            var p = c.Power;
            Pair(T("Moc:", "Power:"), Fmt.Power(p.ProdCur) + " / " + Fmt.Power(p.ProdMax), p.ProdMax > 0 && p.ProdCur >= p.ProdMax * 0.95 ? warn : value);
        }

        void PowerTime(Ctx c)
        {
            var p = c.Power;
            long gid = c.Grid?.EntityId ?? 0;
            if (p.Batteries > 0)
            {
                // v40: tylko czas do rozładowania (wygładzony); pełne baterie z przepływem WE≈WY to nie rozładowanie
                double net = Ema(emaBatt, gid, p.BattOut - p.BattIn);
                double pct = p.BattStoredMax > 0 ? p.BattStored / p.BattStoredMax * 100.0 : 0;
                if (net > Math.Max(0.01, p.BattMaxOut * 0.01))
                    Pair(T("Czas baterii:", "Battery time:"), Fmt.Time(p.BattStored / net * 3600.0), p.BattStored / net < 0.5 ? warn : value);
                else
                    Pair(T("Czas baterii:", "Battery time:"), pct.ToString("0") + "%");
            }
            if (p.Reactors > 0)
            {
                // v40: paliwo w całej bazie (skrypt dorzuca je do reaktorów), czas z wygładzonego zużycia
                double kg = p.HasFuel ? Math.Max(p.FuelBaseKg, p.UraniumKg) : p.UraniumKg;
                double rate = Ema(emaFuel, gid, p.ReactorFuelRate);
                string fuel = Fmt.Amount(kg);
                if (rate > 1e-9) Pair(T("Paliwo reaktorów:", "Reactor fuel:"), fuel + " = " + Fmt.Time(kg / rate), kg / rate < 86400 ? warn : value);
                else Pair(T("Paliwo reaktorów:", "Reactor fuel:"), fuel);
            }
            if (p.Batteries == 0 && p.Reactors == 0) Text(T("Czas zasilania: brak baterii i reaktorów", "Power time: no batteries or reactors"), text);
        }

        void PowerDetails(Ctx c)
        {
            var p = c.Power;
            if (p.Reactors > 0) Pair(T($"Reaktory ({p.Reactors}):", $"Reactors ({p.Reactors}):"), Fmt.Power(p.ReactorCur) + " / " + Fmt.Power(p.ReactorMax));
            if (p.Engines > 0) Pair(T($"Silniki H2 ({p.Engines}):", $"H2 engines ({p.Engines}):"), Fmt.Power(p.EngineCur) + " / " + Fmt.Power(p.EngineMax));
            if (p.Solars > 0) Pair(T($"Panele słoneczne ({p.Solars}):", $"Solar panels ({p.Solars}):"), Fmt.Power(p.SolarCur) + " / " + Fmt.Power(p.SolarMax));
            if (p.Winds > 0) Pair(T($"Turbiny wiatrowe ({p.Winds}):", $"Wind turbines ({p.Winds}):"), Fmt.Power(p.WindCur) + " / " + Fmt.Power(p.WindMax));
            if (p.Others > 0) Pair(T($"Inne źródła ({p.Others}):", $"Other sources ({p.Others}):"), Fmt.Power(p.OtherCur) + " / " + Fmt.Power(p.OtherMax));
            if (p.Batteries > 0)
            {
                // v40: nagłówek = zapas (WE/WY są niżej)
                double pct = p.BattStoredMax > 0 ? p.BattStored / p.BattStoredMax * 100.0 : 0;
                Pair(T($"Baterie ({p.Batteries}):", $"Batteries ({p.Batteries}):"), Fmt.Energy(p.BattStored) + " / " + Fmt.Energy(p.BattStoredMax) + " (" + pct.ToString("0") + "%)");
                Pair(T("   Wyjście:", "   Output:"), Fmt.Power(p.BattOut) + " / " + Fmt.Power(p.BattMaxOut));
                Pair(T("   Wejście:", "   Input:"), Fmt.Power(p.BattIn) + " / " + Fmt.Power(p.BattMaxIn));
            }
            // v40: „Razem” tylko, gdy okno nie ma już wiersza „Moc” (to ta sama liczba)
            if (win == null || !win.Elements.Any(e => e.Kind == ElementKind.PowerSummary))
                Pair(T("Razem:", "Total:"), Fmt.Power(p.ProdCur) + " / " + Fmt.Power(p.ProdMax));
        }

        void PowerBalance(Ctx c)
        {
            var p = c.Power;
            double prodNoBatt = p.ProdCur - p.BattOut;
            double maxNoBatt = p.ProdMax - p.BattMaxOut;
            Pair(T("Produkcja prądu:", "Power output:"), Fmt.Power(prodNoBatt) + " / " + Fmt.Power(maxNoBatt));
            if (p.BattOut > 0.0001) Pair(T("Z baterii:", "From batteries:"), Fmt.Power(p.BattOut));
            if (p.Ions > 0) Pair(T($"Silniki jonowe ({p.Ions}):", $"Ion thrusters ({p.Ions}):"), Fmt.Power(p.IonCur) + " / " + Fmt.Power(p.IonMax));
            if (p.Atmos > 0) Pair(T($"Silniki atmosf. ({p.Atmos}):", $"Atmo thrusters ({p.Atmos}):"), Fmt.Power(p.AtmoCur) + " / " + Fmt.Power(p.AtmoMax));
            if (p.ElecThrOthers > 0) Pair(T($"Inne silniki ({p.ElecThrOthers}):", $"Other thrusters ({p.ElecThrOthers}):"), Fmt.Power(p.ElecThrOtherCur) + " / " + Fmt.Power(p.ElecThrOtherMax));
            // v79: broń: teraz / maks. (maks. z WeaponCore)
            if (p.Weapons > 0) Pair(T($"Działa ({p.Weapons}):", $"Weapons ({p.Weapons}):"), Fmt.Power(p.WeapCur) + " / " + Fmt.Power(p.WeapMax));
            Pair(T("Reszta odbiorników:", "Other consumers:"), Fmt.Power(p.OtherLoad));
            if (p.BattIn > 0.0001) Pair(T("Ładowanie baterii:", "Battery charging:"), Fmt.Power(p.BattIn));
            double thrMax = p.IonMax + p.AtmoMax + p.ElecThrOtherMax;
            double avail = maxNoBatt + p.BattMaxOut;
            if (thrMax > 0)
            {
                double need = thrMax + p.OtherLoad + p.WeapCur;
                Pair(T("Pełny ciąg potrzebuje:", "Full thrust needs:"), Fmt.Power(need) + " / " + Fmt.Power(avail), need > avail ? warn : value);
            }
            if (p.Weapons > 0)
            {
                double needAll = thrMax + p.OtherLoad + p.WeapMax;
                Pair(T("Ciąg + działa maks.:", "Thrust + weapons max:"), Fmt.Power(needAll) + " / " + Fmt.Power(avail), needAll > avail ? warn : value);
            }
        }

        void HydrogenBalance(Ctx c)
        {
            var p = c.Power;
            c.Tanks("Hydrogen", out var stored, out var cap, out var tanks);
            if (p.Generators == 0 && p.H2Thrusters == 0 && p.Engines == 0 && tanks == 0) return;
            if (p.Generators > 0) Pair(T($"Generatory H2 ({p.Generators}):", $"H2 generators ({p.Generators}):"), Fmt.Rate(p.GenH2Cur) + " / " + Fmt.Rate(p.GenH2Max));
            if (p.H2Thrusters > 0) Pair(T($"Silniki wodorowe ({p.H2Thrusters}):", $"H2 thrusters ({p.H2Thrusters}):"), Fmt.Rate(p.ThrH2Cur) + " / " + Fmt.Rate(p.ThrH2Max));
            if (p.Engines > 0) Pair(T("Silniki H2 (prąd):", "H2 engines (power):"), Fmt.Rate(p.EngH2Cur));
            double use = p.ThrH2Cur + p.EngH2Cur;
            double bal = p.GenH2Cur - use;
            if (p.Generators > 0 || use > 0) Pair(T("Bilans wodoru:", "H2 balance:"), (bal >= 0 ? "+" : "") + Fmt.Rate(bal), bal < -0.001 ? warn : good);
            if (tanks > 0)
            {
                Pair(T($"Zbiorniki H2 ({tanks}):", $"H2 tanks ({tanks}):"), Fmt.Pct(cap > 0 ? stored / cap : 0) + "  " + Fmt.Volume(stored));
                if (bal < -0.001) Pair(T("Wodoru starczy na:", "H2 lasts:"), Fmt.Time(stored / -bal), stored / -bal < 300 ? warn : value);
                double maxUse = p.ThrH2Max + p.EngH2Cur - p.GenH2Max;
                if (maxUse > 0.001 && p.H2Thrusters > 0) Pair(T("Na pełnym ciągu:", "At full thrust:"), Fmt.Time(stored / maxUse));
            }
        }

        void PowerUsed(ElementCfg e, Ctx c)
        {
            var blocks = c.Match(e.Filter);
            double cur = 0, max = 0;
            var each = new List<KeyValuePair<string, double>>();
            foreach (var b in blocks)
            {
                double m;
                double v = Ctx.PowerIn(b, out m);
                if (m <= 0 && v <= 0) continue;
                cur += v; max += m;
                each.Add(new KeyValuePair<string, double>(Ctx.NameOf(b), v));
            }
            string label = string.IsNullOrEmpty(e.Label) ? T("Pobór", "Used") + " {" + e.Filter + "}:" : e.Label;
            Pair(label, Fmt.Power(cur) + " / " + Fmt.Power(max));
            if (e.ShowBars) Bar(max > 0 ? cur / max : 0);
            if (e.Each)
            {
                var sorted = each.OrderByDescending(k => k.Value).ToList();
                for (int i = 0; i < Limit(e, sorted.Count); i++) Pair("  " + sorted[i].Key + ":", Fmt.Power(sorted[i].Value));
            }
        }

        void Charge(ElementCfg e, Ctx c)
        {
            double cur = 0, max = 0;
            int n = 0, shown = 0;
            foreach (var b in c.Match(e.Filter))
            {
                double bc, bm;
                if (b is Ing.IMyJumpDrive j) { bc = j.CurrentStoredPower; bm = j.MaxStoredPower; }
                else if (b is Ing.IMyBatteryBlock bat) { bc = bat.CurrentStoredPower; bm = bat.MaxStoredPower; }
                else continue;
                n++; cur += bc; max += bm;
                if (e.Each && (e.MaxLines <= 0 || shown < e.MaxLines))
                {
                    Pair(Ctx.NameOf(b) + ":", Fmt.Pct(bm > 0 ? bc / bm : 0));
                    if (e.ShowBars) Bar(bm > 0 ? bc / bm : 0);
                    shown++;
                }
            }
            if (n == 0) { Text(T("Brak napędów/baterii: ", "No jump drives/batteries: ") + e.Filter, warn); return; }
            if (!e.Each)
            {
                string label = string.IsNullOrEmpty(e.Label) ? T($"Naładowanie ({n}):", $"Charge ({n}):") : e.Label;
                Pair(label, Fmt.Energy(cur) + " / " + Fmt.Energy(max));
                if (e.ShowBars) Bar(max > 0 ? cur / max : 0);
                else Pair("", Fmt.Pct(max > 0 ? cur / max : 0));
            }
        }

        // ------------------------------------------------------------------ silniki i lot

        void Thrust(ElementCfg e, Ctx c)
        {
            var t = c.Thrust;
            if (t.Count == 0) return;
            Pair(T("Masa statku:", "Ship mass:"), Fmt.Mass(t.Mass));
            Pair(T("Ciąg teraz:", "Thrust now:"), Fmt.Force(t.Current) + " / " + Fmt.Force(t.MaxTotal));
            int[] order = e.Compact ? new[] { 0, 2 } : new[] { 0, 1, 2, 3, 4, 5 };
            var dirs = Ctx.DirNames;
            foreach (int i in order)
            {
                double f = t.Max[i];
                string s = Fmt.Force(f);
                Color col = value;
                if (t.Mass > 0)
                {
                    double a = f / t.Mass;
                    s += "  " + a.ToString("0.0", Inv) + " m/s²";
                    if (i == 2 && t.Gravity > 0.05)
                    {
                        double lift = f / (t.Mass * t.Gravity);
                        s += "  " + lift.ToString("0.00", Inv) + "x";
                        if (lift < 1.0) col = warn;
                    }
                }
                Pair(dirs[i] + ":", s, col);
            }
            if (t.Gravity > 0.05)
                Pair(T("Grawitacja:", "Gravity:"), (t.Gravity / 9.81).ToString("0.00", Inv) + " g");
        }

        void Ship(ElementCfg e, Ctx c)
        {
            var s = c.Ship;
            if (e.ShowSpeed)
                Pair(T("Prędkość:", "Speed:"), e.Kmh ? (s.Speed * 3.6).ToString("0", Inv) + " km/h" : s.Speed.ToString("0.0", Inv) + " m/s");
            if (e.ShowAccel) Pair(T("Przyspieszenie:", "Acceleration:"), s.Accel.ToString("0.0", Inv) + " m/s²");
            if (e.ShowAlt)
            {
                if (s.AltSurface.HasValue) Pair(T("Wysokość (grunt):", "Altitude (surface):"), Fmt.Distance(s.AltSurface.Value));
                if (s.AltSea.HasValue) Pair(T("Wysokość (morze):", "Altitude (sea level):"), Fmt.Distance(s.AltSea.Value));
            }
            if (e.ShowGrav)
            {
                if (s.NatG > 0.01) Pair(T("Grawitacja:", "Gravity:"), (s.NatG / 9.81).ToString("0.00", Inv) + " g");
                if (s.ArtG > 0.01) Pair(T("Sztuczna grawitacja:", "Artificial gravity:"), (s.ArtG / 9.81).ToString("0.00", Inv) + " g");
            }
            if (e.ShowMass)
            {
                Pair(T("Masa:", "Mass:"), Fmt.Mass(s.PhysMass));
                if (s.TotalMass - s.BaseMass > 1) Pair(T("   ładunek:", "   cargo:"), Fmt.Mass(s.TotalMass - s.BaseMass));
            }
            if (e.ShowStop && s.Speed > 0.1)
            {
                if (s.StopDist >= 0) Pair(T("Hamowanie:", "Stopping:"), Fmt.Distance(s.StopDist) + "  " + Fmt.Time(s.StopTime));
                else Pair(T("Hamowanie:", "Stopping:"), T("brak ciągu do tyłu", "no braking thrust"), warn);
            }
            if (e.ShowDamp)
            {
                Pair(T("Tłumiki:", "Dampeners:"), s.Dampeners ? T("wł.", "on") : T("wył.", "off"), s.Dampeners ? value : warn);
                if (s.Handbrake) Pair(T("Hamulec ręczny:", "Handbrake:"), T("zaciągnięty", "on"), warn);
            }
            if (e.ShowPos)
                Pair(T("Pozycja:", "Position:"), $"{s.Pos.X:0} {s.Pos.Y:0} {s.Pos.Z:0}");
        }

        void Docked(Ctx c)
        {
            var list = c.DockedGrids(out int gears);
            if (list.Count == 0) Pair(T("Zadokowane:", "Docked:"), T("nic", "nothing"));
            else
            {
                Pair(T("Zadokowane:", "Docked:"), list.Count.ToString(Inv));
                foreach (var n in list) Text("  " + n, value);
            }
            if (gears > 0) Pair(T("Podwozia zablokowane:", "Landing gears locked:"), gears.ToString(Inv));
        }

        void Distance(ElementCfg e, Ctx c)
        {
            if (!Ctx.ParseGps(e.Text, out var name, out var pos)) { Text(T("Zły GPS: ", "Bad GPS: ") + e.Text, warn); return; }
            var s = c.Ship;
            double d = Vector3D.Distance(s.Pos, pos);
            string label = string.IsNullOrEmpty(e.Label) ? (string.IsNullOrEmpty(name) ? "GPS" : name) + ":" : e.Label;
            string r = Fmt.Distance(d);
            if (s.Speed > 1) r += "  " + Fmt.Time(d / s.Speed);
            Pair(label, r);
        }

        // ------------------------------------------------------------------ tlen

        void Oxygen(ElementCfg e, Ctx c)
        {
            var blocks = c.Match(e.Filter);
            int vents = 0; double level = 0; int farms = 0; double farmOut = 0; int shown = 0;
            foreach (var b in blocks)
            {
                if (b is SpaceEngineers.Game.ModAPI.Ingame.IMyAirVent v)
                {
                    vents++;
                    double l = v.GetOxygenLevel();
                    level += l;
                    if (e.Each && (e.MaxLines <= 0 || shown < e.MaxLines))
                    {
                        Pair(Ctx.NameOf(b) + ":", v.CanPressurize ? Fmt.Pct(l) : T("nieszczelne", "leaking"), v.CanPressurize ? value : warn);
                        if (e.ShowBars) Bar(l);
                        shown++;
                    }
                }
                else if (b is SpaceEngineers.Game.ModAPI.Ingame.IMyOxygenFarm f) { farms++; farmOut += f.GetOutput(); }
            }
            if (vents > 0 && !e.Each)
            {
                Pair(T($"Ciśnienie ({vents} went.):", $"Pressure ({vents} vents):"), Fmt.Pct(level / vents));
                if (e.ShowBars) Bar(level / vents);
            }
            if (farms > 0) Pair(T($"Farmy tlenu ({farms}):", $"Oxygen farms ({farms}):"), Fmt.Pct(farmOut / farms));
            c.Tanks("Oxygen", out var st, out var cap, out var tanks);
            if (tanks > 0)
            {
                Pair(T($"Zbiorniki O2 ({tanks}):", $"O2 tanks ({tanks}):"), Fmt.Volume(st) + " / " + Fmt.Volume(cap));
                if (e.ShowBars) Bar(cap > 0 ? st / cap : 0);
            }
            if (vents == 0 && farms == 0 && tanks == 0) Text(T("Brak wentylacji i zbiorników tlenu", "No air vents or oxygen tanks"), text);
        }

        // ------------------------------------------------------------------ produkcja

        void Refineries(Ctx c)
        {
            var r = c.Refinery;
            if (r.Count == 0) { Text(T("Rafinerie: brak", "Refineries: none"), text); return; }
            // 1. linia: ile rafinerii (duże / małe osobno) i ogólny czas pracy
            string head = (r.Working < r.Count && r.Working > 0 ? $"{r.Working}/{r.Count}" : r.Count.ToString()) + T(" Rafinerie", " Refineries");
            if (r.Large > 0 && r.Small > 0) head += $"  {r.Large}L {r.Small}S";
            else head += r.Large > 0 ? "  L" : "  S";
            if (r.Ores.Count == 0) { Pair(head, T("puste", "empty"), warn); return; }
            Pair(head, Fmt.TimeHM(r.MaxSeconds, " "));
            // 2. linia: rudy w kolejności kolejki (najpierw ta, którą rafinerie przerabiają teraz) i czas samej tej rudy
            var list = r.Ores.Keys
                .OrderBy(k => r.OreFirstPos.TryGetValue(k, out var p) ? p : int.MaxValue)
                .ThenBy(k => r.OrePosSum.TryGetValue(k, out var p) ? p : int.MaxValue)
                .Select(k => Fmt.Symbol(k) + " " + (r.OreSeconds.TryGetValue(k, out var s) ? Fmt.TimeHM(s, "") : "-")).ToList();
            for (int i = 0; i < list.Count; i += 3)
                Text("  " + string.Join("  ", list.Skip(i).Take(3)), text);
        }

        static string CalcTime(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return "-";
            if (seconds < 10) return seconds.ToString(seconds < 1 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + "s";
            return Fmt.TimeShort(seconds);
        }

        void RefineryCalc(ElementCfg e, Ctx c)
        {
            double fixedOre = e.Quota > 0 ? e.Quota : 1000;
            var groups = c.RefineryCalc(e.Filter, e.HiddenKinds);
            if (groups.Count == 0) { Text(T("Rafinerie: brak", "Refineries: none"), text); return; }
            Dictionary<string, ItemAmount> stock = e.FromStock ? c.Items(false) : null;
            float firstW = e.FromStock ? 0.26f : 0.12f;
            // v87: rudy, które rafinerie teraz przerabiają (pierwsza pozycja wejścia pracującej rafinerii)
            var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (e.CalcActive)
                foreach (var b in c.Blocks)
                    try
                    {
                        if (!(b is Ing.IMyRefinery rf) || !rf.IsProducing || b.InventoryCount == 0) continue;
                        var it = (b.GetInventory(0) as Sandbox.Game.MyInventory)?.GetItems();
                        if (it != null && it.Count > 0 && it[0].Content != null && it[0].Content.TypeId.ToString() == "MyObjectBuilder_Ore") active.Add(it[0].Content.SubtypeName);
                    }
                    catch { }
            var activeCol = WindowCfg.ParseColor(e.ActiveColor, new Color(80, 200, 255));
            bool firstGroup = true;
            foreach (var g in groups)
            {
                if (!firstGroup) Space();
                firstGroup = false;
                bool many = g.Count > 1;
                // nazwa bloku (też z modów), średnia prędkość i uzysk z modułami
                Pair(g.Name, "x" + g.Speed.ToString("0.##", CultureInfo.InvariantCulture) + "  " + Math.Round(g.Yield * 100) + "%", title);
                // v87: bonus serwera wliczony w liczby okna — skąd jest
                if (g.BonusSrc > 0 && !e.CalcNoBonus)
                    Pair(T("  bonus serwera", "  server bonus") + (g.BonusSrc == 1 ? T(" (zmierzony)", " (measured)") : T(" (ręczny)", " (manual)")),
                        T("prędk. ", "speed ") + BonusPct(g.BonusSpeed) + T("  uzysk ", "  yield ") + BonusPct(g.BonusYield), text);
                string head = e.FromStock ? T("Ruda w bazie", "Ore in base") : Fmt.Amount(fixedOre);
                string tm = T("czas", "time");
                // v61: kolumny do wyboru: 1x, wszystkie (Nx), na 1 h
                bool showOne = !e.CalcNoOne || (!many && e.CalcNoAll);
                bool showAll = many && !e.CalcNoAll;
                bool showHour = e.CalcPerHour;
                if (!showOne && !showAll && !showHour) showOne = true;
                var hc = new List<string> { head };
                if (showOne) { hc.Add("1x"); hc.Add(tm); }
                if (showAll) { hc.Add(g.Count + "x"); hc.Add(tm); }
                if (showHour) hc.Add(T("na 1 h", "per 1 h"));
                ColsW(firstW, text, title, hc.ToArray());
                double sumOne = 0, sumAll = 0;
                int lines = 0, shown = 0;
                foreach (var o in g.Ores)
                {
                    if (e.Hidden.Contains(o.Ore)) continue;
                    double ore = fixedOre;
                    if (stock != null)
                    {
                        ore = stock.TryGetValue("MyObjectBuilder_Ore/" + o.Ore, out var ia) ? ia.Amount : 0;
                        if (ore <= 0) continue;
                    }
                    double runs = ore / o.OrePerRun;
                    double work = runs * o.SecondsPerRun;                  // sekundy przy prędkości 1
                    double tOne = g.Speed > 0 ? work / g.Speed : double.PositiveInfinity;
                    double tAll = g.SumSpeed > 0 ? work / g.SumSpeed : double.PositiveInfinity;
                    sumOne += tOne; sumAll += tAll;
                    shown++;
                    if (e.MaxLines > 0 && lines >= e.MaxLines) continue;
                    lines++;
                    string label = Fmt.Symbol(o.Ore) + (stock != null ? "  " + Fmt.Amount(ore) : "");
                    bool act = active.Contains(o.Ore);
                    if (act) label = stock != null ? "  " + Fmt.Amount(ore) : "";   // v87: symbol osobno, w kolorze
                    var rc = new List<string> { label };
                    if (showOne) { rc.Add(Ingots(o, runs, g.Yield)); rc.Add(CalcTime(tOne)); }
                    if (showAll) { rc.Add(Ingots(o, runs, g.AllYield)); rc.Add(CalcTime(tAll)); }
                    if (showHour) rc.Add(o.SecondsPerRun > 0 ? Ingots(o, 3600.0 * g.SumSpeed / o.SecondsPerRun, g.AllYield) : "-");   // wszystkie rafinerie tej rudy przez godzinę
                    ColsW(firstW, text, value, rc.ToArray());
                    if (act) { var lr = rows[rows.Count - 1]; lr.Prefix = Fmt.Symbol(o.Ore); lr.PrefixColor = activeCol; rows[rows.Count - 1] = lr; }
                }
                if (shown == 0) { Text(e.FromStock ? T("  brak rudy w bazie", "  no ore in base") : T("  brak wybranych rud", "  no ores selected"), warn); continue; }
                if (e.FromStock)
                {
                    // suma czasu wszystkich rud z bazy
                    var tc = new List<string> { T("Razem", "Total") };
                    if (showOne) { tc.Add(""); tc.Add(CalcTime(sumOne)); }
                    if (showAll) { tc.Add(""); tc.Add(CalcTime(sumAll)); }
                    if (showHour) tc.Add("");
                    ColsW(firstW, title, title, tc.ToArray());
                }
            }
        }

        // ------------------------------------------------------------------ kalkulator produkcji (v27)

        /// <summary>
        /// Braki z autocraftingu (limit - stan) rozpisane na sztabki (receptury montażowni, rekurencyjnie dla części z części),
        /// z tego brakujące sztabki (minus to, co jest w bazie), ruda potrzebna na nie i czas przy obecnych rafineriach
        /// (prędkość i uzysk z modułami, jak w kalkulatorze rafinerii).
        /// </summary>
        void ProductionCalc(ElementCfg e, Ctx c)
        {
            var items = c.Items(false);
            var wants = ProductionWants(e, c, items);
            if (wants == null) { Text(T("Brak listy autocraftingu (Logistyka albo LCD Isy)", "No autocrafting list (Logistics or Isy LCD)"), warn); return; }
            var todo = wants.Where(w => w.Wanted > w.Current).ToList();
            if (todo.Count == 0) { Text(T("Autocrafting: wszystko jest", "Autocrafting: nothing missing"), value); return; }

            float asmEff = 1f;
            try { asmEff = Math.Max(1f, Sandbox.Game.World.MySession.Static.AssemblerEfficiencyMultiplier); } catch { }
            var ingots = new Dictionary<string, double>();     // podtyp sztabki » kg
            var rawOre = new Dictionary<string, double>();     // receptury biorące rudę wprost
            var noRecipe = new HashSet<string>();
            int lines = 0;
            foreach (var w in todo)
            {
                double missing = w.Wanted - w.Current;
                Expand(w.Id, missing, asmEff, ingots, rawOre, noRecipe, 0);
                if (e.Each && (e.MaxLines <= 0 || lines < e.MaxLines))
                {
                    lines++;
                    ColsW(0.5f, text, value, w.Name, Fmt.Amount(w.Current) + " /", Fmt.Amount(w.Wanted), "-" + Fmt.Amount(missing));   // v33: równe kolumny stan / limit / brak
                }
            }
            if (e.Each && e.MaxLines > 0 && todo.Count > e.MaxLines)
                Text(T($"  ... i jeszcze {todo.Count - e.MaxLines}", $"  ... and {todo.Count - e.MaxLines} more"), text);

            var groups = c.RefineryCalc("*", e.HiddenKinds);
            ColsW(0.16f, text, title, T("Sztabka", "Ingot"), T("Potrzeba", "Needed"), T("Brak", "Missing"), T("Ruda", "Ore"), T("Czas", "Time"));
            double total = 0;
            bool anyUnknown = false;
            foreach (var kv in ingots.OrderByDescending(x => x.Value))
            {
                items.TryGetValue("MyObjectBuilder_Ingot/" + kv.Key, out var haveIa);
                double have = haveIa?.Amount ?? 0;
                double shortIng = Math.Max(0, kv.Value - have);
                string oreTxt = "-", timeTxt = "-";
                var color = value;
                if (shortIng > 0)
                {
                    if (OreFor(kv.Key, groups, out var o, out double res, out double sumSpeed, out double yield))
                    {
                        double runs = shortIng / (res * yield);
                        double ore = runs * o.OrePerRun;
                        double t = sumSpeed > 0 ? runs * o.SecondsPerRun / sumSpeed : double.PositiveInfinity;
                        total += t;
                        items.TryGetValue("MyObjectBuilder_Ore/" + o.Ore, out var oreIa);
                        double oreHave = oreIa?.Amount ?? 0;
                        oreTxt = Fmt.Amount(ore);   // v81: bez nazwy rudy — jest już w kolumnie Sztabka
                        timeTxt = CalcTime(t);
                        if (oreHave < ore) color = warn;            // za mało rudy w bazie
                    }
                    else { oreTxt = "?"; timeTxt = "?"; color = warn; anyUnknown = true; }
                }
                ColsW(0.16f, text, color, Fmt.Symbol(kv.Key), Fmt.Amount(kv.Value), shortIng > 0 ? Fmt.Amount(shortIng) : "0", oreTxt, timeTxt);
            }
            foreach (var kv in rawOre)
                ColsW(0.16f, text, value, Fmt.Symbol(kv.Key), T("ruda", "ore"), "", Fmt.Amount(kv.Value), "");
            if (ingots.Count > 0)
                ColsW(0.16f, title, title, T("Razem", "Total"), "", "", "", total > 0 ? CalcTime(total) : "0");
            if (anyUnknown) Text(T("? = żadna rafineria tutaj tego nie robi", "? = no refinery here makes this"), warn);
            if (noRecipe.Count > 0) Text(T("Bez receptury: ", "No recipe: ") + string.Join(", ", noRecipe.Take(3)) + (noRecipe.Count > 3 ? " ..." : ""), warn);
            if (asmEff > 1f) Text(T($"Montażownie x{asmEff:0.#} (mniej sztabek)", $"Assemblers x{asmEff:0.#} (fewer ingots)"), text);
        }

        class ProdWant { public VRage.Game.MyDefinitionId Id; public string Name; public double Current, Wanted; }

        /// <summary>v66: ile kg sztabek z 1 kg tej rudy w rafineriach grida; 0 = nie wiadomo.</summary>
        internal static double IngotPerOre(string ore, Ctx c)
        {
            if (c == null) return 0;
            try
            {
                var groups = c.RefineryCalc("*", new List<string>());
                if (OreFor(Magazyn.IngotOf(ore), groups, out var o, out double res, out double ss, out double y) && o.Ore == ore && o.OrePerRun > 0)
                    return res * y / o.OrePerRun;
            }
            catch { }
            return 0;
        }

        internal class CalcNeed { public string Ingot, Ore; public double Needed, Missing, OreKg; }

        /// <summary>v62: to samo co kalkulator produkcji (wiersze z brakiem, w tej samej kolejności) — do zleceń rafinerii.</summary>
        internal static List<CalcNeed> ProductionNeeds(ElementCfg e, Ctx c, Ctx refineries, List<string> unknown)
        {
            var items = c.Items(false);
            var wants = ProductionWants(e, c, items);
            if (wants == null) return null;
            float asmEff = 1f;
            try { asmEff = Math.Max(1f, Sandbox.Game.World.MySession.Static.AssemblerEfficiencyMultiplier); } catch { }
            var ingots = new Dictionary<string, double>();
            var rawOre = new Dictionary<string, double>();
            var noRecipe = new HashSet<string>();
            foreach (var w in wants.Where(w => w.Wanted > w.Current)) Expand(w.Id, w.Wanted - w.Current, asmEff, ingots, rawOre, noRecipe, 0);
            var groups = refineries.RefineryCalc("*", new List<string>());
            var res = new List<CalcNeed>();
            foreach (var kv in ingots.OrderByDescending(x => x.Value))
            {
                items.TryGetValue("MyObjectBuilder_Ingot/" + kv.Key, out var hi);
                double sh = Math.Max(0, kv.Value - (hi?.Amount ?? 0));
                if (sh <= 0) continue;
                if (!OreFor(kv.Key, groups, out var o, out double r, out double ss, out double y) || r * y <= 0) { unknown.Add(kv.Key); continue; }
                res.Add(new CalcNeed { Ingot = kv.Key, Ore = o.Ore, Needed = kv.Value, Missing = sh, OreKg = sh / (r * y) * o.OrePerRun });
            }
            return res;
        }

        /// <summary>Lista autocraftingu: limity z Logistyki pluginu albo LCD Isy; filtr = fragmenty nazw po przecinku.</summary>
        static List<ProdWant> ProductionWants(ElementCfg e, Ctx c, Dictionary<string, ItemAmount> items)
        {
            var res = new List<ProdWant>();
            var parts = (e.Filter ?? "").Split(',').Select(p => p.Trim()).Where(p => p.Length > 0 && p != "*").ToList();
            Func<string, VRage.Game.MyDefinitionId, bool> pass = (name, id) => parts.Count == 0 ||
                parts.Any(p => (name ?? "").IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0 || id.SubtypeName.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0);
            var m = c.Profile?.Magazyn;
            if (e.FromPlugin && m?.Quotas != null && m.Quotas.Any(q => q.Amount > 0))
            {
                foreach (var q in m.Quotas)
                {
                    if (q.Amount <= 0 || !VRage.Game.MyDefinitionId.TryParse(q.Id, out var id)) continue;
                    if (!Ctx.ItemExists(id)) continue;   // v80: usunięty mod
                    string name = Ctx.ItemName(id);
                    if (!pass(name, id)) continue;
                    items.TryGetValue(q.Id, out var have);
                    res.Add(new ProdWant { Id = id, Name = name, Current = Math.Floor(have?.Amount ?? 0), Wanted = q.Amount });
                }
                return res;
            }
            var list = c.Autocrafting(string.IsNullOrEmpty(e.Text) ? "Autocrafting" : e.Text);
            if (list == null) return null;
            foreach (var a in list)
            {
                if (!ItemIdByName(a.Name, out var id) || !pass(a.Name, id)) continue;
                res.Add(new ProdWant { Id = id, Name = Ctx.GameName(a.Name), Current = a.Current, Wanted = a.Wanted });
            }
            return res;
        }

        static Dictionary<string, VRage.Game.MyDefinitionId> nameToId;

        /// <summary>Nazwa z LCD Isy (podtyp, nazwa skryptu albo nazwa z gry) » Id przedmiotu.</summary>
        static bool ItemIdByName(string name, out VRage.Game.MyDefinitionId id)
        {
            if (nameToId == null)
            {
                nameToId = new Dictionary<string, VRage.Game.MyDefinitionId>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (var def in Sandbox.Definitions.MyDefinitionManager.Static.GetAllDefinitions())
                    {
                        if (!(def is Sandbox.Definitions.MyPhysicalItemDefinition pd)) continue;
                        string t = pd.Id.TypeId.ToString();
                        if (t.EndsWith("_Ore") || t.EndsWith("_Ingot")) continue;
                        foreach (var n in new[] { pd.Id.SubtypeName, Ctx.ItemName(pd.Id), pd.DisplayNameText })
                            if (!string.IsNullOrEmpty(n) && !nameToId.ContainsKey(n)) nameToId[n] = pd.Id;
                    }
                }
                catch { }
            }
            return nameToId.TryGetValue(name ?? "", out id);
        }

        /// <summary>Rozpisuje przedmiot na sztabki (części z części do 5 poziomów), z mnożnikiem montażowni świata.</summary>
        static void Expand(VRage.Game.MyDefinitionId id, double amount, float asmEff, Dictionary<string, double> ingots,
                           Dictionary<string, double> rawOre, HashSet<string> noRecipe, int depth)
        {
            if (amount <= 0) return;
            var bp = Magazyn.BlueprintFor(id);
            if (bp?.Prerequisites == null || bp.Results == null) { noRecipe.Add(Ctx.ItemName(id)); return; }
            double per = 0;
            foreach (var r in bp.Results) if (r.Id == id) per += (double)r.Amount;
            if (per <= 0) per = 1;
            double runs = amount / per;
            foreach (var pre in bp.Prerequisites)
            {
                double need = runs * (double)pre.Amount / asmEff;
                string t = pre.Id.TypeId.ToString();
                if (t.EndsWith("_Ingot")) { ingots.TryGetValue(pre.Id.SubtypeName, out var v); ingots[pre.Id.SubtypeName] = v + need; }
                else if (t.EndsWith("_Ore")) { rawOre.TryGetValue(pre.Id.SubtypeName, out var v); rawOre[pre.Id.SubtypeName] = v + need; }
                else if (depth < 5) Expand(pre.Id, need * asmEff, asmEff, ingots, rawOre, noRecipe, depth + 1);
                else noRecipe.Add(Ctx.ItemName(pre.Id));
            }
        }

        /// <summary>Ruda dająca tę sztabkę w rafineriach grida: najpierw ruda o tej samej nazwie, potem jedyny produkt receptury.</summary>
        static bool OreFor(string ingot, List<Ctx.RefineryCalcGroup> groups, out Ctx.RefineryCalcOre ore, out double resPerRun,
                           out double sumSpeed, out double yield)
        {
            ore = null; resPerRun = 0; sumSpeed = 0; yield = 0;
            for (int pass = 0; pass < 2 && ore == null; pass++)
                foreach (var g in groups)
                {
                    foreach (var o in g.Ores)
                    {
                        bool ok = pass == 0 ? o.Ore == ingot && o.Results.Any(r => r.Key == ingot)
                                            : o.Results.Count == 1 && o.Results[0].Key == ingot;
                        if (!ok) continue;
                        ore = o;
                        resPerRun = o.Results.First(r => r.Key == ingot).Value;
                        break;
                    }
                    if (ore != null) break;
                }
            if (ore == null) return false;
            double sy = 0;
            string oreName = ore.Ore;
            foreach (var g in groups)
                if (g.Ores.Any(o => o.Ore == oreName))
                {
                    sumSpeed += g.SumSpeed;
                    sy += g.SumSpeedYield;
                }
            if (sumSpeed <= 0) return false;
            yield = sy / sumSpeed;
            return yield > 0;
        }

        static string BonusPct(double f)
        {
            double p = Math.Round((f - 1) * 100);
            return (p >= 0 ? "+" : "") + p.ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        static string Ingots(Ctx.RefineryCalcOre o, double runs, double yield)
        {
            if (o.Results.Count == 1) return Fmt.Amount(runs * o.Results[0].Value * yield);
            return string.Join(" ", o.Results.Select(r => Fmt.Symbol(r.Key) + Fmt.Amount(runs * r.Value * yield)));
        }

        void Queue(ElementCfg e, Ctx c)
        {
            var q = c.Queue(e.Filter);
            if (q.Count == 0) { Pair(T("Kolejka:", "Queue:"), T("pusta", "empty")); return; }
            for (int i = 0; i < Limit(e, q.Count); i++) Pair(q[i].Key + ":", Fmt.Amount(q[i].Value));
            if (e.MaxLines > 0 && q.Count > e.MaxLines) Text(T($"  ... i jeszcze {q.Count - e.MaxLines}", $"  ... and {q.Count - e.MaxLines} more"), text);
        }

        /// <summary>Wpisy autocraftingu z limitów Magazynu (pluginu) — format jak u Isy.</summary>
        static List<AutoEntry> PluginAuto(Ctx c)
        {
            var m = c.Profile?.Magazyn;
            if (m == null || m.Quotas == null) return null;
            var items = c.Items(false);
            // jak u Isy: wszystko, co da się zrobić w montażowni i jest w gridzie, + wszystko z limitem; bez limitu = 0
            var keys = new HashSet<string>(m.Quotas.Where(x => x.Amount > 0).Select(x => x.Id));
            var craftable = Magazyn.Craftable(c);   // tylko to, co robią montażownie tego grida (bez Prototech, Zone Chip...)
            foreach (var kv in items)
            {
                var it = kv.Value;
                if (it == null || it.Amount <= 0 || it.Cat == ItemCat.Ore || it.Cat == ItemCat.Ingot) continue;
                if (!craftable.Contains(kv.Key)) continue;
                keys.Add(kv.Key);
            }
            var hidden = new HashSet<string>(m.Quotas.Where(x => x.Hide).Select(x => x.Id));
            var order = m.OrderMap();
            var res = new List<(int rank, AutoEntry e)>();
            foreach (var key in keys)
            {
                if (hidden.Contains(key) || !VRage.Game.MyDefinitionId.TryParse(key, out var id)) continue;
                if (!Ctx.ItemExists(id)) continue;   // v80: limit przedmiotu z usuniętego modu — nie na HUD (usuwanie w oknie limitów)
                var q = m.Quotas.FirstOrDefault(x => x.Id == key);
                double wanted = q?.Amount ?? 0;
                items.TryGetValue(key, out var have);
                double cur = Math.Floor(have?.Amount ?? 0);
                Magazyn.I.QueuedNow.TryGetValue(key, out var queued);
                res.Add((order.TryGetValue(key, out var r) ? r : int.MaxValue, new AutoEntry
                {
                    Name = Ctx.ItemName(id), Current = cur, Wanted = wanted,
                    Op = cur > wanted ? ">" : cur < wanted ? "<" : "=",
                    Extra = queued > 0 ? "+" + Fmt.Amount(queued) : "",
                }));
            }
            if (res.Count == 0) return null;
            return res.OrderBy(x => x.rank).ThenBy(x => x.e.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => x.e).ToList();
        }

        void LogisticsLight()
        {
            string g = Plugin.LogisticsGridName;
            if (string.IsNullOrEmpty(g)) { Pair(T("Logistyka:", "Logistics:"), T("nie działa", "off"), warn); return; }
            string where = string.IsNullOrEmpty(Plugin.LogisticsNearGrid) ? "" : "  (" + g + ")";
            if (!string.IsNullOrEmpty(Magazyn.I.Warning)) Pair(T("Logistyka:", "Logistics:"), T("czeka", "waiting") + where, warn);
            else Pair(T("Logistyka:", "Logistics:"), T("działa", "on") + where, value);
        }

        void MagazynState(ElementCfg e)
        {
            var m = Plugin.ActiveProfile?.Magazyn;
            var g = Magazyn.I;
            if ((m == null || !m.Enabled) && string.IsNullOrEmpty(Plugin.LogisticsNearGrid)) { Pair(T("Logistyka:", "Logistics:"), T("wyłączony", "off")); return; }
            Pair(T("Logistyka:", "Logistics:"), g.State, string.IsNullOrEmpty(g.Warning) ? value : warn);
            if (!string.IsNullOrEmpty(g.Warning)) Text(g.Warning, warn);
            Pair(T("Przeniesienia / kolejka:", "Moves / queued:"), g.Moved + " / " + g.Queued);
            if (!string.IsNullOrEmpty(Plugin.LogisticsNearGrid)) Pair(T("W pobliżu:", "Nearby:"), Plugin.LogisticsNearGrid);   // v35
            if (!string.IsNullOrEmpty(g.ScriptName)) Pair(T("Rafinerie:", "Refineries:"), T("skrypt PB ", "PB script ") + g.ScriptName);
            else if (!string.IsNullOrEmpty(g.PrimaryOre)) Pair(T("Rafinerie najpierw:", "Refining first:"), g.PrimaryOre);
            if ((m?.Autocraft ?? true) && !string.IsNullOrEmpty(g.AsmWarning)) Text(g.AsmWarning, warn);
            if (g.Unreachable.Count > 0)
                Text(T("Bez konwejera: ", "No conveyor: ") + string.Join(", ", g.Unreachable.Take(2)) + (g.Unreachable.Count > 2 ? " ..." : ""), warn);
            for (int i = 0; i < Limit(e, g.Recent.Count); i++) Text("  " + g.Recent[i], text);
        }

        void Autocrafting(ElementCfg e, Ctx c)
        {
            if (e.FromPlugin)
            {
                var own = PluginAuto(c);
                if (own == null) { Text(T("Brak przedmiotów do pokazania (/data » Logistyka)", "Nothing to show (/data » Logistics)"), warn); return; }
                if (c.Profile?.Magazyn?.Autocraft != true) Text(T("Autocrafting w Logistyce wyłączony", "Autocrafting in Logistics is off"), warn);
                AutoRows(e, own);
                return;
            }
            var list = c.Autocrafting(e.Text);
            if (list == null) { Text(T("Brak LCD z '", "No LCD with '") + e.Text + T("' w nazwie", "' in name"), warn); return; }
            AutoRows(e, list);
        }

        void AutoRows(ElementCfg e, List<AutoEntry> list)
        {
            IEnumerable<AutoEntry> src = list;
            if (e.OnlyMissing) src = src.Where(a => a.Current < a.Wanted);
            var all = src.ToList();
            int parts = Math.Max(1, e.Parts);
            int per = (all.Count + parts - 1) / parts;
            int start = Math.Min(all.Count, Math.Max(0, e.Part) * per);
            int end = Math.Min(all.Count, start + per);
            if (all.Count == 0 && e.Part == 0) { Text(e.OnlyMissing ? T("Wszystko jest", "Nothing missing") : T("(pusto)", "(empty)"), text); return; }
            for (int i = start; i < end; i++)
            {
                var a = all[i];
                string name = e.GameNames ? Ctx.GameName(a.Name) : a.Name;
                string right = a.Current.ToString("0.##", Inv) + " " + a.Op + " " + a.Wanted.ToString("0.##", Inv);
                if (!string.IsNullOrEmpty(a.Extra)) right += " " + a.Extra;
                Pair(name, right, a.Current < a.Wanted ? warn : value);
            }
        }

        // ------------------------------------------------------------------ bloki

        void Details(ElementCfg e, Ctx c)
        {
            var blocks = c.Match(e.Filter);
            if (string.IsNullOrWhiteSpace(e.Filter) || e.Filter.Trim() == "*") { Text(T("Details: podaj nazwę bloku", "Details: enter a block name"), warn); return; }
            if (blocks.Count == 0) { Text(T("Brak bloku: ", "No block: ") + e.Filter, warn); return; }
            bool first = true;
            foreach (var b in blocks)
            {
                if (!e.NoName)
                {
                    if (!first) Space();
                    Text(Ctx.NameOf(b), title);
                }
                first = false;
                var lines = Ctx.InfoLines(b, e.RefreshInfo);
                bool started = string.IsNullOrEmpty(e.StartText);
                int n = 0;
                for (int i = e.SkipFirst ? 1 : 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.Trim().Length == 0) continue;
                    if (!started)
                    {
                        if (line.IndexOf(e.StartText, StringComparison.Ordinal) < 0) continue;
                        started = true;
                    }
                    if (!string.IsNullOrEmpty(e.StopText) && line.IndexOf(e.StopText, StringComparison.Ordinal) >= 0) break;
                    Line(line.Trim(), e.AlignNumbers, text);
                    n++;
                    if (e.MaxLines > 0 && n >= e.MaxLines) break;
                }
            }
        }

        void CustomData(ElementCfg e, Ctx c)
        {
            var blocks = c.Match(e.Filter);
            if (blocks.Count == 0) { Text(T("Brak bloku: ", "No block: ") + e.Filter, warn); return; }
            foreach (var b in blocks)
            {
                if (!e.NoName) Text(Ctx.NameOf(b), title);
                string data = (b as Ing.IMyTerminalBlock)?.CustomData ?? "";
                int n = 0;
                foreach (var raw in data.Replace("\r", "").TrimEnd('\n', ' ').Split('\n'))
                {
                    if (raw.Trim().Length == 0) { Space(); continue; }
                    Line(raw, e.AlignNumbers, text);
                    if (e.MaxLines > 0 && ++n >= e.MaxLines) break;
                }
            }
        }

        /// <summary>v87: filtr bloków jako czytelna nazwa: „G:refi” -> „refi”, „Type:Refinery” -> „Refinery”, „*” -> „Bloki”.</summary>
        static string FilterName(string f)
        {
            f = (f ?? "").Trim();
            if (f.Length == 0 || f == "*") return T("Bloki", "Blocks");
            if (f.StartsWith("G:", StringComparison.OrdinalIgnoreCase)) return f.Substring(2).Trim();
            if (f.StartsWith("Type:", StringComparison.OrdinalIgnoreCase)) return f.Substring(5).Trim();
            return f;
        }

        void Working(ElementCfg e, Ctx c)
        {
            var blocks = c.Match(e.Filter);
            if (blocks.Count == 0) { Text(T("Brak bloków: ", "No blocks: ") + e.Filter, warn); return; }
            int shown = 0, problems = 0;
            foreach (var b in blocks)
            {
                string st = Ctx.State(b, out bool bad);
                if (bad) problems++;
                if (e.OnlyProblems && !bad) continue;
                if (e.MaxLines > 0 && shown >= e.MaxLines) continue;
                Pair(Ctx.NameOf(b) + ":", st, bad ? warn : value);
                shown++;
            }
            if (e.OnlyProblems && problems == 0)
                Pair(string.IsNullOrEmpty(e.Label) ? FilterName(e.Filter) + ":" : e.Label,   // v87: nazwa grupy zamiast „{G:...}”
                     T($"wszystkie działają ({blocks.Count})", $"all working ({blocks.Count})"));
        }

        void Count(ElementCfg e, Ctx c)
        {
            var groups = c.Match(e.Filter).GroupBy(Ctx.TypeOf).OrderBy(g => g.Key);
            int n = 0;
            foreach (var g in groups)
            {
                int total = g.Count();
                int on = g.Count(b => b.IsWorking);
                string r = on == total ? total.ToString(Inv) : on + " / " + total;
                Pair(g.Key + ":", r, on < total ? warn : value);
                if (e.MaxLines > 0 && ++n >= e.MaxLines) break;
            }
            if (n == 0) Text(T("Brak bloków: ", "No blocks: ") + e.Filter, warn);
        }

        void Damage(ElementCfg e, Ctx c)
        {
            float limit = Math.Max(1f, Math.Min(100f, e.Threshold)) / 100f;
            var damaged = new List<KeyValuePair<MyCubeBlock, float>>();
            foreach (var b in c.Match(e.Filter))
            {
                float r = Ctx.IntegrityOf(b);
                if (r < limit - 0.0001f) damaged.Add(new KeyValuePair<MyCubeBlock, float>(b, r));
            }
            if (damaged.Count == 0) { Pair(T("Uszkodzenia:", "Damage:"), T("brak", "none")); return; }
            Pair(T("Uszkodzone bloki:", "Damaged blocks:"), damaged.Count.ToString(Inv), warn);
            var sorted = damaged.OrderBy(k => k.Value).ToList();
            for (int i = 0; i < Limit(e, sorted.Count); i++)
            {
                Pair("  " + Ctx.NameOf(sorted[i].Key) + ":", Fmt.Pct(sorted[i].Value), warn);
                if (e.ShowBars) Bar(sorted[i].Value, warn);
            }
        }

        void Property(ElementCfg e, Ctx c)
        {
            var blocks = c.Match(e.Filter);
            if (blocks.Count == 0) { Text(T("Brak bloku: ", "No block: ") + e.Filter, warn); return; }
            for (int i = 0; i < Limit(e, blocks.Count); i++)
            {
                string label = string.IsNullOrEmpty(e.Label) ? Ctx.NameOf(blocks[i]) + ":" : (blocks.Count > 1 ? e.Label + " " + (i + 1) + ":" : e.Label);
                Pair(label, Ctx.PropertyValue(blocks[i], e.Property));
            }
        }

        void Clock(ElementCfg e)
        {
            string s;
            try { s = DateTime.Now.ToString(string.IsNullOrEmpty(e.Text) ? "HH:mm" : e.Text, L.En ? CultureInfo.GetCultureInfo("en-GB") : CultureInfo.GetCultureInfo("pl-PL")); }
            catch { s = DateTime.Now.ToString("HH:mm"); }
            if (string.IsNullOrEmpty(e.Label)) Text(s, value, e.Center, e.Right);
            else Pair(e.Label, s);
        }

        void Lcd(ElementCfg e, Ctx c)
        {
            var panels = c.Panels(e.Text);
            if (panels.Count == 0) { Text(T("Brak LCD z '", "No LCD with '") + e.Text + T("' w nazwie", "' in name"), warn); return; }
            foreach (var p in panels)
            {
                string t;
                try { t = p.GetText() ?? ""; } catch { continue; }
                foreach (var raw in t.TrimEnd('\n', '\r', ' ').Split('\n'))
                {
                    var line = raw.TrimEnd('\r');
                    if (line.Trim().Length == 0) Space();
                    else Line(line, e.AlignNumbers, text);
                }
            }
        }

        // ------------------------------------------------------------------ podgląd bez danych

        /// <summary>Przykładowe wiersze do podglądu, gdy nie siedzisz w gridzie.</summary>
        public static List<Row> Sample(WindowCfg w)
        {
            var b = new RowBuilder(w);
            foreach (var e in w.Elements)
            {
                switch (e.Kind)
                {
                    case ElementKind.Header: b.Text(e.Text ?? "", b.title, e.Center, e.Right); break;
                    case ElementKind.Blank: b.Space(); break;
                    case ElementKind.Items:
                        b.Pair(T("Przykład 1:", "Example 1:"), "13.9 k"); b.Pair(T("Przykład 2:", "Example 2:"), "1.9 M"); break;
                    case ElementKind.CargoBar: b.Pair((string.IsNullOrEmpty(e.Label) ? T("Ładownia", "Cargo") : e.Label) + ":", "10.5 ML / 33.8 ML"); b.Bar(0.31f); break;
                    case ElementKind.Tank: b.Pair((string.IsNullOrEmpty(e.Label) ? T("Wodór", "Hydrogen") : e.Label) + ":", "210 ML / 210 ML"); b.Bar(1f); break;
                    case ElementKind.PowerSummary: b.Pair(T("Moc:", "Power:"), "134.3 MW / 2.7 GW"); break;
                    case ElementKind.PowerTime: b.Pair(T("Czas baterii:", "Battery time:"), "1h 54m 47s"); break;
                    case ElementKind.PowerDetails: b.Pair(T("Reaktory (4):", "Reactors (4):"), "66.5 MW / 2.5 GW"); b.Pair(T("Razem:", "Total:"), "115.7 MW / 2.7 GW"); break;
                    case ElementKind.PowerBalance: b.Pair(T("Produkcja prądu:", "Power output:"), "66.5 MW / 2.5 GW"); b.Pair(T("Silniki jonowe (24):", "Ion thrusters (24):"), "12 MW / 80 MW"); b.Pair(T("Działa (11):", "Weapons (11):"), "2 MW / 450 MW"); break;
                    case ElementKind.HydrogenBalance: b.Pair(T("Bilans wodoru:", "H2 balance:"), "-1.2 kL/s", b.warn); break;
                    case ElementKind.Thrust: b.Pair(T("Masa statku:", "Ship mass:"), "1.2 kt"); b.Pair(Ctx.DirNames[2] + ":", "24 MN  20 m/s²  2.04x"); break;
                case ElementKind.LogisticsLight: b.Pair(T("Logistyka:", "Logistics:"), T("działa", "on"), b.value); break;
                    case ElementKind.ProductionCalc:
                    b.Pair("Steel Plate:", "1000 / 100000", b.value);
                    b.Cols(b.text, b.title, T("Sztabka", "Ingot"), T("Brak", "Missing"), T("Ruda", "Ore"), T("Czas", "Time"));
                    b.Cols(b.text, b.value, "Fe", "1.8 M", "2.6 M", "3h 12m");
                    break;
                case ElementKind.RefineryCalc: b.Pair("Elite Refinery", "x4  100%", b.title); b.Cols(b.text, b.title, "1 k", "1x", T("czas", "time"), "6x", T("czas", "time")); b.Cols(b.text, b.value, "Fe", "700", "23s", "700", "3.9s"); break;
                    case ElementKind.Refineries: b.Pair(T("10x Rafinerie  5h 12m", "10x Refineries  5h 12m"), "U Ag Si Ni"); break;
                    case ElementKind.Autocrafting:
                        b.Pair("SteelPlate", "200372 > 200000"); b.Pair("Motor", "1200 < 5000", b.warn); break;
                    case ElementKind.Ship: b.Pair(T("Prędkość:", "Speed:"), "98.4 m/s"); b.Pair(T("Hamowanie:", "Stopping:"), "1.2 km  24s"); break;
                    default: b.Text("[" + ElementCfg.KindName(e.Kind) + "]", b.text); break;
                }
            }
            return b.rows;
        }
    }
}
