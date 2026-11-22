using HandheldCompanion.Misc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using WindowsDisplayAPI.DisplayConfig;
using WindowsDisplayAPI.Native.DisplayConfig;

namespace HandheldCompanion.Managers.Desktop;

public class ScreenResolution : IComparable<ScreenResolution>
{
    public SortedList<int, int> Frequencies;
    public int Height;
    public int Width;
    public int BitsPerPel;

    public ScreenOrientation Orientation => Width > Height ? ScreenOrientation.Landscape : ScreenOrientation.Portrait;

    public ScreenResolution(int dmPelsWidth, int dmPelsHeight, int bitsPerPel)
    {
        Width = dmPelsWidth;
        Height = dmPelsHeight;
        BitsPerPel = bitsPerPel;
        Frequencies = new(Comparer<int>.Create((x, y) => y.CompareTo(x)));
    }

    public override string ToString()
    {
        return $"{Width} x {Height}";
    }

    public int CompareTo(ScreenResolution? other)
    {
        if (other == null) return 1;

        // First compare widths
        int widthComparison = Width.CompareTo(other.Width);
        if (widthComparison != 0)
        {
            return -widthComparison;
        }

        // If widths are equal, compare heights
        return -Height.CompareTo(other.Height);
    }

    public override bool Equals(object? obj)
    {
        if (obj is ScreenResolution other)
        {
            return Width == other.Width && Height == other.Height;
        }
        return false;
    }

    public override int GetHashCode()
    {
        // Combine Width and Height into a single hash code
        return HashCode.Combine(Width, Height);
    }
}

public class ScreenFramelimit
{
    public int index;
    public int limit;

    public ScreenFramelimit(int index, int limit)
    {
        this.index = index;
        this.limit = limit;
    }

    public override string ToString()
    {
        if (limit == 0)
            return "Disabled";

        return $"{limit} FPS";
    }
}

public class ScreenDivider
{
    public int divider;
    public ScreenResolution resolution;

    public ScreenDivider(int divider, ScreenResolution resolution)
    {
        this.divider = divider;
        this.resolution = resolution;
    }

    // todo: localize me
    public override string ToString()
    {
        return $"1/{divider} ({resolution.Width}x{resolution.Height})";
    }
}

public enum ScreenOrientation
{
    Landscape = 0,
    Portrait = 1
}

public class DesktopScreen : IDisposable
{
    public DisplayDevice devMode;
    public Screen? screen;
    public string DevicePath;
    public string FriendlyName;

    // identity, see MonitorIdentity
    public string NormalizedPath = string.Empty;
    public string EdidManufacturer = string.Empty;
    public ushort EdidProductCode;
    public uint EdidSerialNumber;
    public string EdidSerialString = string.Empty;
    public Guid KnownMonitorId = Guid.Empty;

    public string ModelKey => MonitorIdentity.GetModelKey(EdidManufacturer, EdidProductCode);
    public string SerialKey => MonitorIdentity.GetSerialKey(EdidManufacturer, EdidProductCode, EdidSerialNumber, EdidSerialString);
    public string SerialTextKey => MonitorIdentity.GetSerialTextKey(EdidManufacturer, EdidProductCode, EdidSerialNumber, EdidSerialString);

    public bool IsPrimary => screen?.Primary ?? false;
    public bool IsSecondary => !IsPrimary;

    public bool IsInternal => !IsExternal;
    public bool IsExternal
    {
        get
        {
            try
            {
                var target = PathInfo.GetActivePaths()
                    .SelectMany(p => p.TargetsInfo)
                    .FirstOrDefault(t => string.Equals(t.DisplayTarget.DevicePath, DevicePath, StringComparison.OrdinalIgnoreCase));

                // If the screen is not found in the active paths it is inactive/disconnected;
                // treat it as non-external so callers don't mistake it for an external display.
                if (target == null)
                    return false;

                return target.OutputTechnology != DisplayConfigVideoOutputTechnology.Internal;
            }
            catch
            {
                return false;
            }
        }
    }

    public List<ScreenResolution> screenResolutions = new List<ScreenResolution>();
    public List<ScreenDivider> screenDividers = new List<ScreenDivider>();
    public ScreenResolution? nativeResolution;

    private static Dictionary<int, List<ScreenFramelimit>> _cachedFrameLimits = new Dictionary<int, List<ScreenFramelimit>>();

    // Flag: Has Dispose already been called?
    private bool _disposed = false;

    public DesktopScreen(Screen screen)
    {
        this.screen = screen;
        devMode = MultimediaManager.GetDisplay(screen.DeviceName);
        FriendlyName = MultimediaManager.GetDisplayFriendlyName(screen.DeviceName);
        DevicePath = MultimediaManager.GetDisplayPath(screen.DeviceName);
        MonitorIdentity.Populate(this);
    }

    public override string ToString()
    {
        return $"{FriendlyName} - {screen?.DeviceName}";
    }

    public bool HasResolution(ScreenResolution resolution)
    {
        return screenResolutions.Count(a => a.Width == resolution.Width && a.Height == resolution.Height) > 0;
    }

    public ScreenResolution? GetResolution()
    {
        // todo: improve me
        // that's a dirty way to manage native portrait display or rotated display
        ScreenResolution? resolution = screenResolutions.FirstOrDefault(a => a.Width == devMode.dmPelsWidth && a.Height == devMode.dmPelsHeight);
        if (resolution is null)
            resolution = screenResolutions.FirstOrDefault(a => a.Width == devMode.dmPelsHeight && a.Height == devMode.dmPelsWidth);

        return resolution;
    }

    public int GetCurrentFrequency()
    {
        return devMode.dmDisplayFrequency;
    }

    public int GetMaximumFrequency()
    {
        // Find all resolutions matching the current pixel dimensions
        ScreenResolution? currentRes = screenResolutions.FirstOrDefault(r =>
            (r.Width == devMode.dmPelsWidth && r.Height == devMode.dmPelsHeight) ||
            (r.Width == devMode.dmPelsHeight && r.Height == devMode.dmPelsWidth));

        if (currentRes is not null && currentRes.Frequencies.Count > 0)
        {
            // Frequencies is sorted descending, so the first key is the highest
            return currentRes.Frequencies.Keys.First();
        }

        // Fall back to current frequency if the resolution is not found
        return devMode.dmDisplayFrequency;
    }

    // A function that takes a screen frequency int value and returns a list of integer values that are the quotient of the frequency and the closest divisor
    public List<ScreenFramelimit> GetFramelimits()
    {
        return GetFramelimits(GetCurrentFrequency());
    }

    // Same presets for any refresh rate, e.g. the one a game profile applies
    public static List<ScreenFramelimit> GetFramelimits(int refreshRate)
    {
        lock (_cachedFrameLimits)
            return BuildFramelimits(refreshRate);
    }

    private static List<ScreenFramelimit> BuildFramelimits(int refreshRate)
    {
        // A list to store the quotients
        List<ScreenFramelimit> Limits = new List<ScreenFramelimit> { new ScreenFramelimit(0, 0) };
        if (refreshRate <= 0)
            return Limits;

        // A variable to store the divider value, rounded to nearest even number
        int divider = 1;
        int dmDisplayFrequency = RoundToEven(refreshRate);

        if (_cachedFrameLimits.ContainsKey(dmDisplayFrequency))
        {
            return _cachedFrameLimits[dmDisplayFrequency];
        }

        int lowestFPS = dmDisplayFrequency;
        HashSet<int> fpsLimits = new HashSet<int>();

        // A loop to find the lowest possible fps limit option and limits from division
        do
        {
            // If the frequency is divisible by the divider, add the quotient to the list
            if (dmDisplayFrequency % divider == 0)
            {
                int frequency = dmDisplayFrequency / divider;
                if (frequency < 20)
                {
                    break;
                }
                fpsLimits.Add(frequency);
                lowestFPS = frequency;
            }

            // Increase the divider by 1
            divider++;
        } while (true);

        // Loop to fill all possible fps limit options from lowest fps limit (e.g. getting 40FPS for 60Hz)
        int nrOptions = dmDisplayFrequency / lowestFPS;
        for (int i = 1; i < nrOptions; i++)
        {
            fpsLimits.Add(lowestFPS * i);
        }

        // Fill limits
        var orderedFpsLimits = fpsLimits.OrderByDescending(f => f);

        for (int i = 0; i < orderedFpsLimits.Count(); i++)
        {
            Limits.Add(new ScreenFramelimit(i + 1, orderedFpsLimits.ElementAt(i)));
        }

        if (!_cachedFrameLimits.ContainsKey(dmDisplayFrequency))
            _cachedFrameLimits.Add(dmDisplayFrequency, Limits);

        // Return the list of quotients
        return Limits;
    }

    public ScreenFramelimit GetClosest(int fps)
    {
        List<ScreenFramelimit> limits = GetFramelimits();

        ScreenFramelimit? fpsInLimits = limits.FirstOrDefault(l => l.limit == fps);
        if (fpsInLimits is not null)
        {
            return fpsInLimits;
        }

        var diffs = GetFramelimits()
            .Select(limit => (Math.Abs(fps - limit.limit), limit))
            .OrderBy(g => g.Item1)
            .ThenBy(g => g.limit.limit)
            .ToList();

        var lowestDiff = diffs.First().Item1;
        var lowestDiffs = diffs.Where(d => d.Item1 == lowestDiff);

        return lowestDiffs.Last().limit;
    }

    // A function that takes an int as a parameter and returns the closest even number
    private static int RoundToEven(int num)
    {
        if (num % 2 == 0)
            return num;

        return num + 1;
    }

    #region IDisposable Support

    // Public implementation of Dispose pattern callable by consumers.
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    // Protected implementation of Dispose pattern.
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;

        if (disposing)
        {
            screenResolutions?.Clear();
            screenDividers?.Clear();
            screen = null;
        }

        _disposed = true;
    }

    // Destructor (Finalizer)
    ~DesktopScreen()
    {
        Dispose(false);
    }

    #endregion
}