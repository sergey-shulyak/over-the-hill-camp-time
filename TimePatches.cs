using System;
using DistantLands.Cozy;
using DistantLands.Cozy.Data;
using HarmonyLib;
using UnityEngine;

namespace CampTime;

/// Only the host's clock counts and the game syncs its speed to the other players,
/// so apart from keeping count of a camp, everything here only acts on the host.
[HarmonyPatch]
internal static class TimePatches
{
    // Slow enough for a stopped clock, without handing the weather system a speed of zero.
    // The little it still moves is undone by HoldClock.
    private const float Frozen = 0.0001f;
    private static IntPtr _scaledProfile;
    private static MeridiemTime _held;

    // Outdoor camps are timed here instead of by the game. All in fractions of a day.
    private static bool _ending;
    private static float _limit, _countFrom, _lastTime;

    private static int TimerMinutes => Shared.Current is { Ends: CampEnd.Timer } s ? s.TimerMinutes : 0;
    private static int _timerMinutes;
    private static float _lastRealTime;

    /// Real seconds left on the timer; only meaningful while it is set.
    internal static float TimerLeft { get; private set; }
    internal static bool Tracking { get; private set; }
    internal static float Elapsed { get; private set; }

    /// In-game hours until a usual camp ends.
    internal static float HoursLeft => Math.Max(0f, _limit - (Elapsed - _countFrom)) * 24f;

    internal static CozyTimeModule Clock
    {
        get
        {
            var scene = SceneReferences.Instance;
            if (scene == null) return null;
            var weather = scene.CozyWeather;
            return weather == null ? null : weather.timeModule;
        }
    }

    internal static float DayFraction(MeridiemTime t) =>
        (t.hours * 3600f + t.minutes * 60f + t.seconds + t.milliseconds / 1000f) / 86400f;

    /// How long an outdoor camp lasts, as a fraction of a day.
    private static float Limit(TimeManager time)
    {
        var settings = Shared.Current ?? default;
        if (settings.Ends == CampEnd.WhenILeave) return float.PositiveInfinity;
        return settings.UsualHours > 0
            ? settings.UsualHours / 24f
            : DayFraction(time.campingConfig.campingTime);
    }

    private static bool AtCabin => CampManager.Instance != null && CampManager.Instance.IsCampingAtCabin;

    [HarmonyPatch(typeof(TimeManager), nameof(TimeManager.OnBeginCamping))]
    [HarmonyPostfix]
    private static void AfterBeginCamping(TimeManager __instance)
    {
        Tracking = false;
        var clock = Clock;
        // Guests keep count too, to show the time left and to take over if the host leaves.
        if (AtCabin || clock == null || Shared.Current == null) return;
        if (__instance.HasStateAuthority) Shared.Publish(__instance);
        _limit = TimerMinutes > 0 ? float.PositiveInfinity : Limit(__instance);
        _countFrom = Elapsed = 0f;
        _lastTime = DayFraction(clock.currentTime);
        _timerMinutes = TimerMinutes;
        TimerLeft = _timerMinutes * 60f;
        _lastRealTime = Time.unscaledTime;
        _ending = false;
        Tracking = true;
        Plugin.Logger.LogInfo($"Outdoor camp started, limit {_limit * 24f:0.##} h, timer {_timerMinutes} min, speed x{Plugin.CampSpeed.Value}");
    }

    [HarmonyPatch(typeof(TimeManager), nameof(TimeManager.OnEndCamping))]
    [HarmonyPostfix]
    private static void AfterEndCamping() => Tracking = false;

    [HarmonyPatch(typeof(TimeManager), nameof(TimeManager.FixedUpdateNetwork))]
    [HarmonyPrefix]
    private static void BeforeTick(TimeManager __instance)
    {
        if (!__instance.HasStateAuthority) return;
        var clock = Clock;
        if (clock == null) return;
        var profile = clock.perennialProfile;
        if (profile == null) return;

        bool camping = __instance.TimeSpeed == TimeManager.TimeSpeedSetting.CampingFastForward;
        float speed = __instance.originalTimeSpeed;
        if (camping)
            speed *= __instance.campingConfig.campModeSpeedMultiplier * (AtCabin ? 1f : Math.Max(Plugin.CampSpeed.Value, Frozen));
        else
            speed *= Math.Max(Plugin.RidingSpeed.Value, Frozen);
        profile.timeMovementSpeed = speed;
        _scaledProfile = profile.Pointer;

        HoldClock(clock, camping && !AtCabin && Plugin.CampSpeed.Value <= 0f);
        if (!(camping && AtCabin)) Shared.Publish(__instance);
        if (camping && Tracking) TrackCamp(__instance, clock);
    }

    private static void HoldClock(CozyTimeModule clock, bool hold)
    {
        var now = clock.currentTime;
        if (!hold)
            _held = null;
        else if (_held == null)
            _held = new MeridiemTime(now.hours, now.minutes, now.seconds, now.milliseconds);
        else if (Math.Abs(DayFraction(now) - DayFraction(_held)) > 2f / 86400f)
            clock.currentTime = new MeridiemTime(_held.hours, _held.minutes, _held.seconds, _held.milliseconds);
    }

    /// Called every frame; the game only runs its own tick on the host.
    internal static void GuestTick()
    {
        var clock = Clock;
        if (Tracking && Shared.IsGuest && clock != null) TrackCamp(TimeManager.Instance, clock);
    }

    private static void TrackCamp(TimeManager time, CozyTimeModule clock)
    {
        float now = DayFraction(clock.currentTime);
        float step = now - _lastTime;
        if (step < 0f) step += 1f;
        _lastTime = now;
        // A step this big is the clock being set back, not time passing.
        if (step > 0.5f) step = 0f;
        Elapsed += step;

        // If the camp is already past a newly set limit, count that limit from now
        // rather than ending the camp on the spot.
        float limit = TimerMinutes > 0 ? float.PositiveInfinity : Limit(time);
        if (limit != _limit)
        {
            _limit = limit;
            _countFrom = Elapsed >= limit ? Elapsed : 0f;
        }
        bool timerDone = RunTimer();
        bool done = _timerMinutes > 0 ? timerDone : Elapsed - _countFrom >= _limit;
        if (_ending || !done || !time.HasStateAuthority) return;
        _ending = true;
        CampManager.Instance.RPC_RequestEndCamping();
    }

    private static bool RunTimer()
    {
        float now = Time.unscaledTime;
        // A long gap between ticks means the game was paused or stalled, which shouldn't eat the timer.
        TimerLeft -= Math.Min(now - _lastRealTime, 1f);
        _lastRealTime = now;
        // A timer changed during the camp counts from the moment it was changed.
        if (_timerMinutes != TimerMinutes)
        {
            _timerMinutes = TimerMinutes;
            TimerLeft = _timerMinutes * 60f;
        }
        return TimerLeft <= 0f;
    }

    /// Both read or leave behind the current speed as the game's normal one,
    /// so hand them the unscaled value or the multiplier would compound.
    [HarmonyPatch(typeof(TimeManager), nameof(TimeManager.OnPortalLoaded))]
    [HarmonyPrefix]
    private static void BeforePortalLoaded(TimeManager __instance) => RestoreGameSpeed(__instance);

    [HarmonyPatch(typeof(TimeManager), nameof(TimeManager.OnDestroy))]
    [HarmonyPrefix]
    private static void BeforeDestroy(TimeManager __instance) => RestoreGameSpeed(__instance);

    private static void RestoreGameSpeed(TimeManager __instance)
    {
        Tracking = false;
        _held = null;
        var clock = Clock;
        PerennialProfile profile = clock == null ? null : clock.perennialProfile;
        if (profile != null && profile.Pointer == _scaledProfile)
            profile.timeMovementSpeed = __instance.originalTimeSpeed;
        _scaledProfile = IntPtr.Zero;
    }
}

[HarmonyPatch]
internal static class CampToolPatches
{
    /// Clicking the panel must not also pitch the camp behind it. The game uses this check for the
    /// marker's colour too, so only an actual click counts: a mouse merely resting there, as it does
    /// when playing with a controller, would keep the marker red.
    [HarmonyPatch(typeof(StateTerrainObjectPlacement), nameof(StateTerrainObjectPlacement.IsPlacementHeightValid))]
    [HarmonyPostfix]
    private static void BlockUnderPanel(ref bool __result)
    {
        if (Panel.Clicking) __result = false;
    }
}
