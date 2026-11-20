namespace HandheldCompanion.Controllers
{
    public enum ControllerBatteryLevel
    {
        Empty,
        Low,
        Medium,
        Full
    }

    // Null values mean the controller did not report that information.
    public readonly record struct ControllerBattery(
        string Label,
        int? Percent,
        bool? IsCharging = null,
        bool? IsConnected = null,
        bool? IsDocked = null,
        ControllerBatteryLevel? Level = null);
}
