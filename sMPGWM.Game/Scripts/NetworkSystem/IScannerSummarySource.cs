using sMPGWM.Scripts.SensorSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public interface IScannerSummarySource
{
    ScannerSummary? ScannerSummary { get; }
}
