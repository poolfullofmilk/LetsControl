using System.Windows;
using System.Windows.Media;
using LetsControl.Data.ViewModels;
using LetsControl.Desktop.Interop;
using LetsControl.Services.Input;
using Icons = MudBlazor.Icons;

namespace LetsControl.Desktop;

public sealed partial class QuestionCard : Window
{
    // Room For The Shadow, As In The Markup
    private const double PillMargin = 40;
    private static readonly Geometry s_glyph = Overlay.IconOf(Icons.Material.Rounded.ScreenShare);

    // Where People Look When Someone Enters Their Code
    private readonly ScreenBounds _screen = ScreenMap.AtPointer();
    private readonly Action _open;

    public QuestionCard(Action open)
    {
        InitializeComponent();
        _open = open;
        Glyph.Data = s_glyph;
        SourceInitialized += (_, _) =>
            Overlay.Prepare(this, 0, () => Overlay.Place(this, _screen.Left, _screen.Top, 0, 0));

        // Measured Once Shown On Its Screen, Then On Every Change
        ContentRendered += (_, _) => Overlay.PlaceAtTop(this, _screen, PillMargin, false);
        SizeChanged += (_, _) => Overlay.PlaceAtTop(this, _screen, PillMargin, false);
        DpiChanged += (_, _) => Overlay.PlaceAtTop(this, _screen, PillMargin, false);
    }

    public void ShowOnTop()
    {
        Show();
        Overlay.FadeTo(this, Overlay.Shown);
    }

    public new void Close()
    {
        Overlay.FadeOutAndClose(this);
    }

    private void OnOpen(object sender, RoutedEventArgs eventArgs)
    {
        _open();
    }
}
