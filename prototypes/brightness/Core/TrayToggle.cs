namespace Mica.Brightness;

public enum TrayAction { Show, Hide, Ignore }

public sealed class TrayToggle
{
    private long? closedAt;

    public void Deactivated(long nowMs) => closedAt = nowMs;

    // Explorer may take focus before delivering the icon click. Use a monotonic clock
    // so the click corresponding to that deactivation cannot reopen the flyout.
    public TrayAction Click(bool visible, long nowMs)
    {
        if (visible)
        {
            closedAt = nowMs;
            return TrayAction.Hide;
        }

        return closedAt is long last && nowMs - last < 250 ? TrayAction.Ignore : TrayAction.Show;
    }
}
