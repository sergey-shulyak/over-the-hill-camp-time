using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine.InputSystem;

namespace CampTime;

public enum CampEnd { Usual, Timer, WhenILeave }

[BepInPlugin("CampTime", "Camp Time", Version)]
public class Plugin : BasePlugin
{
    internal const string Version = "0.10.0";

    internal static ManualLogSource Logger;
    internal static ConfigEntry<CampEnd> CampEnds;
    internal static ConfigEntry<int> TimerLength, CampHours;
    internal static ConfigEntry<float> CampSpeed, RidingSpeed, AutoHide;
    internal static ConfigEntry<bool> GameHint, StatusLine, OthersCanChange;
    internal static ConfigEntry<Key> PanelKey, CampKey, StatusKey;

    public override void Load()
    {
        Logger = Log;
        CampEnds = Config.Bind("Time", "CampEnds", CampEnd.Usual,
            "When an outdoor camp ends. Usual: like the base game. Timer: after TimerLength. WhenILeave: never by itself. Cabins are not affected.");
        TimerLength = Config.Bind("Time", "TimerLength", 10, new ConfigDescription(
            "Length of the camp timer in real minutes.", new AcceptableValueRange<int>(1, 120)));
        CampSpeed = Config.Bind("Time", "CampSpeed", 1f, new ConfigDescription(
            "How fast time passes during an outdoor camp. 1 is the game's usual camping fast-forward, 0 stops the clock. Other players see the nearest step the panel offers.",
            new AcceptableValueRange<float>(0f, 5f)));
        CampHours = Config.Bind("Advanced", "UsualCampHours", 0, new ConfigDescription(
            "Changes how many in-game hours a usual camp lasts. 0 is the game's own length. Not in the panel.",
            new AcceptableValueRange<int>(0, 24)));
        RidingSpeed = Config.Bind("Advanced", "RidingTimeSpeed", 1f, new ConfigDescription(
            "How fast the time of day passes while not camping. 1 is the game's speed. Not in the panel; only the host's value counts.",
            new AcceptableValueRange<float>(0.1f, 20f)));
        OthersCanChange = Config.Bind("Multiplayer", "OthersCanChange", true,
            "When you host, players who also have the mod can change these settings. They can always see them.");
        GameHint = Config.Bind("Display", "GameHint", true,
            "Show the panel key among the game's own prompts while placing a camp or camping.");
        StatusLine = Config.Bind("Display", "StatusLine", false,
            "Always show a small line with the time and when the camp ends, while driving or camping.");
        AutoHide = Config.Bind("Display", "AutoHideSeconds", 5f, new ConfigDescription(
            "The panel closes by itself after this many seconds without being used. 0 keeps it open.",
            new AcceptableValueRange<float>(0f, 60f)));
        PanelKey = Config.Bind("Keys", "Panel", Key.F7, "Open or close the panel.");
        CampKey = Config.Bind("Keys", "CampEnds", Key.F8, "Switch when the camp ends: usual, timer, when I leave.");
        StatusKey = Config.Bind("Keys", "StatusLine", Key.F10, "Turn the status line on or off.");

        var harmony = new Harmony("CampTime");
        try
        {
            harmony.PatchAll(typeof(TimePatches));
            harmony.PatchAll(typeof(CampToolPatches));
            harmony.PatchAll(typeof(Shared));
        }
        catch (Exception e)
        {
            harmony.UnpatchSelf();
            Logger.LogError($"Couldn't patch the game, so the mod is off. The game has probably been updated.\n{e}");
            return;
        }
        try
        {
            harmony.PatchAll(typeof(Hint));
        }
        catch (Exception e)
        {
            Logger.LogWarning($"Couldn't hook the game's prompts, so there is no hint in them.\n{e}");
        }
        AddComponent<Panel>();
        Logger.LogInfo($"Loaded. {PanelKey.Value} opens the panel.");
    }
}
