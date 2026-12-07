using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace CoverRays;

[BepInPlugin(Guid, Name, Version)]
public class Plugin : BaseUnityPlugin
{
    public const string Guid = "rkmax.coverrays";
    public const string Name = "CoverRays";
    public const string Version = "1.0.0";

    internal static ConfigEntry<KeyCode> Key;
    internal static ConfigEntry<float> RayDuration;
    internal static ConfigEntry<float> PollInterval;
    internal static ConfigEntry<MessageHud.MessageType> MessageType;

    private void Awake()
    {
        Key = Config.Bind("General", "Key", KeyCode.F8,
            "Press while aiming at a fire, fermenter, bed, crafting station, smelter/kiln or beehive to show its " +
            "cover rays and watch it. Press again on a watched piece to stop watching it.");
        RayDuration = Config.Bind("General", "RayDuration", 20f,
            new ConfigDescription("Seconds the rays and the label stay visible. 0 keeps them until you press the key again.",
                new AcceptableValueRange<float>(0f, 600f)));
        PollInterval = Config.Bind("General", "PollInterval", 2f,
            new ConfigDescription("Seconds between checks of watched pieces (and refreshes of the visible rays).",
                new AcceptableValueRange<float>(0.5f, 10f)));
        MessageType = Config.Bind("General", "MessageType", MessageHud.MessageType.TopLeft,
            "Where state-change messages appear: TopLeft or Center.");

        gameObject.AddComponent<CoverOverlay>();
    }
}
