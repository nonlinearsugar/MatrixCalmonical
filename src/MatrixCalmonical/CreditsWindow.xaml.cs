using System.Windows;
using System.Windows.Interop;

namespace MatrixCalmonical;

public partial class CreditsWindow : Window
{
    public CreditsWindow()
    {
        InitializeComponent();
        NoticesTextBox.Text = EngineExtractor.ReadThirdPartyNotices();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int dark = 1;
        NativeWin32.DwmSetWindowAttribute(hwnd, NativeWin32.DWMWA_USE_IMMUTABLE_DARK_MODE, ref dark, sizeof(int));
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
