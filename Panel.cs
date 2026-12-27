using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CampTime;

/// Drawn with IMGUI, but the game only uses the new Input System, which sends IMGUI
/// no mouse events, so clicks are hit-tested by hand in Update.
public class Panel : MonoBehaviour
{
    private sealed class Choice
    {
        internal readonly Rect Area;
        internal readonly string Text;
        internal readonly bool On;
        internal readonly Action Pick;

        internal Choice(Rect area, string text, bool on, Action pick)
        {
            Area = area;
            Text = text;
            On = on;
            Pick = pick;
        }
    }

    private static readonly float[] Timers = { 1, 2, 3, 5, 10, 15, 20, 30, 45, 60, 90, 120 };
    private static readonly float[] Speeds =
    {
        0f, 0.01f, 0.02f, 0.03f, 0.05f, 0.1f, 0.15f, 0.2f, 0.25f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f,
        1f, 1.25f, 1.5f, 2f, 2.5f, 3f, 4f, 5f,
    };

    private static readonly GameInput.Map[] HiddenIn =
    {
        GameInput.Map.CutscenePlaying, GameInput.Map.LoadingScreen, GameInput.Map.MapScreen,
        GameInput.Map.PhotoModeFreeCamera, GameInput.Map.PhotoModeUI,
    };

    internal static bool PointerOver { get; private set; }

    internal static bool Clicking
    {
        get
        {
            var button = Mouse.current?.leftButton;
            return PointerOver && button != null && (button.isPressed || button.wasReleasedThisFrame);
        }
    }

    // Open: opened with the panel key, with a free cursor. Visible also covers a brief look after the camp key.
    private bool _open, _visible;
    private float _lastUse;
    private bool _cursorVisible;
    private CursorLockMode _cursorLock;
    private Vector2 _mouse;
    private GUIStyle _left, _centre;
    private string _status = "";
    private bool _statusShown;
    private float _nextStatus;

    public Panel(IntPtr ptr) : base(ptr) { }

    private static float S => Screen.height / 1080f;
    private static Rect Box => new(30 * S, 300 * S, 460 * S, (NoMod ? 130 : 300) * S);

    /// An area inside the panel, in 1080p pixels from its top left corner.
    private static Rect At(float x, float y, float width, float height) =>
        new(Box.x + x * S, Box.y + y * S, width * S, height * S);

    /// The host doesn't have the mod, so there is nothing to show or change.
    private static bool NoMod => Shared.Current == null;

    private static List<Choice> Choices()
    {
        var choices = new List<Choice>();
        if (Shared.Current is not { } now) return choices;

        void End(int i, string text, CampEnd end) =>
            choices.Add(new Choice(At(14 + i * 146, 82, 140, 38), text, now.Ends == end, () => Shared.Change(now with { Ends = end })));
        End(0, "As usual", CampEnd.Usual);
        End(1, "Timer", CampEnd.Timer);
        End(2, "When I leave", CampEnd.WhenILeave);
        if (now.Ends == CampEnd.Timer)
        {
            choices.Add(new Choice(At(160, 126, 38, 34), "-", false, () => StepTimer(now, -1)));
            choices.Add(new Choice(At(262, 126, 38, 34), "+", false, () => StepTimer(now, 1)));
        }

        void Speed(float x, float width, string text, bool on, float speed) =>
            choices.Add(new Choice(At(x, 206, width, 38), text, on, () => Shared.Change(now with { CampSpeed = speed })));
        Speed(14, 90, "Stop", now.CampSpeed <= 0f, 0f);
        Speed(126, 44, "-", false, Step(Speeds, now.CampSpeed, -1));
        Speed(290, 44, "+", false, Step(Speeds, now.CampSpeed, 1));
        Speed(356, 90, "Usual", now.CampSpeed == 1f, 1f);
        return choices;
    }

    private static void StepTimer(Settings now, int direction) =>
        Shared.Change(now with { TimerMinutes = (int)Step(Timers, now.TimerMinutes, direction) });

    /// The next step above or below, or the last one there is.
    private static float Step(float[] steps, float value, int direction)
    {
        int i = direction > 0
            ? Array.FindIndex(steps, s => s > value + 0.001f)
            : Array.FindLastIndex(steps, s => s < value - 0.001f);
        return i >= 0 ? steps[i] : direction > 0 ? steps[^1] : steps[0];
    }

    private void Update()
    {
        Shared.Receive();
        TimePatches.GuestTick();
        Hint.Tick();
        var keys = Keyboard.current;
        if (keys != null)
        {
            if (Pressed(keys, Plugin.PanelKey)) SetOpen(!_open);
            if (Pressed(keys, Plugin.StatusKey))
            {
                Plugin.StatusLine.Value = !Plugin.StatusLine.Value;
                _nextStatus = 0f;
            }
            if (Pressed(keys, Plugin.CampKey))
            {
                if (Shared.Current is { } now) Shared.Change(now with { Ends = (CampEnd)(((int)now.Ends + 1) % 3) });
                _visible = true;
                _lastUse = Time.unscaledTime;
            }
        }
        if (_visible && Plugin.AutoHide.Value > 0f && Time.unscaledTime - _lastUse >= Plugin.AutoHide.Value) Close();
        RefreshStatus();

        var mouse = Mouse.current;
        if (mouse == null || !_visible)
        {
            PointerOver = false;
            return;
        }
        var p = mouse.position.ReadValue();
        var old = _mouse;
        _mouse = new Vector2(p.x, Screen.height - p.y);
        PointerOver = Cursor.lockState != CursorLockMode.Locked && Box.Contains(_mouse);
        if (!PointerOver) return;
        // Moving over the panel counts as using it; a mouse merely resting there doesn't.
        if (_mouse != old) _lastUse = Time.unscaledTime;
        if (!mouse.leftButton.wasPressedThisFrame) return;
        _lastUse = Time.unscaledTime;
        Choices().Find(c => c.Area.Contains(_mouse))?.Pick();
    }

    private void LateUpdate()
    {
        if (!_open) return;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    [HideFromIl2Cpp]
    private void SetOpen(bool open)
    {
        if (!open)
        {
            Close();
            return;
        }
        _open = _visible = true;
        _lastUse = Time.unscaledTime;
        _cursorVisible = Cursor.visible;
        _cursorLock = Cursor.lockState;
    }

    private void Close()
    {
        if (_open)
        {
            Cursor.visible = _cursorVisible;
            Cursor.lockState = _cursorLock;
        }
        _open = _visible = false;
    }

    private static bool Pressed(Keyboard keys, ConfigEntry<Key> key) =>
        key.Value != Key.None && keys[key.Value].wasPressedThisFrame;

    private static string Now()
    {
        var time = TimePatches.Clock.currentTime;
        return $"{time.hours:00}:{time.minutes:00}";
    }

    private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static float UsualHours()
    {
        if (Shared.Current is { UsualHours: > 0 } now) return now.UsualHours;
        var time = TimeManager.Instance;
        return time == null || time.campingConfig == null
            ? 0f
            : TimePatches.DayFraction(time.campingConfig.campingTime) * 24f;
    }

    /// When the camp ends, as an answer to "Camp ends ...".
    private static string EndText()
    {
        var now = Shared.Current ?? default;
        switch (now.Ends)
        {
            case CampEnd.WhenILeave:
                return "when I leave";
            case CampEnd.Timer when TimePatches.Tracking:
                int left = Math.Max(0, (int)Math.Ceiling(TimePatches.TimerLeft));
                return $"in {left / 60}:{left % 60:00}";
            case CampEnd.Timer:
                return $"after {now.TimerMinutes} min";
        }
        if (now.CampSpeed <= 0f) return "when I leave";
        if (!TimePatches.Tracking) return "as usual";
        int minutes = (int)(TimePatches.HoursLeft * 60f);
        return $"in {minutes / 60}h{minutes % 60:00} game time";
    }

    private static string Detail()
    {
        if (Shared.Current is { Ends: CampEnd.WhenILeave }) return "The camp goes on until you cancel it.";
        if (Shared.Current is { CampSpeed: <= 0f }) return "Won't end by itself while time is stopped.";
        if (TimePatches.Tracking) return $"Ends {EndText()}.";
        float hours = UsualHours();
        return hours > 0f ? $"After {Number(hours)} hours of game time." : "Like the base game.";
    }

    [HideFromIl2Cpp]
    private void RefreshStatus()
    {
        if (Time.unscaledTime < _nextStatus) return;
        _nextStatus = Time.unscaledTime + 0.25f;
        _statusShown = false;
        if (!Plugin.StatusLine.Value || !Shared.InSession || !GameInput.IsReady) return;
        foreach (var map in HiddenIn)
            if (GameInput.IsMapActive(map)) return;

        var camp = CampManager.Instance;
        bool camping = camp != null && camp.Object != null && camp.IsCamping;
        if (!camping && !GameInput.IsMapActive(GameInput.Map.Driving)) return;

        // Nothing to say or change when the host doesn't have the mod.
        if (Shared.Current is not { } now) return;
        string speed = now.CampSpeed <= 0f ? " (stopped)" : now.CampSpeed != 1f ? $" (x{Number(now.CampSpeed)})" : "";
        if (camping && camp.IsCampingAtCabin)
            _status = $"{Now()}   Cabin: ends as usual";
        else
            _status = $"{Now()}{(camping ? speed : "")}   Camp ends {EndText()}   [{Plugin.PanelKey.Value}]{(Shared.CanChange ? " change" : "")}";
        _statusShown = true;
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || !(_visible || _statusShown)) return;
        if (_left == null)
        {
            _left = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft };
            _centre = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
        }
        _left.fontSize = _centre.fontSize = Math.Max(10, (int)(19 * S));

        if (!_visible)
        {
            var line = new Rect(30 * S, 256 * S, 460 * S, 36 * S);
            Fill(line, new Color(0.07f, 0.09f, 0.08f, 0.6f));
            Text(new Rect(line.x + 14 * S, line.y, line.width - 20 * S, line.height), _status);
            return;
        }

        Fill(Box, new Color(0.07f, 0.09f, 0.08f, 0.9f));
        Text(At(14, 8, 430, 34), $"Camp Time v{Plugin.Version}{(Shared.InSession ? "   " + Now() : "")}");
        if (Shared.Current is not { } now)
        {
            Text(At(14, 46, 430, 34), "Needs the host to have Camp Time too.");
            Text(At(14, 86, 430, 34), $"[{Plugin.PanelKey.Value}] close");
            return;
        }

        Text(At(14, 48, 430, 32), $"Camp ends:   [{Plugin.CampKey.Value}]");
        if (now.Ends == CampEnd.Timer)
        {
            GUI.Label(At(198, 126, 64, 34), $"{now.TimerMinutes} min", _centre);
            if (TimePatches.Tracking) Text(At(314, 126, 134, 34), EndText());
        }
        else
            Text(At(14, 126, 430, 34), Detail());
        Text(At(14, 172, 430, 32), "Time in camp passes:");
        GUI.Label(At(170, 206, 120, 38), now.CampSpeed <= 0f ? "stopped" : $"x{Number(now.CampSpeed)}", _centre);
        foreach (var c in Choices())
        {
            bool hover = PointerOver && c.Area.Contains(_mouse);
            Fill(c.Area, c.On ? new Color(0.85f, 0.5f, 0.15f, 1f)
                : hover ? new Color(0.4f, 0.47f, 0.42f, 1f) : new Color(0.24f, 0.29f, 0.26f, 1f));
            GUI.Label(c.Area, c.Text, _centre);
        }
        Text(At(14, 256, 430, 34), !Shared.CanChange ? $"[{Plugin.PanelKey.Value}] close      Only the host can change this." : $"[{Plugin.PanelKey.Value}] close      [{Plugin.StatusKey.Value}] status line");
    }

    [HideFromIl2Cpp]
    private void Text(Rect area, string text) => GUI.Label(area, text, _left);

    private static void Fill(Rect area, Color colour)
    {
        var old = GUI.color;
        GUI.color = colour;
        GUI.DrawTexture(area, Texture2D.whiteTexture);
        GUI.color = old;
    }
}
