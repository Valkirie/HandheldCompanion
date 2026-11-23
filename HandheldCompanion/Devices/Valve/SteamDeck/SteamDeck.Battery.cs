using HandheldCompanion.Managers;
using System;

namespace HandheldCompanion.Devices;
public partial class SteamDeck
{
    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "BatteryChargeLimit":
                bool enabled = Convert.ToBoolean(value);
                switch (enabled)
                {
                    case false:
                        SetMaxBatteryCharge(100);
                        break;
                    case true:
                        int percent = Convert.ToInt32(ManagerFactory.settingsManager.GetInt("BatteryChargeLimitPercent"));
                        SetMaxBatteryCharge(percent);
                        break;
                }

                break;
            case "BatteryChargeLimitPercent":
            {
                int percent = Convert.ToInt32(value);
                SetMaxBatteryCharge(percent);
            }

                break;
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }

    public float GetBattTemperature()
    {
        var data = inpOut?.ReadMemory(BATH_BATL, 2);
        if (data is null)
            return 0;
        return DecodeBatteryTemperature(data, SupportedDevice?.BatteryTempLE == true);
    }

    public int? GetMaxBatteryCharge()
    {
        if (SupportedDevice?.MaxBatteryCharge != true)
            return null;
        var data = inpOut?.ReadMemory(MCBL, 1);
        if (data is null)
            return null;
        if (data[0] > 100)
            return null;
        return data[0];
    }

    public void SetMaxBatteryCharge(int chargeLimit)
    {
        if (SupportedDevice?.MaxBatteryCharge != true)
            return;
        if (chargeLimit < 0 || chargeLimit > 100)
            return;
        byte[] data = BatteryChargePacket(chargeLimit);
        inpOut?.WriteMemory(MCBL, data);
    }
}
