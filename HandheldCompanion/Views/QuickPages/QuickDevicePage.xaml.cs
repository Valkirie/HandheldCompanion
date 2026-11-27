using HandheldCompanion.Misc;
using HandheldCompanion.ViewModels;
using HandheldCompanion.Views.Windows;
using iNKORE.UI.WPF.Modern.Controls;
using System.Threading.Tasks;
using Page = System.Windows.Controls.Page;

namespace HandheldCompanion.Views.QuickPages;

/// <summary>
///     Interaction logic for QuickDevicePage.xaml
/// </summary>
public partial class QuickDevicePage : Page
{
    private QuickDevicePageViewModel? ViewModel;

    public QuickDevicePage()
    {
        InitializeComponent();

        ViewModel = new QuickDevicePageViewModel(this);
        DataContext = ViewModel;
        ViewModel.RequestAYANEOFlipScreenConfirmation += ViewModel_RequestAYANEOFlipScreenConfirmation;
        IsVisibleChanged += QuickDevicePage_IsVisibleChanged;
    }

    private void QuickDevicePage_IsVisibleChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        // page opened (navigation or overlay shown): pick the display monitor again by the default rule
        if (e.NewValue is true)
            ViewModel?.OnPageShown();
    }

    public QuickDevicePage(string Tag) : this()
    {
        this.Tag = Tag;
    }

    public void Dispose()
    {
        ViewModel?.RequestAYANEOFlipScreenConfirmation -= ViewModel_RequestAYANEOFlipScreenConfirmation;
        IsVisibleChanged -= QuickDevicePage_IsVisibleChanged;
    }

    private async void ViewModel_RequestAYANEOFlipScreenConfirmation(object? sender, TaskCompletionSource<bool> tcs)
    {
        // todo: translate me
        Task<ContentDialogResult> dialogTask = new Dialog(OverlayQuickTools.GetCurrent())
        {
            Title = "Warning",
            Content = "To reactivate the lower screen, press the dual screen button on your device.",
            CloseButtonText = Properties.Resources.ProfilesPage_Cancel,
            PrimaryButtonText = Properties.Resources.ProfilesPage_OK,
            DefaultButton = ContentDialogButton.Primary
        }.ShowAsync();

        await dialogTask; // sync call

        // Set the result based on the dialog outcome
        bool confirmed = dialogTask.Result == ContentDialogResult.Primary;
        tcs.SetResult(confirmed);
    }
}
