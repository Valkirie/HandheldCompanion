using HandheldCompanion.Shared;
using System;

namespace HandheldCompanion.Devices;
public partial class SteamDeck
{
    private InpOut? inpOut;
    public override bool Open()
    {
        if (IsOpen)
            return true;
        try
        {
            inpOut = new InpOut();
            var data = inpOut?.ReadMemory(PDFV, 2);
            if (data is not null)
                FirmwareVersion = BitConverter.ToUInt16(data);
            else
                FirmwareVersion = 0xFFFF;
            data = inpOut?.ReadMemory(XBID, 1);
            if (data is not null)
                BoardID = data[0];
            else
                BoardID = 0xFF;
            data = inpOut?.ReadMemory(PDCT, 1);
            if (data is not null)
                PDCS = data[0];
            else
                PDCS = 0xFF;
            LogManager.LogInformation("FirmwareVersion: 0x{0:X4}, BoardID: 0x{1:X}, IsSupported: {2}", FirmwareVersion, BoardID, IsSupported);
            return true;
        }
        catch (Exception ex)
        {
            LogManager.LogError("Couldn't initialise VLV0100. ErrorCode: {0}", ex.Message);
            Close();
            return false;
        }
    }

    public override void Close()
    {
        inpOut?.Dispose();
        inpOut = null;
        base.Close();
    }
}
