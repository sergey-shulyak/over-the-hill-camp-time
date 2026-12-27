// Stand-ins for the parts of the game, Unity and BepInEx the mod touches, so its real
// source can run outside the game. FakeGame follows the game's disassembled camp logic.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
    public class HarmonyPatch : Attribute { public HarmonyPatch() { } public HarmonyPatch(Type t, string m) { } }
    public class HarmonyPrefix : Attribute { }
    public class HarmonyPostfix : Attribute { }
}
namespace Il2CppInterop.Runtime.Attributes { public class HideFromIl2CppAttribute : Attribute { } }
namespace BepInEx.Configuration
{
    public class ConfigEntry<T> { public T Value; public ConfigEntry(T v) { Value = v; } }
}
namespace UnityEngine
{
    public class MonoBehaviour { public MonoBehaviour(IntPtr p) { } }
    public static class Time { public static float unscaledTime; }
    public static class Screen { public static int height = 1080; }
    public enum CursorLockMode { None, Locked, Confined }
    public static class Cursor { public static bool visible; public static CursorLockMode lockState; }
    public record struct Vector2(float x, float y);
    public record struct Color(float r, float g, float b, float a);
    public record struct Rect(float x, float y, float width, float height)
    {
        public float xMax => x + width;
        public bool Contains(Vector2 p) => p.x >= x && p.x < x + width && p.y >= y && p.y < y + height;
    }
    public class Texture2D { public static Texture2D whiteTexture; }
    public enum TextAnchor { MiddleLeft, MiddleCenter }
    public class GUIStyle { public GUIStyle() { } public GUIStyle(GUIStyle o) { } public TextAnchor alignment; public int fontSize; }
    public class GUISkin { public GUIStyle label = new(); }
    public enum EventType { Repaint, Layout }
    public class Event { public static Event current = new(); public EventType type; }
    public static class GUI
    {
        public static GUISkin skin = new(); public static Color color;
        public static List<(Rect r, Color c)> Fills = new();
        public static List<(Rect r, string s, GUIStyle st)> Labels = new();
        public static List<object> Order = new();
        public static void DrawTexture(Rect r, Texture2D t) { Fills.Add((r, color)); Order.Add((r, color)); }
        public static void Label(Rect r, string s, GUIStyle st) { Labels.Add((r, s, st)); Order.Add((r, s, st)); }
    }
}
namespace UnityEngine.InputSystem
{
    public enum Key { None, F7, F8, F9, F10, PageUp, PageDown, Home, End }
    public class Button { public bool wasPressedThisFrame, isPressed, wasReleasedThisFrame; }
    public class Keyboard
    {
        public static Keyboard current = new();
        public Key Down; public Button this[Key k] => new() { wasPressedThisFrame = k == Down };
    }
    public class Position { public Vector2 v; public Vector2 ReadValue() => v; }
    public class Mouse { public static Mouse current = new(); public Position position = new(); public Button leftButton = new(); }
}
namespace DistantLands.Cozy
{
    public class MeridiemTime
    {
        public int hours, minutes, seconds, milliseconds;
        public MeridiemTime() { } public MeridiemTime(int h, int m, int s, int ms) { hours = h; minutes = m; seconds = s; milliseconds = ms; }
        public static MeridiemTime From(double f)
        {
            long ms = (long)((f - Math.Floor(f)) * 86400000);
            return new() { hours = (int)(ms / 3600000), minutes = (int)(ms / 60000 % 60), seconds = (int)(ms / 1000 % 60), milliseconds = (int)(ms % 1000) };
        }
    }
    public class CozyTimeModule { public MeridiemTime currentTime; public Data.PerennialProfile perennialProfile; }
    public class CozyWeather { public CozyTimeModule timeModule = new(); }
}
namespace DistantLands.Cozy.Data { public class PerennialProfile { public float timeMovementSpeed; public IntPtr Pointer; } }

public class SceneReferences { public static SceneReferences Instance; public DistantLands.Cozy.CozyWeather CozyWeather = new(); }
public class CampingConfig { public float campModeSpeedMultiplier = 30; public DistantLands.Cozy.MeridiemTime campingTime = new() { hours = 8 }; }
public class CampManager
{
    public static CampManager Instance; public object Object = new(); public bool IsCamping, IsCampingAtCabin;
    public int EndRequests; public void RPC_RequestEndCamping() => EndRequests++;
}
namespace Fusion { public static class NetworkBehaviourUtils { public static bool InvokeRpc; } }
public class TimeManager
{
    public IntPtr Pointer = new(new Random().Next(1, int.MaxValue)); public Action<float> Sent; public void RPC_SetTimeScale(float v) => Sent?.Invoke(v);
    public enum TimeSpeedSetting { Regular, Paused, CampingFastForward }
    public static TimeManager Instance;
    public object Object = new(); public bool HasStateAuthority = true; public TimeSpeedSetting TimeSpeed;
    public float originalTimeSpeed, CampingEndTime; public bool CampingEndedDay; public CampingConfig campingConfig = new();
    public void OnBeginCamping() { } public void OnEndCamping() { } public void FixedUpdateNetwork() { }
    public void OnPortalLoaded() { } public void OnDestroy() { }
}
public class StateCampTool { public void Open() { } public void Close() { } }
public class StateTerrainObjectPlacement { public bool IsPlacementHeightValid() => true; }
public static class GameInput
{
    public enum Map { Driving, CutscenePlaying, LoadingScreen, MapScreen, PhotoModeFreeCamera, PhotoModeUI }
    public static bool IsReady = true; public static HashSet<Map> Active = new() { Map.Driving };
    public static bool IsMapActive(Map m) => Active.Contains(m);
}
namespace CampTime
{
    using BepInEx.Configuration;
    using UnityEngine.InputSystem;
    public enum CampEnd { Usual, Timer, WhenILeave }
    // Hint.cs only rearranges the game's own UI objects, so there is nothing to run it against here.
    static class Hint { internal static void Tick() { } }
    public class FakeLog { public void LogInfo(string s) { } }
    public static class Plugin
    {
        public const string Version = "1.2.3";
        public static FakeLog Logger = new();
        public static ConfigEntry<CampEnd> CampEnds; public static ConfigEntry<bool> StatusLine, OthersCanChange; public static ConfigEntry<int> CampHours, TimerLength;
        public static ConfigEntry<float> RidingSpeed, CampSpeed, AutoHide;
        public static ConfigEntry<Key> PanelKey = new(Key.F7), CampKey = new(Key.F8), StatusKey = new(Key.F10);
        public static void Defaults()
        {
            CampEnds = new(CampEnd.Usual); StatusLine = new(false); AutoHide = new(5); OthersCanChange = new(true); CampHours = new(0); TimerLength = new(10); RidingSpeed = new(1); CampSpeed = new(1);
        }
    }
}
