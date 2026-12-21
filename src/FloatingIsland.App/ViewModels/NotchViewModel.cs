using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;

namespace FloatingIsland.App.ViewModels;

public enum NotchTabKind
{
    Now,
    LocalSend,
    Clipboard,
    Notes,
    Screenshot,
    Record
}

public sealed partial class NotchViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly NotchStateMachine _stateMachine = new(TimeSpan.FromMilliseconds(350));

    [ObservableProperty] private NotchVisualState _visualState = NotchVisualState.FullPill;
    [ObservableProperty] private NotchTabKind _activeTab = NotchTabKind.Now;
    [ObservableProperty] private bool _isPointerInsideNotch;
    [ObservableProperty] private bool _isPinnedOpen;
    [ObservableProperty] private bool _isDragOverDropZone;
    [ObservableProperty] private bool _hasMaximizedWindow;
    [ObservableProperty] private bool _isExclusiveFullscreen;
    [ObservableProperty] private bool _isWindowMovingOrResizing;

    public NowTabViewModel NowTab { get; }
    public LocalSendTabViewModel LocalSendTab { get; }
    public event Action? OpenSettingsRequested;

    public NotchViewModel(
        AppSettings settings,
        NowTabViewModel nowTab,
        LocalSendTabViewModel localSendTab)
    {
        _settings = settings;
        NowTab = nowTab;
        LocalSendTab = localSendTab;
    }

    public NotchVisualState EvaluateState()
    {
        var snapshot = new NotchEnvironmentSnapshot(
            DisplayMode: _settings.DisplayMode,
            HideOnExclusiveFullscreen: _settings.HideOnExclusiveFullscreen,
            IsExclusiveFullscreen: IsExclusiveFullscreen,
            HasMaximizedWindow: HasMaximizedWindow,
            IsWindowMovingOrResizing: IsWindowMovingOrResizing,
            IsPointerInsideNotch: IsPointerInsideNotch,
            IsPinnedOpen: IsPinnedOpen,
            IsDragOverDropZone: IsDragOverDropZone,
            IsMediaPlaying: NowTab.IsPlaying,
            HasActiveTransfer: LocalSendTab.IsSending);

        var next = _stateMachine.Evaluate(snapshot, DateTimeOffset.UtcNow);
        if (next != VisualState)
            VisualState = next;
        return VisualState;
    }

    [RelayCommand]
    private void SelectTab(NotchTabKind tab)
    {
        ActiveTab = tab;
        IsPinnedOpen = true;
        EvaluateState();
    }

    [RelayCommand]
    private void OpenSettings() => OpenSettingsRequested?.Invoke();

    [RelayCommand]
    private void CollapseNow()
    {
        IsPinnedOpen = false;
        IsPointerInsideNotch = false;
        EvaluateState();
    }
}
