using System;
using Fusion;
using HarmonyLib;

namespace CampTime;

/// The settings everyone in a session plays with.
internal readonly record struct Settings(CampEnd Ends, int TimerMinutes, float CampSpeed, int UsualHours, bool Locked)
{
    // Packed into the 23 mantissa bits of a float between 1 and 2, exclusive. From the lowest:
    // 2 for the marker, 2 for when the camp ends, 7 for the timer, 6 for the camp speed,
    // 5 for the hours, 1 for the lock. The marker is a value version 0.6 rejects and never sends.
    private const int Bits = 1 << 23;
    private const int Marker = 3;

    // Speeds that are not a multiple of an eighth. They use codes above 40 (x5), which version 0.7
    // rejects, so it ignores them instead of showing a wrong speed. Only ever add to the end.
    private static readonly float[] ExtraSpeeds = { 0.01f, 0.02f, 0.03f, 0.05f, 0.1f, 0.15f, 0.2f, 0.3f, 0.4f, 0.6f, 0.7f, 0.8f, 0.9f };

    private static float SpeedOf(int code) => code <= 40 ? code / 8f : code - 41 < ExtraSpeeds.Length ? ExtraSpeeds[code - 41] : -1f;

    private static int CodeOf(float speed)
    {
        int best = 0;
        for (int code = 1; code <= 40 + ExtraSpeeds.Length; code++)
            if (Math.Abs(SpeedOf(code) - speed) < Math.Abs(SpeedOf(best) - speed)) best = code;
        return best;
    }

    internal float Encode()
    {
        int packed = Marker | (int)Ends << 2 | TimerMinutes << 4 | CodeOf(CampSpeed) << 11
            | UsualHours << 17 | (Locked ? 1 << 22 : 0);
        return 1f + (float)packed / Bits;
    }

    internal static bool TryDecode(float value, out Settings settings)
    {
        settings = default;
        if (!(value > 1f && value < 2f)) return false;
        int packed = (int)((value - 1f) * Bits);
        if ((packed & 3) != Marker) return false;
        settings = new Settings((CampEnd)(packed >> 2 & 3), packed >> 4 & 127, SpeedOf(packed >> 11 & 63), packed >> 17 & 31, packed >> 22 == 1);
        return (int)settings.Ends <= 2 && settings.TimerMinutes is >= 1 and <= 120 && settings.CampSpeed is >= 0f and <= 5f && settings.UsualHours <= 24;
    }
}

/// Shares the host's settings and lets the other players change them, using only things the game
/// already sends, so players without the mod are not affected.
///
/// Host to everyone: TimeManager.CampingEndTime. The game only reads it on the host, where its own
/// values are below 1, so anything above also means "this camp doesn't end by itself".
/// Player to host: RPC_SetTimeScale, a debug message that only goes to the host. It is sent only
/// once the host is known to have the mod.
[HarmonyPatch]
internal static class Shared
{
    private static IntPtr _session;
    private static Settings? _fromHost;

    internal static bool InSession
    {
        get
        {
            var time = TimeManager.Instance;
            return time != null && time.Object != null && TimePatches.Clock != null;
        }
    }

    internal static bool IsGuest => InSession && !TimeManager.Instance.HasStateAuthority;

    private static Settings Own => new(Plugin.CampEnds.Value, Plugin.TimerLength.Value, Plugin.CampSpeed.Value,
        Plugin.CampHours.Value, !Plugin.OthersCanChange.Value);

    /// Null for a guest whose host doesn't have the mod.
    internal static Settings? Current => IsGuest ? _fromHost : Own;

    internal static bool CanChange => !IsGuest || _fromHost is { Locked: false };

    internal static void Change(Settings settings)
    {
        if (!CanChange) return;
        if (IsGuest) TimeManager.Instance.RPC_SetTimeScale(settings.Encode());
        else Store(settings);
    }

    private static void Store(Settings settings)
    {
        Plugin.CampEnds.Value = settings.Ends;
        Plugin.TimerLength.Value = settings.TimerMinutes;
        Plugin.CampSpeed.Value = settings.CampSpeed;
    }

    /// Called on the host, except during a cabin camp, when the game needs the value itself.
    internal static void Publish(TimeManager time)
    {
        float value = Own.Encode();
        if (time.CampingEndTime != value) time.CampingEndTime = value;
    }

    /// Called every frame.
    internal static void Receive()
    {
        if (!IsGuest) return;
        var time = TimeManager.Instance;
        if (_session != time.Pointer)
        {
            _session = time.Pointer;
            _fromHost = null;
        }
        if (Settings.TryDecode(time.CampingEndTime, out var settings)) _fromHost = settings;
    }

    [HarmonyPatch(typeof(TimeManager), nameof(TimeManager.RPC_SetTimeScale))]
    [HarmonyPrefix]
    private static bool BeforeSetTimeScale(TimeManager __instance, float timeScale)
    {
        // InvokeRpc is set while a message that arrived from another player is being run.
        if (!__instance.HasStateAuthority || !NetworkBehaviourUtils.InvokeRpc) return true;
        if (!Settings.TryDecode(timeScale, out var settings)) return true;
        // The skipped method would have cleared this; left set, the next message would not be sent.
        NetworkBehaviourUtils.InvokeRpc = false;
        if (Plugin.OthersCanChange.Value)
        {
            Store(settings);
            Plugin.Logger.LogInfo($"Another player changed the settings: camp ends {settings.Ends}, timer {settings.TimerMinutes} min, camp time x{settings.CampSpeed}");
        }
        return false;
    }
}
