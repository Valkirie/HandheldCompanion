using HandheldCompanion.Helpers;
using HandheldCompanion.Managers;
using HandheldCompanion.ViewModels;
using iNKORE.UI.WPF.Controls;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Page = System.Windows.Controls.Page;

namespace HandheldCompanion.Views.Pages;

/// <summary>
///     Interaction logic for OverlayPage.xaml
/// </summary>
public partial class OverlayPage : Page
{
    private readonly OverlayPageViewModel ViewModel;

    public OverlayPage()
    {
        ViewModel = new OverlayPageViewModel(false);
        DataContext = ViewModel;
        InitializeComponent();
        Loaded += OverlayPage_Loaded;
        Unloaded += OverlayPage_Unloaded;

        // manage events
        switch (ManagerFactory.settingsManager.Status)
        {
            default:
            case ManagerStatus.Initializing:
                ManagerFactory.settingsManager.Initialized += SettingsManager_Initialized;
                break;
            case ManagerStatus.Initialized:
                QuerySettings();
                break;
        }

    }

    private void SettingsManager_Initialized()
    {
        QuerySettings();
    }

    private void QuerySettings()
    {
        // manage events
        ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

        // raise events
        SettingsManager_SettingValueChanged("OverlayControllerAlignment", ManagerFactory.settingsManager.GetString("OverlayControllerAlignment"), false, true);
        SettingsManager_SettingValueChanged("OverlayControllerSize", ManagerFactory.settingsManager.GetString("OverlayControllerSize"), false, true);
        SettingsManager_SettingValueChanged("OverlayRenderAntialiasing", ManagerFactory.settingsManager.GetString("OverlayRenderAntialiasing"), false, true);
        SettingsManager_SettingValueChanged("OverlayTrackpadsSize", ManagerFactory.settingsManager.GetString("OverlayTrackpadsSize"), false, true);
        SettingsManager_SettingValueChanged("OverlayFaceCamera", ManagerFactory.settingsManager.GetString("OverlayFaceCamera"), false, true);
        SettingsManager_SettingValueChanged("OverlayControllerRestingPitch", ManagerFactory.settingsManager.GetString("OverlayControllerRestingPitch"), false, true);
        SettingsManager_SettingValueChanged("OverlayTrackpadsAlignment", ManagerFactory.settingsManager.GetString("OverlayTrackpadsAlignment"), false, true);
        SettingsManager_SettingValueChanged("OverlayTrackpadsOpacity", ManagerFactory.settingsManager.GetString("OverlayTrackpadsOpacity"), false, true);
        SettingsManager_SettingValueChanged("OverlayControllerOpacity", ManagerFactory.settingsManager.GetString("OverlayControllerOpacity"), false, true);
        SettingsManager_SettingValueChanged("OverlayControllerBackgroundColor", ManagerFactory.settingsManager.GetString("OverlayControllerBackgroundColor"), false, true);
        SettingsManager_SettingValueChanged("OverlayControllerAlwaysOnTop", ManagerFactory.settingsManager.GetString("OverlayControllerAlwaysOnTop"), false, true);
        SettingsManager_SettingValueChanged("OverlayControllerMotion", ManagerFactory.settingsManager.GetString("OverlayControllerMotion"), false, true);
        SettingsManager_SettingValueChanged("OnScreenDisplayRefreshRate", ManagerFactory.settingsManager.GetString("OnScreenDisplayRefreshRate"), false, true);
    }

    public OverlayPage(string Tag) : this()
    {
        this.Tag = Tag;
        this.Loaded += OverlayPage_Loaded;
        this.Unloaded += OverlayPage_Unloaded;
    }

    private void OverlayPage_Loaded(object sender, RoutedEventArgs e) => ViewModel.OnPageLoaded();

    private void OverlayPage_Unloaded(object sender, RoutedEventArgs e) => ViewModel.OnPageUnloaded();

    private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        if (temporary)
            return;

        // UI thread
        UIHelper.TryBeginInvoke(() =>
        {
            switch (name)
            {
                case "OverlayControllerAlignment":
                    UpdateUI_ControllerPosition(Convert.ToInt32(value));
                    break;
                case "OverlayControllerSize":
                    SliderControllerSize.Value = Convert.ToDouble(value);
                    break;
                case "OverlayRenderAntialiasing":
                    Toggle_RenderAA.IsOn = Convert.ToBoolean(value);
                    break;
                case "OverlayTrackpadsSize":
                    SliderTrackpadsSize.Value = Convert.ToDouble(value);
                    break;
                case "OverlayFaceCamera":
                    Toggle_FaceCamera.IsOn = Convert.ToBoolean(value);
                    break;
                case "OverlayControllerRestingPitch":
                    Slider_RestingPitch.Value = Convert.ToDouble(value);
                    break;
                case "OverlayTrackpadsAlignment":
                    UpdateUI_TrackpadsPosition(Convert.ToInt32(value));
                    break;
                case "OverlayTrackpadsOpacity":
                    SliderTrackpadsOpacity.Value = Convert.ToDouble(value);
                    break;
                case "OverlayControllerOpacity":
                    SliderControllerOpacity.Value = Convert.ToDouble(value);
                    break;
                case "OverlayControllerBackgroundColor":
                    ColorPicker.SelectedColor = (Color)ColorConverter.ConvertFromString(Convert.ToString(value));
                    break;
                case "OverlayControllerAlwaysOnTop":
                    Toggle_AlwaysOnTop.IsOn = Convert.ToBoolean(value);
                    break;
                case "OverlayControllerMotion":
                    Toggle_MotionActivated.IsOn = Convert.ToBoolean(value);
                    break;
                case "OnScreenDisplayRefreshRate":
                    SliderOnScreenUpdateRate.Value = Convert.ToDouble(value);
                    break;
            }
        });
    }

    public void Dispose()
    {
        ViewModel.OnPageUnloaded();
        ViewModel.Dispose();

        // manage events
        ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
        ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
    }

    private void UpdateUI_TrackpadsPosition(int trackpadsAlignment)
    {
        foreach (Button button in OverlayTrackpadsAlignment.Children)
            if (int.Parse((string)button.Tag) == trackpadsAlignment)
                button.Style = Application.Current.FindResource("AccentButtonStyle") as Style;
            else
                button.Style = Application.Current.FindResource("DefaultButtonStyle") as Style;
    }

    private void UpdateUI_ControllerPosition(int controllerAlignment)
    {
        foreach (SimpleStackPanel panel in OverlayControllerAlignment.Children)
            foreach (Button button in panel.Children)
                if (int.Parse((string)button.Tag) == controllerAlignment)
                    button.Style = Application.Current.FindResource("AccentButtonStyle") as Style;
                else
                    button.Style = Application.Current.FindResource("DefaultButtonStyle") as Style;
    }

    private void SliderControllerSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayControllerSize", SliderControllerSize.Value);
    }

    private void SliderTrackpadsSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayTrackpadsSize", SliderTrackpadsSize.Value);
    }

    private void ControllerAlignment_Click(object sender, RoutedEventArgs e)
    {
        var Tag = int.Parse((string)((Button)sender).Tag);
        UpdateUI_ControllerPosition(Tag);

        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayControllerAlignment", Tag);
    }

    private void TrackpadsAlignment_Click(object sender, RoutedEventArgs e)
    {
        var Tag = int.Parse((string)((Button)sender).Tag);
        UpdateUI_TrackpadsPosition(Tag);

        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayTrackpadsAlignment", Tag);
    }

    private void SliderTrackpadsOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayTrackpadsOpacity", SliderTrackpadsOpacity.Value);
    }

    private void Toggle_MotionActivated_Toggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayControllerMotion", Toggle_MotionActivated.IsOn);
    }

    private void Toggle_FaceCamera_Toggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayFaceCamera", Toggle_FaceCamera.IsOn);
    }

    private void Slider_RestingPitch_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayControllerRestingPitch", Slider_RestingPitch.Value);
    }

    private void Toggle_RenderAA_Toggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayRenderAntialiasing", Toggle_RenderAA.IsOn);
    }

    private void Slider_Framerate_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayRenderInterval", Slider_Framerate.Value);
    }

    private void SliderControllerOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayControllerOpacity", SliderControllerOpacity.Value);
    }

    private void StandardColorPicker_ColorChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayControllerBackgroundColor", ColorPicker.SelectedColor);
    }

    private void Toggle_AlwaysOnTop_Toggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OverlayControllerAlwaysOnTop", Toggle_AlwaysOnTop.IsOn);
    }

    private void SliderOnScreenUpdateRate_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded)
            return;

        ManagerFactory.settingsManager.SetProperty("OnScreenDisplayRefreshRate", SliderOnScreenUpdateRate.Value);
    }

}