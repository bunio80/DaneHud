using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRageMath;

namespace DaneHud
{
    // ====================================================================== v60: skróty klawiszowe (zamiast wpisywania /data …)

    internal static class Hotkeys
    {
        internal static readonly string[] Actions = { "toggle", "menu" };

        internal static string Title(string a)
        {
            switch (a)
            {
                case "toggle": return L.T("Pokaż / ukryj okna (/data pokaz, /data ukryj)", "Show / hide windows (/data show, /data hide)");
                case "menu": return L.T("Otwórz menu /data", "Open the /data menu");
            }
            return a;
        }

        // klawisze do wyboru (bez myszy i modyfikatorów)
        internal static readonly List<MyKeys> Keys = BuildKeys();
        static List<MyKeys> BuildKeys()
        {
            var l = new List<MyKeys> { MyKeys.None };
            for (var k = MyKeys.A; k <= MyKeys.Z; k++) l.Add(k);
            for (var k = MyKeys.D0; k <= MyKeys.D9; k++) l.Add(k);
            for (var k = MyKeys.F1; k <= MyKeys.F12; k++) l.Add(k);
            for (var k = MyKeys.NumPad0; k <= MyKeys.NumPad9; k++) l.Add(k);
            l.AddRange(new[] { MyKeys.Insert, MyKeys.Delete, MyKeys.Home, MyKeys.End, MyKeys.PageUp, MyKeys.PageDown, MyKeys.Pause,
                MyKeys.OemTilde, MyKeys.OemMinus, MyKeys.OemPlus, MyKeys.OemOpenBrackets, MyKeys.OemCloseBrackets, MyKeys.OemSemicolon, MyKeys.OemQuotes,
                MyKeys.OemComma, MyKeys.OemPeriod, MyKeys.OemQuestion, MyKeys.OemPipe, MyKeys.Multiply, MyKeys.Add, MyKeys.Subtract, MyKeys.Divide, MyKeys.Decimal });
            return l;
        }

        internal static string KeyName(MyKeys k) => k == MyKeys.None ? L.T("— brak —", "— none —") : k.ToString();

        // zapis: „akcja=Ctrl+Shift+Alt+Klawisz”
        internal static void Parse(string v, out bool ctrl, out bool shift, out bool alt, out MyKeys key)
        {
            ctrl = shift = alt = false; key = MyKeys.None;
            foreach (var p in (v ?? "").Split('+'))
            {
                var t = p.Trim();
                if (t == "Ctrl") ctrl = true; else if (t == "Shift") shift = true; else if (t == "Alt") alt = true;
                else { MyKeys k; if (Enum.TryParse(t, out k)) key = k; }
            }
        }

        internal static string Make(bool ctrl, bool shift, bool alt, MyKeys key) =>
            key == MyKeys.None ? "" : (ctrl ? "Ctrl+" : "") + (shift ? "Shift+" : "") + (alt ? "Alt+" : "") + key;

        internal static string Get(Config c, string action)
        {
            foreach (var e in c.Hotkeys) { int i = e.IndexOf('='); if (i > 0 && e.Substring(0, i) == action) return e.Substring(i + 1); }
            return "";
        }

        internal static void Set(Config c, string action, string value)
        {
            c.Hotkeys.RemoveAll(e => e.StartsWith(action + "="));
            if (!string.IsNullOrEmpty(value)) c.Hotkeys.Add(action + "=" + value);
        }

        /// <summary>Wywoływane co klatkę: skrót wciśnięty w grze (bez otwartego czatu/menu) — akcja.</summary>
        internal static string Pressed(Config c)
        {
            var input = MyInput.Static;
            if (input == null || c == null || c.Hotkeys.Count == 0) return null;
            var focus = MyScreenManager.GetScreenWithFocus();
            if (focus == null || !(focus is Sandbox.Game.Gui.MyGuiScreenGamePlay)) return null;   // czat, terminal, menu — nic
            foreach (var e in c.Hotkeys)
            {
                int i = e.IndexOf('=');
                if (i <= 0) continue;
                bool ctrl, shift, alt; MyKeys key;
                Parse(e.Substring(i + 1), out ctrl, out shift, out alt, out key);
                if (key == MyKeys.None || !input.IsNewKeyPressed(key)) continue;
                if (input.IsAnyCtrlKeyPressed() != ctrl || input.IsAnyShiftKeyPressed() != shift || input.IsAnyAltKeyPressed() != alt) continue;
                return e.Substring(0, i);
            }
            return null;
        }
    }

    internal class HotkeyScreen : DialogBase
    {
        readonly Config cfg;

        public HotkeyScreen(Config cfg) : base(new Vector2(0.8f, 0.62f))
        {
            this.cfg = cfg;
            EnabledBackgroundFade = true;
            RecreateControls(true);
        }

        public override string GetFriendlyName() => "DaneHudHotkeys";

        public override void RecreateControls(bool constructor)
        {
            base.RecreateControls(constructor);
            AddCaption(T("Skróty klawiszowe", "Hotkeys"));
            float y = -0.2f;
            Label(-0.37f, y - 0.05f, T("Działają w grze, gdy nie jest otwarty czat, terminal ani menu. Klawisz „— brak —” = skrót wyłączony.",
                                       "Work in game when no chat, terminal or menu is open. Key \"— none —\" = hotkey off."), 0.6f);
            var names = Hotkeys.Keys.Select(Hotkeys.KeyName).ToList();
            foreach (var a in Hotkeys.Actions)
            {
                var act = a;
                bool ctrl, shift, alt; MyKeys key;
                Hotkeys.Parse(Hotkeys.Get(cfg, act), out ctrl, out shift, out alt, out key);
                Label(-0.37f, y, Hotkeys.Title(act), 0.66f);
                y += 0.04f;
                bool c0 = ctrl, s0 = shift, a0 = alt; MyKeys k0 = key;
                Action save = () => Hotkeys.Set(cfg, act, Hotkeys.Make(c0, s0, a0, k0));
                Check(-0.35f, y, "Ctrl", c0, v => { c0 = v; save(); });
                Check(-0.23f, y, "Shift", s0, v => { s0 = v; save(); });
                Check(-0.11f, y, "Alt", a0, v => { a0 = v; save(); });
                Combo(0.02f, y, 0.2f, names, Math.Max(0, Hotkeys.Keys.IndexOf(key)), v => { k0 = Hotkeys.Keys[v]; save(); });
                y += 0.06f;
            }
            Button(0f, 0.26f, "OK", () => CloseScreen(false), 0.16f, 0.038f);
        }

        protected override void OnClosed()
        {
            try { cfg.Save(); } catch { }
            base.OnClosed();
        }
    }
}
