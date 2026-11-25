using HandheldCompanion.Devices;
using HandheldCompanion.Managers;
using System.Threading.Tasks;

namespace HandheldCompanion.Controllers.MSI
{
    public class XboxAdaptiveController : XInputController
    {
        private bool resumePending;

        public XboxAdaptiveController()
        { }

        public XboxAdaptiveController(PnPDetails details) : base(details)
        { }

        public async Task<bool> EnableAsync()
        {
            if (!resumePending)
                return true;
            if (IDevice.GetCurrent() is not ROGAlly rogAlly)
                return false;

            // ponytail: the repair worker sequences disable/enable; use a conservative
            // firmware delay until a device-specific ready signal is available.
            await Task.Delay(1000).ConfigureAwait(false);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                bool commandAccepted = rogAlly.XBoxController(false);
                for (int poll = 0; poll < 3; poll++)
                {
                    if (commandAccepted && DeviceManager.GetXInputIndex(GetContainerPath()) != byte.MaxValue)
                    {
                        resumePending = false;
                        return true;
                    }

                    await Task.Delay(1000).ConfigureAwait(false);
                }
            }

            return false;
        }

        public bool Disable()
        {
            if (IDevice.GetCurrent() is not ROGAlly rogAlly)
                return false;

            // Keep restoration pending even if the write fails after reaching the device.
            resumePending = true;
            return rogAlly.XBoxController(true);
        }
    }
}
