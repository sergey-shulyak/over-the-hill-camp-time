using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using CampTime;
using DistantLands.Cozy;
using UnityEngine;
using UnityEngine.InputSystem;

class FakeGame
{
    const float Tick = 1 / 60f;
    public double Clock; public bool Mod = true; public double CampedHours, CampedReal;
    public TimeManager T = new() { originalTimeSpeed = 1 }; public CampManager C = new();
    CozyTimeModule Cozy => SceneReferences.Instance.CozyWeather.timeModule;
    static void Call(Type t, string m, params object[] a) =>
        (t.GetMethod(m, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception("no " + m)).Invoke(null, a);
    void Patch(string m) { if (Mod) Call(typeof(TimePatches), m, T); }

    public FakeGame(double hour)
    {
        Plugin.Defaults(); GameInput.Active = new() { GameInput.Map.Driving };
        Clock = hour / 24; TimeManager.Instance = T; CampManager.Instance = C;
        SceneReferences.Instance = new(); Cozy.perennialProfile = new() { timeMovementSpeed = 1, Pointer = new IntPtr(1) };
        Cozy.currentTime = MeridiemTime.From(Clock);
    }
    public float Speed => Cozy.perennialProfile.timeMovementSpeed;
    static float F(MeridiemTime t) => TimePatches.DayFraction(t);
    public void Begin(bool cabin = false)
    {
        C.IsCamping = true; C.IsCampingAtCabin = cabin; CampedHours = CampedReal = 0; C.EndRequests = 0;
        T.TimeSpeed = TimeManager.TimeSpeedSetting.CampingFastForward;
        Cozy.perennialProfile.timeMovementSpeed = T.originalTimeSpeed * T.campingConfig.campModeSpeedMultiplier;
        T.CampingEndTime = (F(Cozy.currentTime) + F(T.campingConfig.campingTime)) % 1f;
        T.CampingEndedDay = T.CampingEndTime > F(Cozy.currentTime);
        Patch("AfterBeginCamping");
    }
    public void End()
    {
        C.IsCamping = C.IsCampingAtCabin = false; T.TimeSpeed = TimeManager.TimeSpeedSetting.Regular; T.CampingEndedDay = false;
        Cozy.perennialProfile.timeMovementSpeed = T.originalTimeSpeed;
        if (Mod) Call(typeof(TimePatches), "AfterEndCamping");
    }
    public void Step()
    {
        UnityEngine.Time.unscaledTime += Tick;
        double d = Speed * Tick / 1440; Clock += d; Cozy.currentTime = MeridiemTime.From(Clock);
        if (C.IsCamping) { CampedHours += d * 24; CampedReal += Tick; }
        var before = Cozy.currentTime; Patch("BeforeTick"); if (Cozy.currentTime != before) Clock = Math.Floor(Clock) + F(Cozy.currentTime);
        if (T.HasStateAuthority && T.TimeSpeed == TimeManager.TimeSpeedSetting.CampingFastForward)
        {
            if (!T.CampingEndedDay && Cozy.currentTime.hours < 1) T.CampingEndedDay = true;
            if (T.CampingEndedDay && F(Cozy.currentTime) > T.CampingEndTime) C.RPC_RequestEndCamping();
        }
        if (C.IsCamping && C.EndRequests > 0) End();
    }
    /// Runs until the camp ends; false if it is still going after maxHours in game.
    public bool RunCamp(double maxHours) { while (C.IsCamping && CampedHours < maxHours) Step(); return !C.IsCamping; }
    public void Real(double seconds) { for (int i = 0; i < seconds * 60; i++) Step(); }
    public void Portal() { Patch("BeforePortalLoaded"); T.originalTimeSpeed = Speed; }
}

class Program
{
    static int failed;
    static void Check(string name, bool ok, string got = "") { if (!ok) failed++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}{(got == "" ? "" : "  (" + got + ")")}"); }
    static bool Near(double a, double b, double tol = 0.05) => Math.Abs(a - b) < tol;

    static void Timer(int m) { Plugin.CampEnds.Value = CampEnd.Timer; Plugin.TimerLength.Value = m; }

    static void Main(string[] args)
    {
        foreach (double start in new[] { 6.0, 15.97, 20.0, 23.99, 0.0 })
        {
            var v = new FakeGame(start) { Mod = false }; v.Begin(); v.RunCamp(60);
            var g = new FakeGame(start); g.Begin(); g.RunCamp(60);
            Check($"usual limit from {start:0.00}h", Near(g.CampedHours, 8), $"mod {g.CampedHours:0.00}h, game alone {v.CampedHours:0.00}h");
        }
        FakeGame s;
        s = new(20); Plugin.CampHours.Value = 3; s.Begin(); s.RunCamp(60); Check("3h limit", Near(s.CampedHours, 3), $"{s.CampedHours:0.00}h");
        s = new(20); Plugin.CampHours.Value = 24; s.Begin(); s.RunCamp(60); Check("24h limit", Near(s.CampedHours, 24), $"{s.CampedHours:0.00}h");
        s = new(20); Plugin.CampEnds.Value = CampEnd.WhenILeave; s.Begin(); Check("unlimited lasts 100h", !s.RunCamp(100));
        Plugin.CampEnds.Value = CampEnd.Usual; s.RunCamp(200); Check("turned off after 100h: usual length from then", Near(s.CampedHours, 108, .1), $"{s.CampedHours:0.00}h");
        s = new(20); s.Begin(); s.RunCamp(5); Plugin.CampEnds.Value = CampEnd.WhenILeave; s.RunCamp(30); Check("turned on mid-camp keeps going", s.C.IsCamping);
        s = new(20); Plugin.CampEnds.Value = CampEnd.WhenILeave; s.Begin(); s.RunCamp(5); Plugin.CampEnds.Value = CampEnd.Usual; s.RunCamp(60); Check("turned off at 5h: ends at 8h", Near(s.CampedHours, 8), $"{s.CampedHours:0.00}h");

        s = new(20); Timer(2); s.Begin(); s.RunCamp(500); Check("2 min timer", Near(s.CampedReal, 120, .2), $"{s.CampedReal:0.0}s, {s.CampedHours:0}h in game");
        s = new(20); Timer(60); s.Begin(); Check("timer outlasts usual limit", !s.RunCamp(20));
        s = new(20); Timer(1); s.Begin(); s.RunCamp(500); Check("1 min timer", Near(s.CampedReal, 60, .2), $"{s.CampedReal:0.0}s");
        s = new(20); Plugin.CampEnds.Value = CampEnd.WhenILeave; s.Begin(); s.Real(90); Timer(1); s.RunCamp(500); Check("timer set after 90s counts from then", Near(s.CampedReal, 150, .3), $"{s.CampedReal:0.0}s");
        s = new(20); Timer(60); s.Begin(); s.RunCamp(20); Plugin.CampEnds.Value = CampEnd.Usual; s.Step(); Check("timer off past the limit doesn't end at once", s.C.IsCamping);
        s.RunCamp(60); Check("  ...usual length from then", Near(s.CampedHours, 28, .1), $"{s.CampedHours:0.00}h");
        s = new(20); Timer(1); s.Begin(); s.Real(10); UnityEngine.Time.unscaledTime += 600; s.RunCamp(500); Check("10 min pause doesn't use the timer", s.CampedReal > 58, $"{s.CampedReal:0.0}s");
        s = new(20); Timer(1); s.Begin(); s.RunCamp(500); s.Begin(); s.RunCamp(500); Check("timer restarts for the next camp", Near(s.CampedReal, 60, .2), $"{s.CampedReal:0.0}s");

        s = new(20); Timer(1); Plugin.CampSpeed.Value = 5; s.Begin(true); s.RunCamp(60); Check("cabin keeps the game's 8h", Near(s.CampedHours, 8), $"{s.CampedHours:0.00}h");
        s = new(20); s.Begin(true); s.Step(); s.Step(); Check("cabin keeps the game's speed", s.Speed == 30, $"{s.Speed}");
        s = new(20); Plugin.CampSpeed.Value = 2; s.Begin(); s.Step(); Check("camp speed x2", s.Speed == 60); s.End(); s.Step(); Check("normal speed after leaving", s.Speed == 1);
        s = new(12); Plugin.RidingSpeed.Value = 10; s.Real(60); Check("day x10: 60s is 600 min instead of 60", Near((s.Clock * 24 - 12) * 60, 600, 1), $"{(s.Clock * 24 - 12) * 60:0.0} min");
        for (int i = 0; i < 4; i++) { s.Portal(); s.Real(1); } Check("speed doesn't compound over 4 area changes", s.Speed == 10, $"x{s.Speed}");
        s = new(12); s.T.HasStateAuthority = false; Plugin.RidingSpeed.Value = 10; s.Real(1); Check("client changes nothing", s.Speed == 1);

        s = new(20); Plugin.CampSpeed.Value = .25f; s.Begin(); s.Step(); Check("camp x0.25", s.Speed == 7.5f); s.RunCamp(60); Check("  ...usual camp is still 8h of game time, 4 times as long to sit through", Near(s.CampedHours, 8) && Near(s.CampedReal, 64, 1), $"{s.CampedHours:0.00}h, {s.CampedReal:0}s"); s.Step(); Check("  ...riding is normal after it", s.Speed == 1); s.Begin(); s.Step(); Check("  ...and the next camp is x0.25 again", s.Speed == 7.5f);
        s = new(20); Plugin.CampSpeed.Value = 0; s.Begin(); s.Real(3600); Check("camp stopped for an hour: clock stays, camp goes on", s.C.IsCamping && Near(s.Clock * 24, 20, .01), $"{s.Clock * 24:0.000}h"); s.End(); s.Step(); Check("  ...riding is normal after it", s.Speed == 1);
        s = new(20); Plugin.CampSpeed.Value = 0; Timer(2); s.Begin(); s.RunCamp(60); Check("timer still ends a stopped camp", Near(s.CampedReal, 120, 1), $"{s.CampedReal:0.0}s");
        // Version 0.6: its lowest two bits were 0 to 2, and it refused 3.
        Check("0.6 and 0.7 ignore each other", Enumerable.Range(0, 1000).All(i => !Settings.TryDecode(1f + (float)(i * 4 + i % 3 | 10 << 2 | 10 << 9) / (1 << 23), out _)));

        // Panel
        s = new(14.5); var panel = new Panel(IntPtr.Zero);
        void Frame() { UnityEngine.Time.unscaledTime += .3f; foreach (var m in new[] { "Update", "LateUpdate" }) typeof(Panel).GetMethod(m, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(panel, null); Keyboard.current.Down = Key.None; Mouse.current.leftButton.wasPressedThisFrame = false; }
        void Press(Key k) { Keyboard.current.Down = k; Frame(); }
        void Click(float x, float y) { Mouse.current.position.v = new(x, 1080 - y); Mouse.current.leftButton.wasPressedThisFrame = true; Frame(); }
        string Draw(string name) {
            GUI.Fills.Clear(); GUI.Labels.Clear(); GUI.Order.Clear();
            typeof(Panel).GetMethod("OnGUI", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(panel, null);
            var b = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' width='700' height='420' viewBox='0 240 700 420'><rect y='240' width='700' height='420' fill='#7c8a6a'/>");
            foreach (var o in GUI.Order)
                if (o is ValueTuple<Rect, Color> f) b.Append(FormattableString.Invariant($"<rect x='{f.Item1.x}' y='{f.Item1.y}' width='{f.Item1.width}' height='{f.Item1.height}' fill='rgb({(int)(f.Item2.r * 255)},{(int)(f.Item2.g * 255)},{(int)(f.Item2.b * 255)})' fill-opacity='{f.Item2.a}'/>"));
                else { var l = ((Rect r, string s, GUIStyle st))o; bool c = l.st.alignment == TextAnchor.MiddleCenter; b.Append(FormattableString.Invariant($"<text xml:space='preserve' x='{(c ? l.r.x + l.r.width / 2 : l.r.x)}' y='{l.r.y + l.r.height / 2 + 6}' text-anchor='{(c ? "middle" : "start")}' font-family='Liberation Sans, Arial' font-size='{l.st.fontSize}' fill='white'>{WebUtility.HtmlEncode(l.s)}</text>")); }
            File.WriteAllText(Path.Combine(args[0], name + ".svg"), b.Append("</svg>").ToString());
            return string.Join(" | ", GUI.Labels.Select(l => l.s));
        }
        bool Placeable() { var a = new object[] { true }; typeof(CampToolPatches).GetMethod("BlockUnderPanel", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, a); return (bool)a[0]; }
        void Later() { UnityEngine.Time.unscaledTime += 10; Frame(); }
        // Clicks a button by its label, wherever it is drawn.
        void Pick(string label, int nth = 0) { Draw("x"); var r = GUI.Labels.Where(l => l.s == label).ElementAt(nth).r; Click(r.x + r.width / 2, r.y + r.height / 2); }
        Later(); Check("nothing on screen by default", Draw("0-default") == ""); Press(Key.F10); Later(); var text = Draw("1-driving"); Check("status while driving", text == "14:30   Camp ends as usual   [F7] change", text);
        Cursor.visible = false; Press(Key.F7); Check("F7 frees the cursor", Cursor.visible); Plugin.AutoHide.Value = 0; text = Draw("2-usual"); Check("panel shows version", text.Contains("Camp Time v1.2.3"));
        Check("usual is explained", text.Contains("After 8 hours of game time."));
        Pick("When I leave"); Check("pick 'When I leave'", Plugin.CampEnds.Value == CampEnd.WhenILeave); Draw("3-leave");
        Pick("Timer"); Check("pick 'Timer'", Plugin.CampEnds.Value == CampEnd.Timer); Pick("+"); Check("+ goes from 10 to 15 min", Plugin.TimerLength.Value == 15); Pick("-"); Pick("-"); Check("- goes down to 5 min", Plugin.TimerLength.Value == 5);
        for (int i = 0; i < 20; i++) Pick("-"); Check("shortest is 1 min", Plugin.TimerLength.Value == 1); for (int i = 0; i < 20; i++) Pick("+"); Check("longest is 120 min", Plugin.TimerLength.Value == 120);
        Plugin.TimerLength.Value = 10; const int Sp = 1; // the timer's - and + are drawn first
        var seen = new System.Collections.Generic.List<float>(); for (int i = 0; i < 30; i++) { Pick("-", Sp); if (!seen.Contains(Plugin.CampSpeed.Value)) seen.Add(Plugin.CampSpeed.Value); } for (int i = 0; i < 30; i++) { Pick("+", Sp); if (!seen.Contains(Plugin.CampSpeed.Value)) seen.Add(Plugin.CampSpeed.Value); }
        Check("- and + reach all 24 speeds", seen.Count == 24 && seen.Min() == 0 && Plugin.CampSpeed.Value == 5, string.Join(" ", seen.OrderBy(v => v)));
        Check("every speed is shared exactly", seen.All(v => Settings.TryDecode(new Settings(CampEnd.Usual, 10, v, 0, false).Encode(), out var r) && r.CampSpeed == v));
        Plugin.CampSpeed.Value = .3f; Pick("-", Sp); Check("- goes from 0.3 to 0.25", Plugin.CampSpeed.Value == .25f); Check("timer untouched", Plugin.TimerLength.Value == 10); Draw("4-timer"); Pick("Stop"); Check("pick Stop", Plugin.CampSpeed.Value == 0); Pick("As usual"); Check("stopped time is explained", Draw("4-stopped").Contains("Won't end by itself while time is stopped.")); Pick("Usual"); Check("pick Usual", Plugin.CampSpeed.Value == 1);
        Check("mouse resting on the panel leaves the camp spot valid", Panel.PointerOver && Placeable());
        Mouse.current.leftButton.isPressed = true; Check("click on the panel doesn't place the camp", !Placeable());
        Mouse.current.position.v = new(900, 500); Frame(); Check("click elsewhere places it", Placeable()); Mouse.current.leftButton.isPressed = false;
        // Codec: every combination the mod can produce survives the trip, and the game's own values are never mistaken for it.
        int bad = 0; foreach (CampEnd e in Enum.GetValues<CampEnd>()) for (int m = 1; m <= 120; m++) for (int d = 0; d <= 40; d++) for (int h = 0; h <= 24; h += 6) foreach (bool l in new[] { false, true })
            { var o = new Settings(e, m, d / 8f, h, l); if (!Settings.TryDecode(o.Encode(), out var r) || r != o) bad++; }
        Check("settings survive encoding", bad == 0, $"{bad} bad"); Check("base game values are ignored", new[] { 0f, .5f, .99999994f, 1f, 2f, -1f, 100f, float.NaN }.All(v => !Settings.TryDecode(v, out _)));

        // This process can only be one player at a time, so the "host" is kept as a value and played by switching roles.
        bool Deliver(float v) { Fusion.NetworkBehaviourUtils.InvokeRpc = true; s.T.HasStateAuthority = true; var ran = (bool)typeof(Shared).GetMethod("BeforeSetTimeScale", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { s.T, v }); return ran; }
        float sent = 0; s.T.Sent = v => sent = v;
        s.T.CampingEndTime = 0; s.T.HasStateAuthority = false; Frame(); text = Draw("5-nomod"); Check("guest, host without mod: no buttons, sends nothing", text.Contains("Needs the host") && !text.Contains("As usual")); Press(Key.F8); Check("  ...F8 sends nothing", sent == 0);
        var host = new Settings(CampEnd.Timer, 30, 5f, 0, false); s.T.CampingEndTime = host.Encode(); var mine = Plugin.CampEnds.Value; Frame(); text = Draw("5-guest");
        Check("guest sees the host's settings", text.Contains("30 min") && GUI.Fills.Count > 3, text);
        Pick("When I leave"); Check("guest's click is sent, own config untouched", Settings.TryDecode(sent, out var got) && got == host with { Ends = CampEnd.WhenILeave } && Plugin.CampEnds.Value == mine, $"{got}");
        Check("host applies it and skips the game's method", !Deliver(sent) && Plugin.CampEnds.Value == CampEnd.WhenILeave && Plugin.TimerLength.Value == 30 && Plugin.CampSpeed.Value == 5); Check("  ...and clears the message flag", !Fusion.NetworkBehaviourUtils.InvokeRpc);
        s.Step(); Check("host publishes the result", Settings.TryDecode(s.T.CampingEndTime, out got) && got.Ends == CampEnd.WhenILeave && got.TimerMinutes == 30, $"{got}");
        Check("ordinary time scale message still reaches the game", Deliver(1f)); Fusion.NetworkBehaviourUtils.InvokeRpc = false;
        Plugin.OthersCanChange.Value = false; Deliver(host.Encode()); Check("locked host ignores changes", Plugin.CampEnds.Value == CampEnd.WhenILeave); s.Step(); sent = 0; s.T.HasStateAuthority = false; Frame(); text = Draw("5-locked"); Pick("Timer"); Check("guest of a locked host sees but can't change", text.Contains("Only the host") && sent == 0);
        s.T.HasStateAuthority = true; Plugin.OthersCanChange.Value = true; Plugin.CampSpeed.Value = 1; Timer(10);
        // A guest counts along and takes over.
        s.T.HasStateAuthority = false; s.T.CampingEndTime = new Settings(CampEnd.Timer, 1, 1f, 0, false).Encode(); Frame(); GameInput.Active.Clear(); s.C.IsCamping = true; s.T.TimeSpeed = TimeManager.TimeSpeedSetting.CampingFastForward;
        typeof(TimePatches).GetMethod("AfterBeginCamping", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { s.T }); for (int i = 0; i < 100; i++) Frame(); text = Draw("x"); s.C.EndRequests = 0;
        Check("guest shows the countdown", text.Contains("in 0:3") || text.Contains("in 0:2"), text); for (int i = 0; i < 200; i++) Frame(); Check("guest never ends the camp itself", s.C.EndRequests == 0);
        s.T.HasStateAuthority = true; Timer(1); s.Step(); Check("guest who becomes host ends it on time", !s.C.IsCamping); GameInput.Active.Add(GameInput.Map.Driving); Timer(10);
        s.T.CampingEndTime = 0.3f; s.C.IsCampingAtCabin = true; s.T.TimeSpeed = TimeManager.TimeSpeedSetting.CampingFastForward; typeof(TimePatches).GetMethod("BeforeTick", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { s.T }); Check("cabin camp's own end time is left alone", s.T.CampingEndTime == 0.3f); s.C.IsCampingAtCabin = false; s.T.TimeSpeed = TimeManager.TimeSpeedSetting.Regular;
        Plugin.AutoHide.Value = 5; Press(Key.F7); Later(); Press(Key.F8); Check("F8 switches timer to when I leave and shows the panel", Plugin.CampEnds.Value == CampEnd.WhenILeave && Draw("x").Contains("Camp ends:")); Later(); Check("  ...then it goes away", !Draw("x").Contains("Camp ends:"));
        Press(Key.F8); Check("F8 again: usual", Plugin.CampEnds.Value == CampEnd.Usual); Later();
        s.Begin(); s.RunCamp(4.4); Later(); text = Draw("6-camping"); Check("status while camping", text.Contains("Camp ends in 3h3") && text.Contains("game time"), text);
        Timer(10); s.Real(65); Frame(); text = Draw("7-camptimer"); Check("status countdown", text.Contains("in 8:5"), text);
        Press(Key.F7); Draw("8-panelcamp"); Press(Key.F7); Plugin.CampEnds.Value = CampEnd.WhenILeave; Later(); text = Draw("9-campleave"); Check("status until I leave", text.Contains("ends when I leave"), text); s.End();
        GameInput.Active.Add(GameInput.Map.PhotoModeUI); Later(); Check("hidden in photo mode", Draw("x") == ""); GameInput.Active.Remove(GameInput.Map.PhotoModeUI);
        Press(Key.F10); Later(); Check("F10 turns the status line off", Draw("x") == "");
        // Auto-hide. Each frame here is 0.3 s.
        bool Shown() => Draw("x").Contains("Camp ends:"); void Wait(double t) { for (int i = 0; i < Math.Round(t / .3); i++) Frame(); }
        Mouse.current.position.v = new(900, 500); Cursor.visible = false; Press(Key.F7); Wait(4.5); Check("panel is still there after 4.5 s", Shown() && Cursor.visible); Wait(.9); Check("  ...gone after 5, cursor back as it was", !Shown() && !Cursor.visible && !Panel.PointerOver);
        Press(Key.F7); Check("F7 opens it again with one press", Shown()); Wait(3); Mouse.current.position.v = new(200, 700); Frame(); Wait(4.2); Check("moving over the panel restarts the 5 s", Shown()); Wait(1.2); Check("  ...a resting mouse doesn't keep it open", !Shown());
        Press(Key.F7); Wait(3); Pick("Stop"); Wait(4.2); Check("clicking restarts the 5 s", Shown()); Wait(1.2); Check("  ...then it goes", !Shown());
        Press(Key.F8); Check("F8 shows the panel without the cursor", Shown() && !Cursor.visible); Wait(5.4); Check("  ...for 5 s", !Shown());
        Press(Key.F8); Press(Key.F7); Check("F7 during that takes over with the cursor", Shown() && Cursor.visible); Press(Key.F7); Check("  ...and closes", !Shown() && !Cursor.visible);
        Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED"); Environment.Exit(failed);
    }
}
