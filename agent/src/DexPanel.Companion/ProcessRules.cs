namespace DexPanel.Companion;

/// <summary>Which apps the phone may never end.</summary>
internal static class ProcessRules
{
    /// <summary>Windows itself and DexPanel: ending these would break the PC or the panel.</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost",
        "dwm", "fontdrvhost", "sihost", "ctfmon", "conhost", "explorer", "taskhostw", "audiodg", "spoolsv", "LogonUI",
        "StartMenuExperienceHost", "ShellExperienceHost", "SearchHost", "TextInputHost", "RuntimeBroker", "dllhost",
        "MsMpEng", "NisSrv", "SecurityHealthService", "SecurityHealthSystray", "SgrmBroker", "WUDFHost", "Memory Compression",
        "DexPanel.Agent", "DexPanel.Companion",
    };

    public static bool IsProtected(string name) => Protected.Contains(name);
}
