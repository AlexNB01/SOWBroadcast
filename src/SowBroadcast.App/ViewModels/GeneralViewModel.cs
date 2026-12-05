using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SowBroadcast.App.Services;
using SowBroadcast.Core.Model;

namespace SowBroadcast.App.ViewModels;

/// <summary>
/// The General tab: casters and host, the two broadcast logos and the status text. (The overlay colours are gone from the tab: the
/// overlays use the Suomi OW palette. Saved colours stay in the state untouched, for the legacy file contract.)
/// </summary>
public sealed partial class GeneralViewModel : ObservableObject
{
    private readonly IImagePicker _images;
    private readonly string? _logoFolder;
    private bool _loading;

    public GeneralViewModel(IImagePicker images, string? logoFolder)
    {
        _images = images;
        _logoFolder = logoFolder;
    }

    [ObservableProperty] private string _host = "";
    [ObservableProperty] private string _caster1 = "";
    [ObservableProperty] private string _caster2 = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _shortStatusText = "";
    [ObservableProperty] private string? _overlayLogoPath;
    [ObservableProperty] private string? _transitionLogoPath;

    /// <summary>Raised when the user changed something (not while a state is being loaded).</summary>
    public event Action? Edited;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        RaiseEdited();
    }

    private void RaiseEdited()
    {
        if (!_loading) Edited?.Invoke();
    }

    [RelayCommand]
    private async Task LoadOverlayLogoAsync()
    {
        var path = await _images.PickImageAsync("Select overlay logo", _logoFolder);
        if (path is not null) OverlayLogoPath = path;
    }

    [RelayCommand]
    private async Task LoadTransitionLogoAsync()
    {
        var path = await _images.PickImageAsync("Select transition logo", _logoFolder);
        if (path is not null) TransitionLogoPath = path;
    }

    public void Load(AppState state) => Show(state.General);

    /// <summary>Back to the defaults. The series length and player count belong to the Match tab and are not touched.</summary>
    public void Reset() => Show(new GeneralSettings(), raiseEdited: true);

    private void Show(GeneralSettings g, bool raiseEdited = false)
    {
        _loading = !raiseEdited;
        try
        {
            Host = g.Host;
            Caster1 = g.Caster1;
            Caster2 = g.Caster2;
            StatusText = g.StatusText;
            ShortStatusText = g.ShortStatusText;
            OverlayLogoPath = string.IsNullOrEmpty(g.OverlayLogoPath) ? null : g.OverlayLogoPath;
            TransitionLogoPath = string.IsNullOrEmpty(g.TransitionLogoPath) ? null : g.TransitionLogoPath;
        }
        finally { _loading = false; }
    }

    public AppState ApplyTo(AppState state) => state with
    {
        General = state.General with
        {
            Host = Host.Trim(),
            Caster1 = Caster1.Trim(),
            Caster2 = Caster2.Trim(),
            StatusText = StatusText.Trim(),
            ShortStatusText = ShortStatusText.Trim(),
            OverlayLogoPath = string.IsNullOrEmpty(OverlayLogoPath) ? null : OverlayLogoPath,
            TransitionLogoPath = string.IsNullOrEmpty(TransitionLogoPath) ? null : TransitionLogoPath,
        },
    };
}
