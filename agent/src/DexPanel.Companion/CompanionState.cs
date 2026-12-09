using DexPanel.Contracts;

namespace DexPanel.Companion;

/// <summary>What the window shows about the connection to the agent. Raised on the UI thread.</summary>
internal sealed class CompanionState
{
    public bool AgentConnected { get; private set; }
    public AgentInfo? Agent { get; private set; }
    public HardwareReport? Hardware { get; private set; }

    public event Action? Changed;
    public event Action? HardwareChanged;

    /// <summary>Sends a hardware-summary request to the agent; set by the app.</summary>
    public Func<PipeEnvelope, bool>? RequestHardware { get; set; }

    public void SetHardware(HardwareReport report)
    {
        Hardware = report;
        HardwareChanged?.Invoke();
    }

    public void SetConnected(bool connected)
    {
        AgentConnected = connected;
        if (!connected) Agent = null;
        Changed?.Invoke();
    }

    public void SetAgent(AgentInfo info)
    {
        Agent = info;
        Changed?.Invoke();
    }
}
