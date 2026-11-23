namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet2
{
    // EC registers for Legion Go 2 fan control (from https://github.com/Rodpad/LeGo2-Fan-Control)
    private const ushort REG_RPM_READ = 0xC6C0; // current fan RPM (2 bytes LE)
    private const ushort REG_FACTORY_TARGET = 0xC6C2; // factory fan target RPM (2 bytes LE)
    private const ushort REG_OVERRIDE_WRITE = 0xC6C8; // fan RPM override (2 bytes LE, write 0 to release)
    private const ushort REG_POWER_MODE = 0xC683; // current power mode byte
}
