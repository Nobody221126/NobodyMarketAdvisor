using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace NobodyMarketAdvisor;

[BepInPlugin("com.nobodymarketadvisor.plugin", "Nobody Market Advisor", "0.4.3")]
public sealed class AdvisorPlugin : BasePlugin
{
    internal static ManualLogSource Logger { get; private set; } = null!;
    internal static ConfigEntry<bool> PinToHud { get; private set; } = null!;
    internal static ConfigEntry<bool> DailyReminder { get; private set; } = null!;
    internal static ConfigEntry<string> ReminderDates { get; private set; } = null!;

    public override void Load()
    {
        Logger = Log;
        PinToHud = Config.Bind("Display", "PinToHud", false, "Show the most profitable Market offers on the gameplay HUD.");
        DailyReminder = Config.Bind("Display", "DailyReminder", false, "Show one Market update per in-game day.");
        ReminderDates = Config.Bind("State", "ReminderDates", "", "Records the in-game dates on which Market showed a reminder.");

        AdvisorOrders.Install();
        AddComponent<AdvisorPhone>();
        AddComponent<AdvisorHud>();
        Log.LogInfo("Market Advisor loaded.");
    }
}
