// Wygenerowane z Rafinerie_PB.cs.txt — tekst skryptu PB rafinerii wgrywany przez plugin.
namespace DaneHud
{
    internal static class RafinerieScript
    {
        internal const string Text = @"// Grid HUD & Logistics — Refineries v6.6 + reactors: 24/7 on the server (rafinerie i reaktory 24/7 na serwerze).
// v6.5: rafineria dostaje rudę dopiero, gdy jej wejście spadnie poniżej progu (refill=50 %), wtedy do pełna — bez wyrównywania
//       po równo; zmiana pierwszej rudy (kolejność, zlecenie) czyści z rafinerii inne rudy; tempo=N = praca co N-te wywołanie
//       (lżej dla serwerów z limitem PB); pomiar bonusu serwera: prawdziwa prędkość i uzysk rafinerii (linie BON| dla pluginu).
// v6.1: skan bloków i statystyki rozbite na osobne przebiegi (skoki do ~1,5 ms); opis PB pokazuje dwa najdłuższe kroki.
// v6.4: kontenery specjalne (special=Special, ustawia plugin) pomijane jak skip — skrypt nie bierze z nich uranu i nie wkłada do nich sztabek/rudy.
// v6.3: limit przeniesień z mierzonego kosztu jednego przeniesienia (~0,6 ms na krok); kolejka też z limitem; wyjścia i kolejka po kolei.
// v6.2: najdłuższe kroki liczone dopiero po ~35 s rozruchu (pierwsze wywołania funkcji gra kompiluje: 15–30 ms).
// v6.0: lekki dla serwerów z limitem czasu PB (np. 1,5 ms): Update10, a praca rozłożona na 10 kroków (jeden obieg = ~1,7 s
//       jak dawniej jeden przebieg); prędkości rafinerii i przyjmowane rudy liczone tylko przy skanie; liczba przeniesień
//       na krok sama się zmniejsza, gdy ostatni przebieg trwał > 0,8 ms (czas widać w opisie PB).
// Refinery rules (modelled on Isy's Inventory Manager, rewritten):
//  1. lista rud: najpierw kolejność z priority=, potem rudy, których sztabek jest najmniej
//  2. v6.5: zmiana pierwszej rudy (nie przez jej wyczerpanie) = inne rudy wracają z rafinerii do magazynu
//  3. v6.5: wejście rafinerii poniżej refill= % — dosypka do pełna rudą z góry listy
//  4. pierwsza ruda z listy, którą rafineria ma, idzie na początek kolejki
//  + sztabki z wyjść rafinerii do kontenerów Ingots (przy wyłączonym konwejerze gra ich nie wypycha)
//  + reaktory bazy (jak uranium balancing u Isy): bez pobierania z konwejera, dokładnie ustawiona ilość uranu,
//    nadmiar do Ingots, przy braku uranu wszystkie po równo (ten sam % celu)
// Settings in CustomData (written by the plugin: /data » Logistics):
//   priority=Uranium, Stone   ores=Ores   ingots=Ingots   skip=!manual, Locked
//   uranium=true   ularge=200   usmall=50   refill=50   tempo=1
//   recipes=Ruda:s/kg:sztabka/kg:Sztabka;...  (przepisy do pomiaru bonusu; bez tego — wbudowane vanilla)
// v5.6: zlecenia targets=ruda:kg;ruda:kg — wszystkie rafinerie przerabiają tylko pierwszą rudę ze zleceniem, aż przetopią
//       tyle kg (liczone z ubytku rudy w rafineriach), potem następną w dół; bez ilości = do wyczerpania rudy; wykonane na koniec. jobid= zmiana = od nowa.
//       ruda:kg:Sztabka = cel sztabek: aż w kontenerach będzie tyle tej sztabki.
// v5.5: postęp zleceń i pomiar rafinerii na końcu CustomData (sekcja [DaneHud-Stats]) — czyta to plugin.

const string Tag = ""[DaneHud-Rafinerie]"";
string oreKw = ""Ores"", ingotKw = ""Ingots"";
Dictionary<string, double> tgt = new Dictionary<string, double>(), doneKg = new Dictionary<string, double>(), doneFor = new Dictionary<string, double>();
List<string> tgtOrder = new List<string>();
int jobId = -1, cfgJob = 0;
string job = """", jobTxt = """", lastJob = """";
double lastDone; int lastRun;
Dictionary<string, int> stalled = new Dictionary<string, int>();   // v5.7: zlecenie bez postepu ~67 s: pomijane ~10 min, zeby nie blokowac rafinerii
Dictionary<string, string> tgtIng = new Dictionary<string, string>();
Dictionary<string, double> ingStock = new Dictionary<string, double>();
HashSet<IMyInventory> refIn = new HashSet<IMyInventory>();
Dictionary<MyItemType, double> refPrev, movedIn = new Dictionary<MyItemType, double>();
long refSig;

static double Get<K>(Dictionary<K, double> d, K k) { double v; return d.TryGetValue(k, out v) ? v : 0; }
static void Add<K>(Dictionary<K, double> d, K k, double a) { double v; d.TryGetValue(k, out v); d[k] = v + a; }

// ile rudy rafinerie przetopiły od ostatniego przebiegu: było + dosypane - zabrane - jest (rafinerie nie biorą z konwejera)
Dictionary<MyItemType, double> refOre = new Dictionary<MyItemType, double>();   // v6.0: ruda w rafineriach z Track (bez ponownego czytania)
void Track()
{
    var cur = new Dictionary<MyItemType, double>();
    refOre = cur;
    long sig = 0;
    foreach (var r in refs)
    {
        sig += r.EntityId;
        items.Clear(); r.GetInventory(0).GetItems(items);
        foreach (var it in items) Add(cur, it.Type, (double)it.Amount);
    }
    if (refPrev != null && sig == refSig)
        foreach (var p in tgtOrder)
        {
            var t = MyItemType.MakeOre(p);
            double used = Get(refPrev, t) + Get(movedIn, t) - Get(cur, t);
            if (used > 0.01) Add(doneKg, p, used);
        }
    refPrev = cur; refSig = sig; movedIn.Clear();
}

// v6.5: pomiar bonusu serwera — ile rudy rafineria naprawdę przerabia i ile sztabek z tego robi.
// Rafineria liczy się, gdy pracuje na początku i końcu odcinka nad tą samą rudą; przeniesienia skryptu są wliczone (flow),
// więc dosypka i zabieranie sztabek nie psują wyniku. Sumy na typ rafinerii, z zapominaniem (~15 min).
class Ms { public string ore = """"; public double o, i, t; public bool ok; }
Dictionary<long, Ms> meas = new Dictionary<long, Ms>();
Dictionary<IMyInventory, Dictionary<MyItemType, double>> flow = new Dictionary<IMyInventory, Dictionary<MyItemType, double>>();
HashSet<IMyInventory> refOut = new HashSet<IMyInventory>();
Dictionary<string, double[]> bon = new Dictionary<string, double[]>();   // typ rafinerii -> [s przepisu, s pracy, sztabki, sztabki wg przepisu]
Dictionary<string, double[]> rec = new Dictionary<string, double[]>();   // ruda -> [s na kg, sztabki na kg]
Dictionary<string, string> recIng = new Dictionary<string, string>();
double gameT, measT;
const string RecDefault = ""Iron:0.05:0.7:Iron;Nickel:0.66:0.4:Nickel;Cobalt:3:0.3:Cobalt;Magnesium:0.5:0.007:Magnesium;Silicon:0.6:0.7:Silicon;Silver:1:0.1:Silver;Gold:0.4:0.01:Gold;Platinum:3:0.005:Platinum;Uranium:4:0.01:Uranium"";

void Recipes(string v)
{
    rec.Clear(); recIng.Clear();
    var ic = System.Globalization.CultureInfo.InvariantCulture;
    foreach (var s in v.Split(';'))
    {
        var q = s.Split(':'); double a, b;
        if (q.Length < 4 || !double.TryParse(q[1], System.Globalization.NumberStyles.Float, ic, out a) || !double.TryParse(q[2], System.Globalization.NumberStyles.Float, ic, out b) || a <= 0) continue;
        rec[q[0].Trim()] = new[] { a, b }; recIng[q[0].Trim()] = q[3].Trim();
    }
}

double Flow(IMyInventory inv, MyItemType t)
{
    Dictionary<MyItemType, double> d;
    return flow.TryGetValue(inv, out d) ? Get(d, t) : 0;
}

void AddFlow(IMyInventory inv, MyItemType t, double a)
{
    if (!refIn.Contains(inv) && !refOut.Contains(inv)) return;
    Dictionary<MyItemType, double> d;
    if (!flow.TryGetValue(inv, out d)) { d = new Dictionary<MyItemType, double>(); flow[inv] = d; }
    Add(d, t, a);
}

void Measure()
{
    if (rec.Count == 0) Recipes(RecDefault);
    double now = gameT, f = measT > 0 ? Math.Exp(-(now - measT) / 900.0) : 1;
    measT = now;
    foreach (var b in bon.Values) for (int k = 0; k < 4; k++) b[k] *= f;
    foreach (var r in refs)
    {
        Ms s;
        if (!meas.TryGetValue(r.EntityId, out s)) { s = new Ms(); meas[r.EntityId] = s; }
        var i0 = r.GetInventory(0); var i1 = r.GetInventory(1);
        items.Clear(); i0.GetItems(items);
        string head = items.Count > 0 && items[0].Type.TypeId == ""MyObjectBuilder_Ore"" ? items[0].Type.SubtypeId : """";
        double[] rc = null; string ig = """";
        bool can = head.Length > 0 && r.IsProducing && rec.TryGetValue(head, out rc);
        double oa = 0, ia = 0;
        MyItemType ot = default(MyItemType), it = default(MyItemType);
        if (can)
        {
            ot = items[0].Type; oa = (double)i0.GetItemAmount(ot);
            recIng.TryGetValue(head, out ig);
            if (ig.Length > 0) { it = MyItemType.MakeIngot(ig); ia = (double)i1.GetItemAmount(it); }
        }
        if (can && s.ok && s.ore == head)
        {
            double dt = now - s.t, used = s.o - oa + Flow(i0, ot);
            if (dt > 0.5 && dt < 60 && used > 0)
            {
                string sub = r.BlockDefinition.SubtypeId;
                double[] b;
                if (!bon.TryGetValue(sub, out b)) { b = new double[4]; bon[sub] = b; }
                b[0] += used * rc[0]; b[1] += dt;
                double made = ig.Length > 0 ? ia - s.i - Flow(i1, it) : -1;
                if (made >= 0 && rc[1] > 0) { b[2] += made; b[3] += used * rc[1]; }
            }
        }
        s.ok = can; s.ore = head; s.o = oa; s.i = ia; s.t = now;
    }
    flow.Clear();
}

string BonText(string sep)
{
    var ic = System.Globalization.CultureInfo.InvariantCulture;
    var sb = new StringBuilder();
    foreach (var kv in bon)
    {
        var b = kv.Value;
        if (b[1] < 60) continue;
        if (sb.Length > 0) sb.Append(sep);
        sb.Append(kv.Key).Append('|').Append((b[0] / b[1]).ToString(""0.00"", ic)).Append('|').Append((b[3] > 0 ? b[2] / b[3] : 0).ToString(""0.000"", ic)).Append('|').Append(Math.Round(b[1]).ToString(ic));
    }
    return sb.ToString();
}

// v5.8: zlecenie wykonane (ruda: przetopione kg, sztabki: stan w kontenerach)
bool JobDone(string p)
{
    double lim;
    if (!tgt.TryGetValue(p, out lim)) return false;
    string ig;
    return (tgtIng.TryGetValue(p, out ig) ? Get(ingStock, ig) : Get(doneKg, p)) >= lim;
}

void Persist()
{
    var ic = System.Globalization.CultureInfo.InvariantCulture;
    var sb = new StringBuilder(""id="" + jobId + ""\n"");
    foreach (var kv in doneKg) sb.Append(kv.Key).Append('=').Append(Get(doneFor, kv.Key).ToString(""R"", ic)).Append(':').Append(kv.Value.ToString(""R"", ic)).Append('\n');
    Storage = sb.ToString();
}
public void Save() { Persist(); }
void Load()
{
    var ic = System.Globalization.CultureInfo.InvariantCulture;
    foreach (var l in (Storage ?? """").Split('\n'))
    {
        if (l.StartsWith(""id="")) { int.TryParse(l.Substring(3), out jobId); continue; }
        int e = l.IndexOf('='), c = l.IndexOf(':');
        double f, d;
        if (e > 0 && c > e && double.TryParse(l.Substring(e + 1, c - e - 1), System.Globalization.NumberStyles.Float, ic, out f) && double.TryParse(l.Substring(c + 1), System.Globalization.NumberStyles.Float, ic, out d))
        { doneFor[l.Substring(0, e)] = f; doneKg[l.Substring(0, e)] = d; }
    }
}
List<string> prio = new List<string>(), skip = new List<string> { ""!manual"", ""Locked"" };
string specialKw = """";
Dictionary<long, double> rTgt = new Dictionary<long, double>(); Dictionary<long, char> rMode = new Dictionary<long, char>();
bool IsSpecial(IMyTerminalBlock b) { return specialKw.Length > 0 && b.CustomName.IndexOf(specialKw, StringComparison.OrdinalIgnoreCase) >= 0; }
List<IMyRefinery> refs = new List<IMyRefinery>();
List<IMyReactor> reactors = new List<IMyReactor>();
bool uranium = false;
double refillPct = 50;
int tempo = 1, tick;
bool prevWork, flushing;
string prevTop = """";
double jobGive;
int flPos, rfPos, flushUntil;
double uLarge = 200, uSmall = 50;
List<IMyTerminalBlock> cargo = new List<IMyTerminalBlock>(), ores = new List<IMyTerminalBlock>(), ingots = new List<IMyTerminalBlock>();
List<MyInventoryItem> items = new List<MyInventoryItem>();
List<MyItemType> allOres = new List<MyItemType>();
int run, moves, budget;
string current = ""-"";

public Program() { Runtime.UpdateFrequency = UpdateFrequency.Update10; Load(); }

void WriteStats()
{
    var sb = new StringBuilder(""[DaneHud-Stats]\n"");
    // v5.6: postęp zleceń dla pluginu
    foreach (var p in tgtOrder)
        sb.Append(""JOB|"").Append(p).Append('|').Append(Math.Round(tgt[p]).ToString()).Append('|').Append(Math.Round(tgtIng.ContainsKey(p) ? Get(ingStock, tgtIng[p]) : Get(doneKg, p)).ToString()).Append('|').Append(p == job ? ""1"" : ""0"").Append(tgtIng.ContainsKey(p) ? ""|i"" : ""|o"").Append('\n');
    // v6.5: zmierzona prędkość (x) i uzysk (względem przepisu) rafinerii: BON|typ|x|uzysk|sekundy pomiaru
    var bt = BonText(""\nBON|"");
    if (bt.Length > 0) sb.Append(""BON|"").Append(bt).Append('\n');
    // v5.5: do CustomData (za ustawieniami) — tylko przy zmianie
    var cd = Me.CustomData;
    int mk = cd.IndexOf(""\n[DaneHud-Stats]"");
    var head = (mk >= 0 ? cd.Substring(0, mk) : cd).TrimEnd('\n', ' ');
    var full = head + ""\n"" + sb.ToString();
    if (full != cd) Me.CustomData = full;
}

List<string> Split(string v)
{
    var l = new List<string>();
    foreach (var s in v.Split(',')) if (s.Trim().Length > 0) l.Add(s.Trim());
    return l;
}

bool Skip(IMyTerminalBlock b)
{
    foreach (var k in skip) if (b.CustomName.Contains(k)) return true;
    return !b.IsFunctional || !b.IsSameConstructAs(Me);
}

void Scan()
{
    tgt.Clear(); tgtOrder.Clear(); tgtIng.Clear();
    foreach (var raw in Me.CustomData.Split('\n'))
    {
        var l = raw.Trim(); int e = l.IndexOf('=');
        if (e < 0) continue;
        string k = l.Substring(0, e).Trim().ToLower(), v = l.Substring(e + 1).Trim();
        if (k == ""priority"") prio = Split(v);
        else if (k == ""ores"") oreKw = v;
        else if (k == ""ingots"") ingotKw = v;
        else if (k == ""skip"") skip = Split(v);
        else if (k == ""special"") specialKw = v.Trim();
        else if (k == ""uranium"") uranium = v.ToLower() == ""true"";
        else if (k == ""ularge"") double.TryParse(v, out uLarge);
        else if (k == ""usmall"") double.TryParse(v, out uSmall);
        else if (k == ""refill"") { double x; if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)) refillPct = Math.Max(5, Math.Min(95, x)); }
        else if (k == ""tempo"") { int x; if (int.TryParse(v, out x)) tempo = Math.Max(1, Math.Min(10, x)); }
        else if (k == ""recipes"") { if (v.Length > 0) Recipes(v); }
        else if (k == ""targets"")
        {
            foreach (var s in v.Split(';'))
            {
                var q = s.Split(':'); double x;
                if ((q.Length == 2 || q.Length == 3) && double.TryParse(q[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x) && x > 0 && !tgt.ContainsKey(q[0].Trim())) { tgt[q[0].Trim()] = x; tgtOrder.Add(q[0].Trim()); if (q.Length == 3) tgtIng[q[0].Trim()] = q[2].Trim(); }
            }
        }
        else if (k == ""jobid"") int.TryParse(v, out cfgJob);
        else if (k == ""speeds"")
        {
            baseSpd.Clear();
            foreach (var s in v.Split(';'))
            {
                int c = s.LastIndexOf(':'); double x;
                if (c > 0 && double.TryParse(s.Substring(c + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)) baseSpd[s.Substring(0, c)] = x;
            }
        }
    }
    GridTerminalSystem.GetBlocksOfType(refs, r => !Skip(r) && r.Enabled && !IsSpecial(r));   // v6.4: rafineria Special — wejście wg jej CustomData (plugin)
    refIn.Clear(); refOut.Clear(); foreach (var r in refs) { refIn.Add(r.GetInventory(0)); refOut.Add(r.GetInventory(1)); }
    // v5.6: „Zlecenia od nowa” albo zmieniona ilość — liczymy od zera
    if (cfgJob != jobId) { if (jobId >= 0) { doneKg.Clear(); doneFor.Clear(); } jobId = cfgJob; }
    foreach (var p in new List<string>(doneKg.Keys))
    {
        double lim, f;
        if (!tgt.TryGetValue(p, out lim) || !doneFor.TryGetValue(p, out f) || Math.Abs(f - lim) > 0.5) { doneKg.Remove(p); doneFor.Remove(p); }
    }
    foreach (var kv in tgt) doneFor[kv.Key] = kv.Value;
    // v6.0: prędkość każdej rafinerii i rudy, które rafinerie przyjmują — raz przy skanie, nie przy każdej rudzie
    spdOf.Clear(); ws = 0; accept.Clear();
    var kinds = new HashSet<string>();
    foreach (var r in refs)
    {
        double s = Spd(r); spdOf[r.EntityId] = s; ws += s;
        if (kinds.Add(r.BlockDefinition.SubtypeId)) { acc.Clear(); r.GetInventory(0).GetAcceptedItems(acc); foreach (var t in acc) accept.Add(t); }
    }
}
// v6.1: skan rozbity na 3 przebiegi (rafinerie / reaktory / ładownie) — jeden pełny skan dawał skok czasu ~1,5 ms
void ScanReactors()
{
    GridTerminalSystem.GetBlocksOfType(reactors, r => !Skip(r) && r.Enabled);
    rTgt.Clear(); rMode.Clear();
    foreach (var r in reactors)
    {
        if (!IsSpecial(r)) continue;
        // v6.4: reaktor „Special” — ilość uranu z jego CustomData (Ingot/Uranium=50, 50M, 50L), jak kontener specjalny
        double t = 0; char md = 'N';
        foreach (var raw in r.CustomData.Split('\n'))
        {
            var ln = raw.Trim();
            if (!ln.StartsWith(""Ingot/Uranium="", StringComparison.OrdinalIgnoreCase)) continue;
            var v = ln.Substring(14).Trim().ToUpper();
            if (v.EndsWith(""M"") || v.EndsWith(""L"")) { md = v[v.Length - 1]; v = v.Substring(0, v.Length - 1); }
            double.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out t);
        }
        rTgt[r.EntityId] = t; rMode[r.EntityId] = md;
    }
}
double Tgt(IMyReactor r) { double t; if (rTgt.TryGetValue(r.EntityId, out t)) return t; return r.CubeGrid.GridSizeEnum == MyCubeSize.Large ? uLarge : uSmall; }
void ScanCargo()
{
    GridTerminalSystem.GetBlocksOfType<IMyCargoContainer>(cargo, c => !Skip(c) && (specialKw.Length == 0 || c.CustomName.IndexOf(specialKw, StringComparison.OrdinalIgnoreCase) < 0));
    ores.Clear(); ingots.Clear();
    foreach (var c in cargo)
    {
        if (oreKw.Length > 0 && c.CustomName.Contains(oreKw)) ores.Add(c);
        if (ingotKw.Length > 0 && c.CustomName.Contains(ingotKw)) ingots.Add(c);
    }
    if (ores.Count == 0) ores.AddRange(cargo);
    if (ingots.Count == 0) ingots.AddRange(cargo);
    // rudy, które przyjmują rafinerie (wszystkie rudy, jakie widać w ładowniach i rafineriach, + z listy)
    foreach (var c in cargo) { items.Clear(); c.GetInventory(0).GetItems(items); foreach (var it in items) if (it.Type.TypeId == ""MyObjectBuilder_Ore"" && !allOres.Contains(it.Type)) allOres.Add(it.Type); }
    foreach (var p in prio) { var t = MyItemType.MakeOre(p); if (!allOres.Contains(t)) allOres.Add(t); }
}
Dictionary<long, double> spdOf = new Dictionary<long, double>();
double ws;
HashSet<MyItemType> accept = new HashSet<MyItemType>();
List<MyItemType> acc = new List<MyItemType>();
double SpdC(IMyRefinery r) { double s; return spdOf.TryGetValue(r.EntityId, out s) ? s : 1; }

// v4: udział rudy wg prędkości rafinerii: bazowa (od pluginu, speeds=) + Productivity z modułów
Dictionary<string, double> baseSpd = new Dictionary<string, double>();
Dictionary<string, float> upg = new Dictionary<string, float>();
double Spd(IMyRefinery r)
{
    double b;
    if (!baseSpd.TryGetValue(r.BlockDefinition.SubtypeId, out b)) return 1;
    upg.Clear(); float p = 0;
    var u = r as IMyUpgradableBlock;
    if (u != null) { u.FillUpgradesDictionary(upg); upg.TryGetValue(""Productivity"", out p); }
    return Math.Max(0.01, b + p);
}

bool HasSpace(IMyInventory i) => (float)i.CurrentVolume < (float)i.MaxVolume * 0.98f;

double Move(IMyInventory src, MyInventoryItem it, IMyInventory dst, double amount)
{
    if (budget <= 0 || amount <= 0) return 0;
    if (!src.CanTransferItemTo(dst, it.Type)) return 0;
    double a = Math.Min(amount, (double)it.Amount);
    // v5.1: gra odrzuca CAŁE przeniesienie, gdy ilość się nie mieści — zmniejszamy do tego, co wejdzie
    // v6.0: najpierw od razu tyle, ile zmieści wolna objętość (zamiast do 16 prób), potem najwyżej 4 połowienia
    float iv = it.Type.GetItemInfo().Volume;
    if (iv > 0) a = Math.Min(a, Math.Floor(((double)dst.MaxVolume - (double)dst.CurrentVolume) / iv * 0.99));
    int g = 0;
    while (a > 0.5 && !dst.CanItemsBeAdded((MyFixedPoint)a, it.Type) && g++ < 4) a *= 0.5;
    if (a <= 0.5 || !dst.CanItemsBeAdded((MyFixedPoint)a, it.Type)) return 0;
    if (src.TransferItemTo(dst, it, (MyFixedPoint)a))
    {
        budget--; moves++; xf++;
        if (refIn.Contains(dst)) Add(movedIn, it.Type, a);
        if (refIn.Contains(src)) Add(movedIn, it.Type, -a);
        AddFlow(dst, it.Type, a); AddFlow(src, it.Type, -a);
        return a;
    }
    return 0;
}

IMyInventory FreeOre() { foreach (var c in ores) if (HasSpace(c.GetInventory(0))) return c.GetInventory(0); return null; }

// v6.0: praca rozłożona na kroki (Update10, krok = run % 10, obieg = run / 10 ≈ dawny jeden przebieg Update100)
//   0 skan (co 10 obiegów)   1 stan rafinerii + plan   2 sztabki z wyjść   3 reaktory   4 pełne rafinerie oddają
//   5-7 podział rudy (co trzecia rafineria)   8 kolejka   9 statystyki
int cyc;
double mv = 6, ema, peak, peakShown, perMove = 0.1;
int xf, outPos, qPos;   // v6.3: przeniesienia w tym przebiegu; miejsce, gdzie skończyły wyjścia i kolejka
string status = """";
Dictionary<MyItemType, double> total = new Dictionary<MyItemType, double>();
Dictionary<string, double> ingot = new Dictionary<string, double>();
List<MyItemType> order = new List<MyItemType>();
MyItemType top;
bool hasTop;
Dictionary<MyItemType, List<IMyInventory>> oreSrc = new Dictionary<MyItemType, List<IMyInventory>>();
double jobLeft;

// v6.1: który krok trwał najdłużej (od startu skryptu) — do wykrycia skoków czasu
string work = """";
Dictionary<string, double> maxBy = new Dictionary<string, double>();

public void Main(string arg, UpdateType src)
{
    gameT += Runtime.TimeSinceLastRun.TotalSeconds;
    // C: bezpiecznik czasu — ostatni przebieg za długi = mniej przeniesień na krok
    double last = Runtime.LastRunTimeMs;
    if (prevWork)   // v6.5: czas tylko z przebiegów, które pracowały (pominięte przez tempo= nic nie mówią)
    {
        ema = ema * 0.9 + last * 0.1; if (last > peak) peak = last;
        if (work.Length > 0 && cyc >= 20 && last > Get(maxBy, work)) maxBy[work] = last;   // v6.2: bez rozruchu (~35 s: pierwsze wywołania funkcji są kompilowane)
        // v6.3: koszt jednego przeniesienia mierzony na bieżąco (na serwerze ~0,1 ms) — na krok tyle przeniesień, ile mieści się w ~0,6 ms
        if (xf >= 3) perMove = perMove * 0.8 + last / xf * 0.2;
        if (last > 0.8) perMove *= 1.25;
        perMove = Math.Max(0.01, Math.Min(0.6, perMove));
        mv = Math.Max(1, Math.Min(15, Math.Floor(0.6 / perMove)));
    }
    // v6.5: tempo=N — pracuje tylko co N-te wywołanie (średnie obciążenie serwera N razy mniejsze)
    if (tempo > 1 && tick++ % tempo != 0) { prevWork = false; Echo(status); return; }
    prevWork = true;
    budget = (int)mv; xf = 0;
    int ph = run % 10; cyc = run / 10; run++;
    work = ""idle"";
    switch (ph)
    {
        case 0:
            if (!Me.CustomData.Contains(Tag)) Me.CustomData = Tag + ""\npriority=Stone, Platinum\nores=Ores\ningots=Ingots\nskip=!manual, Locked\n"" + Me.CustomData;
            if (cyc % 10 == 0) { work = ""scan-ref""; Scan(); }
            else if (cyc % 10 == 3) { work = ""scan-reactor""; ScanReactors(); }
            else if (cyc % 10 == 6) { work = ""scan-cargo""; ScanCargo(); }
            else if (cyc % 10 == 8) { work = ""save""; Persist(); }
            break;
        case 1:
            work = ""plan"";
            Track();
            foreach (var r in refs) if (r.UseConveyorSystem) r.UseConveyorSystem = false;
            if (refs.Count > 0) Plan();
            break;
        case 2: work = ""ingots-out""; Outputs(); break;
        case 3: work = ""reactors""; if (uranium) Reactors(); break;
        case 4: work = ""flush""; if (refs.Count > 0 && flushing) Flush(); break;
        case 5: work = ""measure""; try { Measure(); } catch (Exception) { flow.Clear(); } break;
        case 6: case 7: work = ""refill""; if (refs.Count > 0) Refill(ph - 6, 2); break;
        case 8: work = ""queue""; if (refs.Count > 0) QueueTop(); Status(); break;
        case 9:
            if (cyc % 10 == 4) { work = ""stats-write""; try { WriteStats(); } catch (Exception) { } }
            break;
    }
    Echo(status);
}

// sztabki z wyjść rafinerii do magazynu
// v5.1: większymi porcjami (od 20 kg, albo wszystko co ~30 s, albo gdy wyjście pełne w 50%) — drobne sztabki nie zjadają limitu
void Outputs()
{
    bool sweep = cyc % 18 == 0;
    // v6.3: od rafinerii, na której skończył poprzedni krok (limit przeniesień nie obsługuje ciągle tych samych)
    for (int n = 0; n < refs.Count && budget > 0; n++)
    {
        if (outPos >= refs.Count) outPos = 0;
        var o = refs[outPos].GetInventory(1);
        bool half = (float)o.CurrentVolume > (float)o.MaxVolume * 0.5f;
        items.Clear(); o.GetItems(items);
        bool done = true;
        foreach (var it in items)
        {
            if (!sweep && !half && (double)it.Amount < 20) continue;
            if (budget <= 0) { done = false; break; }
            foreach (var c in ingots)
                if (HasSpace(c.GetInventory(0)) && Move(o, it, c.GetInventory(0), (double)it.Amount) > 0) break;
        }
        if (done) outPos++;
    }
}

double Amt(MyItemType t) { double v; total.TryGetValue(t, out v); return v; }

// ile jest rudy (magazyn + rafinerie) i sztabek, lista rud, pierwsza ruda
void Plan()
{
    total = new Dictionary<MyItemType, double>();
    ingot = new Dictionary<string, double>();
    oreSrc.Clear();
    foreach (var c in cargo)
    {
        items.Clear(); c.GetInventory(0).GetItems(items);
        bool isOre = ores.Contains(c);
        foreach (var it in items)
        {
            if (it.Type.TypeId == ""MyObjectBuilder_Ore"")
            {
                if (!isOre) continue;
                Add(total, it.Type, (double)it.Amount);
                // v6.5: gdzie leży która ruda — dosypka nie przeszukuje wszystkich kontenerów
                List<IMyInventory> l;
                if (!oreSrc.TryGetValue(it.Type, out l)) { l = new List<IMyInventory>(); oreSrc[it.Type] = l; }
                var ci = c.GetInventory(0);
                if (!l.Contains(ci)) l.Add(ci);
            }
            else if (it.Type.TypeId == ""MyObjectBuilder_Ingot"") Add(ingot, it.Type.SubtypeId, (double)it.Amount);
        }
    }
    foreach (var kv in refOre) Add(total, kv.Key, kv.Value);   // v6.0: z Track, bez ponownego czytania rafinerii

    // 1. lista rud
    order = new List<MyItemType>();
    ingStock = ingot;
    // v5.6: pierwsze niedokończone zlecenie, na które jest ruda — tylko ona
    job = """"; jobTxt = """"; jobLeft = 0;
    // v5.8: kolejka w dol: ilosc = do wykonania, bez ilosci = do wyczerpania rudy (wtedy zwykly tryb od tej pozycji)
    foreach (var p in prio)
    {
        if (!tgt.ContainsKey(p)) { if (Amt(MyItemType.MakeOre(p)) >= 50 * refs.Count) break; continue; }
        string ig; bool im = tgtIng.TryGetValue(p, out ig);
        double lim = tgt[p], d = im ? Get(ingot, ig) : Get(doneKg, p);
        if (d >= lim || Amt(MyItemType.MakeOre(p)) < 1) continue;
        int until;
        if (stalled.TryGetValue(p, out until)) { if (cyc < until) continue; stalled.Remove(p); }
        double prog = Get(doneKg, p);
        if (p != lastJob || Math.Abs(prog - lastDone) > 0.01) { lastJob = p; lastDone = prog; lastRun = cyc; }
        else if (cyc - lastRun > 40) { stalled[p] = cyc + 360; lastJob = """"; continue; }
        job = p; jobLeft = im ? double.MaxValue : lim - d;
        jobTxt = ""\nZlecenie / Job: "" + p + "" "" + Math.Round(d) + "" / "" + Math.Round(lim) + (im ? "" kg "" + ig + "" ingots"" : "" kg ore"");
        break;
    }
    if (job.Length > 0) order.Add(MyItemType.MakeOre(job));
    else
    {
        // v5.8: wykonane zlecenia zawsze na koniec — kolejka idzie w dol i nie wraca na gore
        var last = new List<MyItemType>();
        foreach (var p in prio)
        {
            var t = MyItemType.MakeOre(p);
            if (JobDone(p)) { if (!last.Contains(t)) last.Add(t); }
            else if (!order.Contains(t)) order.Add(t);
        }
        foreach (var t in allOres.Where(x => !order.Contains(x) && !last.Contains(x)).OrderBy(x => Get(ingot, x.SubtypeId))) order.Add(t);
        foreach (var t in last) if (!order.Contains(t)) order.Add(t);
    }
    // v6.0: rudy przyjmowane przez rafinerie (zbiór ze skanu) albo już w nich leżące
    order = order.Where(t => accept.Count == 0 || accept.Contains(t) || Get(refOre, t) > 0).ToList();

    hasTop = false; top = default(MyItemType);
    if (job.Length > 0 && order.Count > 0) { top = order[0]; hasTop = true; }
    else foreach (var t in order) if (Amt(t) >= 50 * refs.Count) { top = t; hasTop = true; break; }
    current = hasTop ? top.SubtypeId : ""-"";
    // v6.5: zlecenie na kg rudy — dosypać najwyżej tyle, ile zostało (minus to, co już leży w rafineriach)
    jobGive = job.Length > 0 && !tgtIng.ContainsKey(job) ? jobLeft - Get(refOre, MyItemType.MakeOre(job)) : double.MaxValue;
    // v6.5: zmiana pierwszej rudy (kolejność, zlecenie) — inne rudy wychodzą z rafinerii; gdy poprzednia się wyczerpała, resztki zostają
    string nt = hasTop ? top.SubtypeId : """";
    if (nt != prevTop)
    {
        if (nt.Length > 0 && prevTop.Length > 0 && Amt(MyItemType.MakeOre(prevTop)) >= 50 * refs.Count) { flushing = true; flushUntil = cyc + 70; }
        prevTop = nt;
    }
}

// 2. v6.5: po zmianie pierwszej rudy inne rudy wracają z rafinerii do magazynu (wtedy od razu dosypka nowej)
void Flush()
{
    if (!hasTop || cyc > flushUntil) { flushing = false; return; }   // ~2 min bez skutku (np. brak połączenia) — koniec
    bool any = false;
    for (int n = 0; n < refs.Count; n++)
    {
        if (flPos >= refs.Count) flPos = 0;
        var inv = refs[flPos].GetInventory(0);
        items.Clear(); inv.GetItems(items);
        foreach (var it in items)
        {
            if (it.Type == top || it.Type.TypeId != ""MyObjectBuilder_Ore"") continue;
            any = true;
            if (budget <= 0) return;
            var dst = FreeOre();
            if (dst == null) { flushing = false; return; }   // magazyn rud pełny — nie ma gdzie oddać
            Move(inv, it, dst, (double)it.Amount);
        }
        if (budget <= 0) return;
        flPos++;
    }
    if (!any) flushing = false;
}

// 3. v6.5: wejście poniżej refill= % — dosypka do pełna, rudy po kolei z listy (bez wyrównywania między rafineriami)
void Refill(int part, int parts)
{
    double lim = refillPct / 100.0;
    for (int n = part; n < refs.Count && budget > 0; n += parts)
    {
        int i = (rfPos + n) % refs.Count;
        var inv = refs[i].GetInventory(0);
        if ((double)inv.CurrentVolume >= (double)inv.MaxVolume * lim) continue;
        foreach (var t in order)
        {
            if (budget <= 0 || !HasSpace(inv)) break;
            bool isJob = job.Length > 0 && t.SubtypeId == job;
            double want = isJob ? jobGive : double.MaxValue;
            List<IMyInventory> src;
            if (want <= 1 || !oreSrc.TryGetValue(t, out src)) continue;
            foreach (var ci in src)
            {
                if (want <= 1 || budget <= 0 || !HasSpace(inv)) break;
                var it = ci.FindItem(t);
                if (!it.HasValue) continue;
                double got = Move(ci, it.Value, inv, want);
                if (isJob) { want -= got; jobGive -= got; }
            }
        }
    }
    if (part == parts - 1) rfPos = (rfPos + 1) % Math.Max(1, refs.Count);
}

// 4. pierwsza ruda z listy na początek kolejki
void QueueTop()
{
    // v6.3: przesunięcie w kolejce też kosztuje jak przeniesienie — z limitem, od rafinerii, na której skończył poprzedni krok
    for (int n = 0; n < refs.Count && budget > 0; n++)
    {
        if (qPos >= refs.Count) qPos = 0;
        var inv = refs[qPos++].GetInventory(0);
        items.Clear(); inv.GetItems(items);
        if (items.Count < 2) continue;
        foreach (var t in order)
        {
            int idx = items.FindIndex(x => x.Type == t);
            if (idx < 0) continue;
            if (idx > 0) { inv.TransferItemTo(inv, idx, 0, true); budget--; xf++; }
            break;
        }
    }
}

// reaktory jak uranium balancing u Isy: dokładnie cel, nadmiar do Ingots, przy braku po równo
void Reactors()
{
    if (reactors.Count == 0) return;
    var fuel = MyItemType.MakeIngot(""Uranium"");
    double sumHave = 0, sumTarget = 0;
    foreach (var r in reactors)
    {
        if (r.UseConveyorSystem) r.UseConveyorSystem = false;
        var inv = r.GetInventory(0);
        double target = Tgt(r);
        if (target <= 0) continue;
        char md; rMode.TryGetValue(r.EntityId, out md);
        double have = (double)inv.GetItemAmount(fuel);
        double tol = Math.Max(0.05, target * 0.01);
        if (have > target + tol && md != 'M')
        {
            var it = inv.FindItem(fuel);
            if (it.HasValue)
                foreach (var c in ingots)
                    if (HasSpace(c.GetInventory(0)) && Move(inv, it.Value, c.GetInventory(0), have - target) > 0) break;
        }
        else if (have < target - tol && md != 'L')
        {
            double need = target - have;
            foreach (var c in ingots.Concat(cargo))
            {
                if (need <= 0.05) break;
                var ci = c.GetInventory(0);
                var it = ci.FindItem(fuel);
                if (it.HasValue) need -= Move(ci, it.Value, inv, need);
            }
        }
        if (rTgt.ContainsKey(r.EntityId)) continue;   // Special: własna ilość, bez wyrównywania
        sumHave += (double)inv.GetItemAmount(fuel); sumTarget += target;
    }
    if (sumTarget <= 0 || sumHave >= sumTarget * 0.999) return;
    double ratio = sumHave / sumTarget;
    foreach (var a in reactors)
    {
        if (rTgt.ContainsKey(a.EntityId)) continue;
        var ai = a.GetInventory(0);
        double aWant = ratio * Tgt(a);
        foreach (var b in reactors)
        {
            if (a == b || rTgt.ContainsKey(b.EntityId)) continue;
            var bi = b.GetInventory(0);
            double bWant = ratio * Tgt(b);
            double give = Math.Min(bWant - (double)bi.GetItemAmount(fuel), (double)ai.GetItemAmount(fuel) - aWant);
            if (give <= 0.05) continue;
            var it = ai.FindItem(fuel);
            if (it.HasValue) Move(ai, it.Value, bi, give);
        }
    }
}

void Status()
{
    peakShown = peak; peak = 0;
    var ic = System.Globalization.CultureInfo.InvariantCulture;
    var bt = BonText(""; "");
    status = ""Grid HUD & Logistics: Refineries v6.6 + reactors\nRefineries / Rafinerie: "" + refs.Count + ""\nReactors / Reaktory: "" + (uranium ? reactors.Count.ToString() : ""off"") + ""\nKontenery rud: "" + ores.Count + "", sztabek: "" + ingots.Count +
         ""\nNajpierw: "" + current + jobTxt + (flushing ? ""\nCzyszczenie po zmianie / Flushing..."" : """") + ""\nPrzeniesienia: "" + moves +
         ""\nDosypka / Refill: < "" + refillPct.ToString(""0"", ic) + ""%, tempo: "" + tempo +
         (bt.Length > 0 ? ""\nZmierzone / Measured (typ|x|uzysk|s): "" + bt : """") +
         ""\nCzas / Run time: avg "" + ema.ToString(""0.000"", ic) + "" ms, max "" + peakShown.ToString(""0.000"", ic) + "" ms, limit "" + (int)mv + ""/krok"" +
         (cyc < 20 ? ""\nNajdluzej / Slowest: (rozruch / warm-up)"" : ""\nNajdluzej / Slowest: "" + string.Join("", "", maxBy.OrderByDescending(x => x.Value).Take(2).Select(x => x.Key + "" "" + x.Value.ToString(""0.00"", ic) + "" ms"")));
}
";
    }
}
