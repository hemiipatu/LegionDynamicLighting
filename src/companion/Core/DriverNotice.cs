namespace LegionLightingProfiles.Core;

/// <summary>What Windows reports about the LegionDynamicLighting driver's device.</summary>
public enum DriverState
{
    /// <summary>No device with the driver's hardware ID: the driver is not installed.</summary>
    NotInstalled,

    /// <summary>The device is known but not present, for example after a half-finished removal.</summary>
    Missing,

    /// <summary>The device is present but has a problem code, so the driver is not running.</summary>
    Problem,

    /// <summary>The device is present and working.</summary>
    Running,
}

/// <summary>The driver's device as Windows sees it, with its Device Manager problem code.</summary>
public readonly record struct DriverStatus(DriverState State, int ProblemCode = 0);

/// <summary>Where a notice sends you for help.</summary>
public enum NoticeHelp
{
    /// <summary>The installation guide's Installation section.</summary>
    Install,

    /// <summary>The installation guide's section on a device that is installed but not running.</summary>
    NotRunning,

    /// <summary>Windows' Dynamic Lighting settings.</summary>
    DynamicLightingSettings,
}

/// <summary>
/// A message for when the keyboard cannot be found: a short line for the tray menu, a longer
/// one for a notification, and where to look for help.
/// </summary>
public sealed record DriverNotice(string Menu, string Message, NoticeHelp Help)
{
    // Device Manager problem codes the driver is known to hit.
    private const int Disabled = 22;
    private const int NoDriver = 28;
    private const int UntrustedSignature = 52;

    public const string GuideUrl = "https://github.com/hemiipatu/LegionDynamicLighting/blob/master/docs/INSTALLATION_GUIDE.md";

    /// <summary>
    /// <see cref="Message"/> without "click here", for a place where a button beside it
    /// opens the help instead.
    /// </summary>
    public string Explanation => System.Text.RegularExpressions.Regex.Replace(
        System.Text.RegularExpressions.Regex.Replace(Message, @";\s*click here[^.]*\.", "."), @"\s*Click here[^.]*\.", "");

    /// <summary>The web page or settings page for <see cref="Help"/>.</summary>
    public string HelpTarget => Help switch
    {
        NoticeHelp.Install => GuideUrl + "#-installation",
        NoticeHelp.NotRunning => GuideUrl + "#issue-4-the-device-is-installed-but-not-running",
        _ => "ms-settings:personalization-lighting",
    };

    /// <summary>
    /// Why the keyboard is not found, given the driver's status. Only call this while Dynamic
    /// Lighting lists no LegionDynamicLighting keyboard.
    /// </summary>
    public static DriverNotice For(DriverStatus status) => status.State switch
    {
        DriverState.NotInstalled => new(
            "Driver not installed: how to install it...",
            "The LegionDynamicLighting driver is not installed, so there is no keyboard to light. Install the driver first; click here to see how.",
            NoticeHelp.Install),
        DriverState.Missing => new(
            "Driver device missing: how to reinstall it...",
            "The LegionDynamicLighting driver's device is missing. Run its uninstaller and then its installer again; click here to see how.",
            NoticeHelp.Install),
        DriverState.Problem => status.ProblemCode switch
        {
            Disabled => new(
                "Keyboard device turned off in Device Manager",
                "Legion Spectrum Keyboard (LampArray) is turned off in Device Manager. Turn it on again under Human Interface Devices.",
                NoticeHelp.NotRunning),
            UntrustedSignature => new(
                "Driver not trusted (code 52): how to fix it...",
                "Windows does not trust the LegionDynamicLighting driver's signature (code 52). Run its uninstaller and then its installer again; click here to see how.",
                NoticeHelp.NotRunning),
            NoDriver => new(
                "Driver missing (code 28): how to reinstall it...",
                "The keyboard device has no driver (code 28). Run the LegionDynamicLighting uninstaller and then its installer again; click here to see how.",
                NoticeHelp.Install),
            var code => new(
                $"Driver not running (code {code}): what to do...",
                $"The LegionDynamicLighting driver is installed but not running (code {code}). Click here to see what to do.",
                NoticeHelp.NotRunning),
        },
        _ => new(
            "Keyboard not listed by Dynamic Lighting: open settings...",
            "The LegionDynamicLighting driver is running, but Dynamic Lighting does not list the keyboard. Check that Dynamic Lighting is on; click here to open its settings.",
            NoticeHelp.DynamicLightingSettings),
    };
}
