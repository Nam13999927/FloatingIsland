using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;

namespace FloatingIsland.App.ViewModels;

public sealed partial class IncomingPopupViewModel : ObservableObject
{
    private readonly AppSettings? _settings;
    private TaskCompletionSource<bool>? _decisionTcs;
    private string? _activeSessionId;
    private CancellationTokenRegistration _cancelReg;
    private readonly DispatcherTimer _completedAutoCloseTimer;
    private bool _isPointerHovering;
    private string _rawTextPreview = string.Empty;
    private int _incomingFileCount;
    private string? _incomingSingleFileName;
    private IReadOnlyList<string> _incomingFileNames = Array.Empty<string>();
    private string _incomingFormattedSize = string.Empty;
    private string _senderFingerprint = string.Empty;

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private bool _isTextOnly;
    [ObservableProperty] private string _senderAlias = string.Empty;
    [ObservableProperty] private string _summaryTitle = string.Empty;
    [ObservableProperty] private string _summarySubtitle = string.Empty;
    [ObservableProperty] private string _textPreview = string.Empty;
    [ObservableProperty] private bool _showPreviewBox;
    [ObservableProperty] private bool _isPreviewRevealed;
    [ObservableProperty] private bool _isPreviewMasked;
    [ObservableProperty] private bool _canRevealPreview;
    [ObservableProperty] private string _revealToggleLabel = "Show";
    [ObservableProperty] private bool _isAwaitingDecision;
    [ObservableProperty] private bool _isTransferring;
    [ObservableProperty] private bool _isCompleted;
    [ObservableProperty] private bool _isTextCopied;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string? _firstSavedFilePath;

    // Wave 3: Trust & safety metadata
    [ObservableProperty] private DeviceTrustTier _effectiveTier = DeviceTrustTier.Unknown;
    [ObservableProperty] private bool _isTlsVerified;
    [ObservableProperty] private bool _isTlsMismatch;
    [ObservableProperty] private bool _isAliasFingerprintConflict;
    [ObservableProperty] private bool _showSecurityWarningBanner;
    [ObservableProperty] private string _securityWarningText = string.Empty;
    [ObservableProperty] private bool _isPublicWifi;
    [ObservableProperty] private string _trustBadgeText = "Unknown";
    [ObservableProperty] private string _shortFingerprint = string.Empty;
    [ObservableProperty] private bool _showUnverifiedTlsBadge;
    [ObservableProperty] private bool _showPublicWifiBadge;
    [ObservableProperty] private bool _canTrustOnAccept;
    [ObservableProperty] private bool _trustOnAccept;
    [ObservableProperty] private bool _isCompletedFileDangerous;
    [ObservableProperty] private bool _isMyDeviceBadge;
    [ObservableProperty] private bool _isTrustedBadge;

    public bool IsPointerHovering
    {
        get => _isPointerHovering;
        set
        {
            if (_isPointerHovering == value)
                return;
            _isPointerHovering = value;
            if (!IsCompleted || !IsVisible)
                return;

            if (_isPointerHovering)
                _completedAutoCloseTimer.Stop();
            else
                StartCompletedAutoCloseTimer();
        }
    }

    public event Action? RequestClosePopup;
    public event Action? StateChanged;
    public event Action<string, string>? TextCopiedToastRequested;
    public event Action<string>? BeforeTextCopiedToClipboard;
    public event Action<string, string>? TextCopiedToClipboard;
    public event Action<string, string>? TrustSenderRequested;
    public event Action? PromptExpiredWhileVisible;

    public IncomingPopupViewModel(AppSettings? settings = null)
    {
        _settings = settings;
        _completedAutoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _completedAutoCloseTimer.Tick += (_, _) =>
        {
            _completedAutoCloseTimer.Stop();
            if (IsCompleted && IsVisible && !_isPointerHovering)
                Dismiss();
        };
    }

    private void StartCompletedAutoCloseTimer()
    {
        _completedAutoCloseTimer.Stop();
        if (!_isPointerHovering && IsCompleted && IsVisible)
            _completedAutoCloseTimer.Start();
    }

    public Task<bool> PromptAsync(IncomingTransferRequest request)
    {
        _completedAutoCloseTimer.Stop();
        _cancelReg.Dispose();
        _decisionTcs?.TrySetResult(false);
        _decisionTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _activeSessionId = request.SessionId;
        var sessionId = request.SessionId;

        SenderAlias = request.Sender.Alias;
        _senderFingerprint = request.Sender.Fingerprint ?? string.Empty;
        EffectiveTier = request.EffectiveTier;
        IsTlsVerified = request.IsTlsVerified;
        IsTlsMismatch = request.IsTlsMismatch;
        IsAliasFingerprintConflict = request.IsAliasFingerprintConflict;
        ShowSecurityWarningBanner = request.IsTlsMismatch || request.IsAliasFingerprintConflict;
        SecurityWarningText = request.IsTlsMismatch
            ? "Certificate mismatch — sender identity cannot be verified."
            : (request.IsAliasFingerprintConflict
                ? "Same device name as a saved device, but different fingerprint."
                : string.Empty);
        IsPublicWifi = request.NetworkTrust == NetworkTrustLevel.Public;
        IsMyDeviceBadge = request.EffectiveTier == DeviceTrustTier.MyDevice;
        IsTrustedBadge = request.EffectiveTier == DeviceTrustTier.Trusted;
        TrustBadgeText = request.EffectiveTier switch
        {
            DeviceTrustTier.MyDevice => "My Device",
            DeviceTrustTier.Trusted => "Trusted",
            _ => "Unknown"
        };
        ShortFingerprint = FingerprintFormatter.ShortDisplay(_senderFingerprint);
        ShowUnverifiedTlsBadge = !request.IsTlsVerified;
        ShowPublicWifiBadge = IsPublicWifi;
        TrustOnAccept = false;
        CanTrustOnAccept = request.EffectiveTier == DeviceTrustTier.Unknown && request.IsTlsVerified && !request.IsTlsMismatch;
        IsCompletedFileDangerous = false;

        IsTextOnly = request.IsTextOnly;
        IsPreviewRevealed = false;
        CanRevealPreview = _settings?.HideIncomingTransferPreview ?? true;
        IsAwaitingDecision = true;
        IsTransferring = false;
        IsCompleted = false;
        IsTextCopied = false;
        ProgressPercent = 0;
        FirstSavedFilePath = null;

        if (request.IsTextOnly)
        {
            _rawTextPreview = request.TextPreview ?? string.Empty;
            _incomingFileCount = 0;
            _incomingSingleFileName = null;
            _incomingFileNames = Array.Empty<string>();
            _incomingFormattedSize = string.Empty;
        }
        else
        {
            _rawTextPreview = string.Empty;
            _incomingFileCount = request.Files.Count;
            _incomingFileNames = request.Files
                .Select(f => Path.GetFileName(f.FileName))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
            _incomingSingleFileName = _incomingFileNames.Count > 0 ? _incomingFileNames[0] : null;
            _incomingFormattedSize = FormatBytes(request.TotalSize);
        }
        ApplyFormattedIncomingSummary();

        IsVisible = true;
        StateChanged?.Invoke();

        _cancelReg = request.CancellationToken.Register(() =>
        {
            _decisionTcs?.TrySetResult(false);
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (_activeSessionId == sessionId && IsAwaitingDecision)
                {
                    PromptExpiredWhileVisible?.Invoke();
                    Dismiss();
                }
            });
        });

        return _decisionTcs.Task;
    }

    private void ApplyFormattedIncomingSummary()
    {
        bool shouldMask = (_settings?.HideIncomingTransferPreview ?? true) && !IsPreviewRevealed;
        IsPreviewMasked = shouldMask;
        RevealToggleLabel = IsPreviewRevealed ? "Hide" : "Show";

        var formatted = IsTextOnly
            ? PrivacyMaskFormatter.FormatIncomingTextSummary(SenderAlias, _rawTextPreview, shouldMask)
            : PrivacyMaskFormatter.FormatIncomingFilesSummary(SenderAlias, _incomingFileCount, _incomingSingleFileName, _incomingFormattedSize, shouldMask, _incomingFileNames);

        SummaryTitle = formatted.Title;
        SummarySubtitle = formatted.Subtitle;
        TextPreview = formatted.PreviewText;
        ShowPreviewBox = IsAwaitingDecision && (IsTextOnly || (!shouldMask && !string.IsNullOrWhiteSpace(TextPreview)));
    }

    public void ShowAutoAcceptedCompleted(string senderAlias, IReadOnlyList<string> savedPaths, DeviceTrustTier tier, bool hasDangerousFile = false)
    {
        _completedAutoCloseTimer.Stop();
        _decisionTcs?.TrySetResult(false);
        _decisionTcs = null;
        _cancelReg.Dispose();
        _activeSessionId = null;

        SenderAlias = senderAlias;
        EffectiveTier = tier;
        IsMyDeviceBadge = tier == DeviceTrustTier.MyDevice;
        IsTrustedBadge = tier == DeviceTrustTier.Trusted;
        TrustBadgeText = tier == DeviceTrustTier.MyDevice ? "My Device" : "Trusted";
        ShortFingerprint = string.Empty;
        ShowUnverifiedTlsBadge = false;
        ShowPublicWifiBadge = false;
        CanTrustOnAccept = false;
        TrustOnAccept = false;
        IsTextOnly = false;
        IsAwaitingDecision = false;
        ShowPreviewBox = false;
        IsTransferring = false;
        IsCompleted = true;
        ProgressPercent = 100;
        FirstSavedFilePath = savedPaths.FirstOrDefault();
        IsCompletedFileDangerous = tier != DeviceTrustTier.MyDevice && hasDangerousFile;

        bool hidePreview = _settings?.HideIncomingTransferPreview ?? true;
        var names = savedPaths.Select(Path.GetFileName).Where(n => !string.IsNullOrWhiteSpace(n)).Cast<string>().ToList();
        var formatted = PrivacyMaskFormatter.FormatIncomingFilesSummary(
            senderAlias,
            names.Count,
            names.FirstOrDefault(),
            string.Empty,
            hidePreview,
            names);
        SummaryTitle = hidePreview ? "File saved" : formatted.Title;
        SummarySubtitle = tier == DeviceTrustTier.MyDevice ? $"{senderAlias} · My Device" : $"{senderAlias} · LAN";
        TextPreview = string.Empty;

        IsVisible = true;
        StateChanged?.Invoke();
        StartCompletedAutoCloseTimer();
    }

    [RelayCommand]
    private void ToggleRevealPreview()
    {
        IsPreviewRevealed = !IsPreviewRevealed;
        ApplyFormattedIncomingSummary();
        StateChanged?.Invoke();
    }

    public void OnTransferProgress(TransferProgress progress)
    {
        if (progress.SessionId != _activeSessionId)
            return;

        if (progress.Status == TransferStatus.Transferring)
        {
            IsAwaitingDecision = false;
            ShowPreviewBox = false;
            IsTransferring = true;
            ProgressPercent = progress.Percentage;
            StateChanged?.Invoke();
        }
        else if (progress.Status == TransferStatus.Completed)
        {
            IsAwaitingDecision = false;
            ShowPreviewBox = false;
            IsTransferring = false;
            ProgressPercent = 100;

            if (IsTextOnly)
            {
                var textToCopy = progress.ReceivedText ?? _rawTextPreview;
                bool copied = false;
                if (!string.IsNullOrEmpty(textToCopy))
                {
                    BeforeTextCopiedToClipboard?.Invoke(textToCopy);
                    if (TrySetClipboardText(textToCopy))
                    {
                        copied = true;
                        TextCopiedToClipboard?.Invoke(textToCopy, SenderAlias);
                    }
                }
                if (copied)
                {
                    IsTextCopied = true;
                    TextCopiedToastRequested?.Invoke("Copied", SenderAlias);
                }
                Dismiss();
            }
            else
            {
                FirstSavedFilePath = progress.SavedFilePaths?.FirstOrDefault();
                IsCompletedFileDangerous = EffectiveTier != DeviceTrustTier.MyDevice &&
                                           progress.HasDangerousFile;
                IsCompleted = true;
                StateChanged?.Invoke();
                StartCompletedAutoCloseTimer();
            }
        }
        else if (progress.Status is TransferStatus.Cancelled or TransferStatus.Failed or TransferStatus.Rejected)
        {
            Dismiss();
        }
    }

    [RelayCommand]
    private void Accept()
    {
        if (CanTrustOnAccept && TrustOnAccept && !string.IsNullOrWhiteSpace(_senderFingerprint))
        {
            TrustSenderRequested?.Invoke(_senderFingerprint, SenderAlias);
        }
        IsAwaitingDecision = false;
        ShowPreviewBox = false;
        IsTransferring = true;
        StateChanged?.Invoke();
        _decisionTcs?.TrySetResult(true);
    }

    [RelayCommand]
    private void Reject()
    {
        _decisionTcs?.TrySetResult(false);
        Dismiss();
    }

    [RelayCommand]
    private void OpenSavedFile()
    {
        if (!string.IsNullOrWhiteSpace(FirstSavedFilePath) && File.Exists(FirstSavedFilePath))
        {
            Process.Start(new ProcessStartInfo(FirstSavedFilePath) { UseShellExecute = true });
        }
        Dismiss();
    }

    [RelayCommand]
    private void OpenSavedFolder()
    {
        if (!string.IsNullOrWhiteSpace(FirstSavedFilePath) && File.Exists(FirstSavedFilePath))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{FirstSavedFilePath}\"") { UseShellExecute = true });
        }
        Dismiss();
    }

    [RelayCommand]
    private void Dismiss()
    {
        _completedAutoCloseTimer.Stop();
        _cancelReg.Dispose();
        _decisionTcs?.TrySetResult(false);
        IsVisible = false;
        IsAwaitingDecision = false;
        ShowPreviewBox = false;
        IsTransferring = false;
        IsCompleted = false;
        RequestClosePopup?.Invoke();
        StateChanged?.Invoke();
    }

    public static bool TrySetClipboardText(string text)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch
            {
                if (attempt < 2)
                    Thread.Sleep(25);
            }
        }
        return false;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.##} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.##} GB";
    }
}
