#if WPF
using System.Windows.Controls;
#else
using Microsoft.UI.Xaml.Controls;
#endif

namespace Mica.Brightness;

public sealed partial class Panel : UserControl
{
    private readonly PanelState state = new();
    private bool syncing;

    public Panel()
    {
        InitializeComponent();
        Laptop.ValueChanged += (_, _) => Change(true, Laptop.Value);
        Portable.ValueChanged += (_, _) => Change(false, Portable.Value);
#if WPF
        Link.Checked += (_, _) => state.Linked = true;
        Link.Unchecked += (_, _) => state.Linked = false;
#else
        Link.Toggled += (_, _) => state.Linked = Link.IsOn;
#endif
        Reset.Click += (_, _) =>
        {
            state.Reset();
            Linked = false;
            Refresh();
        };
        Dismiss.Click += (_, _) => HideRequested?.Invoke();
        Quit.Click += (_, _) => QuitRequested?.Invoke();
        Refresh();
    }

    public event Action? HideRequested;
    public event Action? QuitRequested;

    internal void FocusBrightness()
    {
#if WPF
        Laptop.Focus();
#else
        Laptop.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
#endif
    }

    private bool Linked
    {
#if WPF
        get => Link.IsChecked == true;
        set => Link.IsChecked = value;
#else
        get => Link.IsOn;
        set => Link.IsOn = value;
#endif
    }

    private void Change(bool laptop, double value)
    {
        if (syncing)
            return;

        state.SetLevel(laptop, value);
        Refresh();
    }

    private void Refresh()
    {
        syncing = true;
        try
        {
            Laptop.Value = state.Laptop;
            Portable.Value = state.Portable;
            LaptopPercent.Text = $"{state.Laptop}%";
            PortablePercent.Text = $"{state.Portable}%";
        }
        finally { syncing = false; }
    }
}
