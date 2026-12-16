using System;

namespace ZenGadgets.Gadgets.Dim;

public sealed class ZenDimService : IDisposable
{
    private DimOverlayWindow? _overlay;

    public int SoftwareDimPercent { get; private set; }
    public int WarmFilterPercent { get; private set; }
    public bool IsOverlayActive => SoftwareDimPercent > 0 || WarmFilterPercent > 0;

    public void SetOverlay(int dimPercent, int warmPercent)
    {
        SoftwareDimPercent = Math.Clamp(dimPercent, 0, 80);
        WarmFilterPercent = Math.Clamp(warmPercent, 0, 70);

        if (!IsOverlayActive)
        {
            _overlay?.Close();
            _overlay = null;
            return;
        }

        if (_overlay == null)
        {
            _overlay = new DimOverlayWindow();
            _overlay.Show();
        }
        _overlay.UpdateTint(SoftwareDimPercent, WarmFilterPercent);
    }

    public void ResetOverlay() => SetOverlay(0, 0);

    public void Dispose()
    {
        _overlay?.Close();
        _overlay = null;
    }
}
