using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Sandbox.Graphics.GUI;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Plugins;
using VRage.Utils;

namespace DaneHud
{
    /// <summary>
    /// DaneHud — okna z danymi grida, w którym siedzisz, rysowane na HUD (zamiast Automatic LCDs 2 + HudLcd):
    /// rudy, sztabki, ładownie, zbiorniki, moc, wodór, ciąg silników, rafinerie (jedna linia), autocrafting Isy.
    /// /data = ustawienia (6 okien, każde z własną listą elementów, położeniem, czcionką i kolorami).
    /// </summary>
    internal class Snapshot
    {
        public List<WindowCfg> Windows;
        public List<Row>[] Rows;
    }

    public class Plugin : IPlugin
    {
        internal const string Version = "33.2";
        internal static Config Cfg;
        internal static volatile Snapshot Shown;      // okna i wiersze do narysowania (null = nic)
        internal static bool Seated;
        internal static long GridId;                  // grid, w którym ostatnio siedziałeś
        internal static string GridName = "";
        internal static GridProfile ActiveProfile;    // profil grida, w którym siedzisz (null = szablon)
        long magazynGrid;
        internal static volatile bool Dirty;

        static readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();
        IMySession hooked;
        IMyUtilities hookedUtil;   // v26: wypisujemy się z tego samego obiektu, do którego się zapisaliśmy
        Overlay overlay;
        int tick;

        public void Init(object gameInstance)
        {
            Cfg = Config.Load();
            VirtualTerminal.Apply();
            MyLog.Default.WriteLine("DaneHud v" + Version + " loaded");
        }

        public void OpenConfigDialog()
        {
            if (MainScreen.Open != null && MainScreen.Open.State != MyGuiScreenState.CLOSED && MainScreen.Open.State != MyGuiScreenState.CLOSING) return;   // v26: tylko jedno menu naraz
            MyGuiSandbox.AddScreen(new MainScreen(Cfg ?? (Cfg = Config.Load())));
        }

        public void Dispose()
        {
            Magazyn.I.Release();
            Unhook();
        }

        public void Update()
        {
            while (mainThread.TryDequeue(out var a))
                try { a(); } catch (Exception e) { Log("main: " + e); }

            var s = MyAPIGateway.Session;
            if (s == null || s.Player == null || MyAPIGateway.Utilities == null)
            {
                if (hooked != null) Unhook();
                return;
            }
            if (!ReferenceEquals(s, hooked))
            {
                Unhook();
                // v26: po ponownym połączeniu (kick/SeamlessClient) stara subskrypcja zostawała — /data otwierał 6 okien
                MyAPIGateway.Utilities.MessageEntered -= OnMessage;
                MyAPIGateway.Utilities.MessageEntered += OnMessage;
                hookedUtil = MyAPIGateway.Utilities;
                hooked = s;
                try { overlay = new Overlay(); MyGuiSandbox.AddScreen(overlay); } catch (Exception e) { Log("overlay: " + e); overlay = null; }
            }
            // v60: skróty klawiszowe
            try
            {
                switch (Hotkeys.Pressed(Cfg))
                {
                    case "toggle":
                        Cfg.Visible = !Cfg.Visible; Cfg.Save(); Dirty = true;
                        MyAPIGateway.Utilities.ShowNotification(Cfg.Visible ? L.T("Okna widoczne", "Windows visible") : L.T("Okna ukryte", "Windows hidden"), 1500);
                        break;
                    case "menu": OpenConfigDialog(); break;
                }
            }
            catch (Exception e) { LogOnce("hotkeys", e); }

            if (Render.NeedSave) { Render.NeedSave = false; try { Cfg.Save(); } catch (Exception e) { Log("save: " + e); } }
            if (++tick % Math.Max(10, Cfg.RefreshTicks) == 0 || Dirty) Refresh();
        }

        /// <summary>v35: Logistyka działa na gridzie w pobliżu (nie siedzisz w nim).</summary>
        internal static string LogisticsNearGrid = "";
        /// <summary>v36: nazwa grida, na którym Logistyka teraz działa ("" = nie działa).</summary>
        internal static string LogisticsGridName = "";
        /// <summary>v36: stoisz w zasięgu grida z Logistyką — rysujemy tylko wskaźniki Logistyki z jego okien.</summary>
        internal static bool Standing;

        static DateTime vtSwitch;

        static int vtIdx;

        void Refresh()
        {
            Dirty = false;
            Ctx ctx = null;
            try { ctx = Ctx.Collect(); } catch (Exception e) { LogOnce("collect", e); }
            Seated = ctx != null;
            GridProfile profile = null;
            if (ctx != null)
            {
                GridId = ctx.Grid.EntityId;
                GridName = ctx.Grid.CustomName ?? "";
                profile = Cfg.PerGrid ? Cfg.FindProfile(GridId, GridName) : null;
                ActiveProfile = profile;
                ctx.Profile = profile;
            }
            else
            {
                Shown = null;
                ActiveProfile = null;
            }

            // Logistyka: grid, w którym siedzisz (gdy ma ją włączoną), a inaczej najbliższy grid z Logistyką w zasięgu
            Ctx lctx = null;
            MagazynCfg lmag = null;
            var mag = profile?.Magazyn;
            if (ctx != null && mag != null && mag.Enabled) { lctx = ctx; lmag = mag; }
            else if (Cfg.LogisticsRangeKm > 0)
            {
                try
                {
                    lctx = Ctx.CollectNear(Cfg.LogisticsRangeKm * 1000.0, Cfg, out var np);
                    lmag = np?.Magazyn;
                }
                catch (Exception e) { LogOnce("near", e); lctx = null; }
            }
            if (lctx != null && lmag != null)
            {
                long lid = lctx.Grid.EntityId;
                if (magazynGrid != lid) { Magazyn.I.Release(); magazynGrid = lid; }
                LogisticsNearGrid = ReferenceEquals(lctx, ctx) ? "" : (lctx.Grid.CustomName ?? "");
                LogisticsGridName = lctx.Grid.CustomName ?? "?";
                string mainName = null;
                try { mainName = Magazyn.ConnectedMain(lctx, lmag); } catch (Exception e) { LogOnce("main", e); }
                if (mainName != null) Magazyn.I.Pause(mainName);   // v39: baza poboczna połączona z główną
                else try { Magazyn.I.Run(lctx, lmag); } catch (Exception e) { LogOnce("magazyn", e); }
            }
            else
            {
                Magazyn.I.Release();
                magazynGrid = 0;
                LogisticsNearGrid = "";
                LogisticsGridName = "";
            }

            bool mp = MyAPIGateway.Multiplayer != null && !MyAPIGateway.Multiplayer.IsServer;
            long vt = lctx != null && lmag != null && Cfg.LiveInventory && mp ? lctx.TerminalEntityId() : 0;
            Standing = false;
            if (ctx == null && Cfg.Visible && lctx != null && lmag != null)
            {
                // stoisz w zasięgu: z okien profilu tego grida tylko wiersze „Logistyka: wskaźnik”
                var np = Cfg.PerGrid ? Cfg.FindProfile(lctx.Grid.EntityId, lctx.Grid.CustomName ?? "") : null;
                var ws = np != null ? np.Windows : Cfg.Windows;
                var lr = new List<Row>[ws.Count];
                bool any = false;
                for (int i = 0; i < ws.Count; i++)
                {
                    if (!ws[i].Enabled) continue;
                    try { lr[i] = RowBuilder.Build(ws[i], lctx, ElementKind.LogisticsLight); } catch (Exception e) { LogOnce("light" + i, e); }
                    if (lr[i] != null) any = true;
                }
                Shown = any ? new Snapshot { Windows = ws, Rows = lr } : null;
                Standing = any;
                VirtualTerminal.EntityId = vt;
                return;
            }
            if (ctx == null || !Cfg.Visible)
            {
                Shown = null;
                VirtualTerminal.EntityId = vt;
                return;
            }
            var windows = profile != null ? profile.Windows : Cfg.Windows;

            var rows = new List<Row>[windows.Count];
            bool needInv = false;
            var remotes = new Dictionary<long, Ctx>();      // v38: okna z danymi innych gridow (jeden odczyt na grid)
            var remoteInv = new List<long>();
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                if (!w.Enabled) continue;
                bool inv = false;
                foreach (var e in w.Elements)
                    if (e.Kind == ElementKind.Items || e.Kind == ElementKind.CargoBar || e.Kind == ElementKind.Refineries ||
                        e.Kind == ElementKind.PowerTime || e.Kind == ElementKind.Amount || e.Kind == ElementKind.Autocrafting ||
                        e.Kind == ElementKind.RefineryCalc || e.Kind == ElementKind.ProductionCalc)
                        inv = true;
                var wctx = ctx;
                if (w.SourceGridId != 0 || !string.IsNullOrEmpty(w.SourceGridName))
                {
                    if (!remotes.TryGetValue(w.SourceGridId, out wctx))
                    {
                        try { wctx = Ctx.ForRemote(w.SourceGridId, w.SourceGridName, Cfg); } catch (Exception e) { LogOnce("remote", e); wctx = null; }
                        remotes[w.SourceGridId] = wctx;
                        if (wctx != null && wctx.Grid.EntityId != w.SourceGridId && wctx.Grid.EntityId != 0)
                        {
                            w.SourceGridId = wctx.Grid.EntityId;   // grid wklejony na nowo / po restarcie serwera: nowe Id
                            Render.NeedSave = true;
                        }
                    }
                    if (wctx == null)
                    {
                        rows[i] = RowBuilder.Message(w, (string.IsNullOrEmpty(w.SourceGridName) ? "?" : w.SourceGridName) + ": " + Ctx.NoLink);
                        continue;
                    }
                    if (inv && mp && Cfg.LiveInventory) { long t = wctx.TerminalEntityId(); if (t != 0 && !remoteInv.Contains(t)) remoteInv.Add(t); }
                }
                else if (inv) needInv = true;
                try { rows[i] = RowBuilder.Build(w, wctx); }
                catch (Exception e) { LogOnce("rows" + i, e); }
            }
            Shown = new Snapshot { Windows = windows, Rows = rows };

            // wirtualny terminal: grid Logistyki ma pierwszeństwo, inaczej grid, w którym siedzisz (gdy okna potrzebują ładowni)
            if (vt == 0 && Cfg.LiveInventory && needInv && mp) vt = ctx.Controller.EntityId;
            // v38: serwer przysyla ladownie jednego grida naraz — na zmiane: co drugi odczyt (~3 s) kolejny grid z okien
            if (remoteInv.Count > 0)
            {
                var order = new List<long>();
                foreach (var r in remoteInv) { if (vt != 0) order.Add(vt); order.Add(r); }
                if ((DateTime.UtcNow - vtSwitch).TotalSeconds >= 3) { vtSwitch = DateTime.UtcNow; vtIdx++; }
                vt = order[vtIdx % order.Count];
            }
            VirtualTerminal.EntityId = vt;
        }

        /// <summary>Wiersze okna do podglądu w menu (null = okno nie jest teraz pokazywane).</summary>
        internal static List<Row> RowsOf(WindowCfg w)
        {
            var s = Shown;
            if (s == null) return null;
            int i = s.Windows.IndexOf(w);
            return i >= 0 && i < s.Rows.Length ? s.Rows[i] : null;
        }

        void Unhook()
        {
            Magazyn.I.Release();
            VirtualTerminal.EntityId = 0;
            Seated = false;
            Shown = null;
            try { overlay?.CloseScreenNow(false); } catch { }
            overlay = null;
            try { if (hookedUtil != null) hookedUtil.MessageEntered -= OnMessage; } catch { }
            try { if (MyAPIGateway.Utilities != null) MyAPIGateway.Utilities.MessageEntered -= OnMessage; } catch { }
            WcApi.Release();   // v33.2
            hookedUtil = null;
            hooked = null;
        }

        void OnMessage(string text, ref bool sendToOthers)
        {
            if (text == null) return;
            var t = text.Trim().ToLowerInvariant();
            string cmd = t.StartsWith("/data") ? "/data" : t.StartsWith("/dane") ? "/dane" : null;   // /dane = stary alias
            if (cmd == null || (t.Length > 5 && t[5] != ' ')) return;
            sendToOthers = false;
            var arg = t.Length > 5 ? t.Substring(5).Trim() : "";
            if (arg == "" || arg == "opcje" || arg == "menu")
                mainThread.Enqueue(OpenConfigDialog);   // po zamknięciu czatu
            else if (arg == "ukryj" || arg == "off" || arg == "hide")
                mainThread.Enqueue(() => { Cfg.Visible = false; Cfg.Save(); Dirty = true; Chat(L.T("Okna ukryte (/data pokaz = przywróć).", "Windows hidden (/data show = restore).")); });
            else if (arg == "pokaz" || arg == "pokaż" || arg == "on" || arg == "show")
                mainThread.Enqueue(() => { Cfg.Visible = true; Cfg.Save(); Dirty = true; Chat(L.T("Okna widoczne.", "Windows visible.")); });
            else if (arg == "en" || arg == "english")
                mainThread.Enqueue(() => { Cfg.Language = 1; Cfg.Save(); Dirty = true; Chat("Language: English."); });
            else if (arg == "pl" || arg == "polski")
                mainThread.Enqueue(() => { Cfg.Language = 0; Cfg.Save(); Dirty = true; Chat("Język: polski."); });
            else
                Chat(L.T("/data — ustawienia okien; /data ukryj — schowaj okna; /data pokaz — pokaż; /data en — English.",
                         "/data — window settings; /data hide — hide windows; /data show — show; /data pl — polski."));
        }

        internal static void Chat(string msg)
        {
            try { MyAPIGateway.Utilities?.ShowMessage("Grid HUD", msg); } catch { }
        }

        // ------------------------------------------------------------------ log

        static readonly HashSet<string> logged = new HashSet<string>();

        internal static void LogOnce(string key, Exception e)
        {
            if (logged.Add(key)) Log(key + ": " + e);
        }

        internal static void Log(string msg)
        {
            try
            {
                MyLog.Default.WriteLine("DaneHud: " + msg);
                var path = Path.Combine(Config.PluginsDir, "DaneHud.log");
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + Environment.NewLine);
            }
            catch { }
        }
    }
}
