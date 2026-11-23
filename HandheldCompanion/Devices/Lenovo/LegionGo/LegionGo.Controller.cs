namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGo
{
    protected bool ControllerPassThrough = false;
    public virtual void SetPassthrough(bool enabled)
    {
        ControllerPassThrough = enabled;
    }
}
