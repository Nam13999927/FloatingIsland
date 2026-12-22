using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.ViewModels;

public sealed partial class IncomingPopupViewModel : ObservableObject
{
    private TaskCompletionSource<bool>? _decisionTcs;
    private string? _activeSessionId;
    private CancellationTokenRegistration _cancelReg;

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private bool _isTextOnly;
    [ObservableProperty] private string _senderAlias = string.Empty;
    [ObservableProperty] private string _summaryTitle = string.Empty;
    [ObservableProperty] private string _summarySubtitle = string.Empty;
    [ObservableProperty] private string _textPreview = string.Empty;
    [ObservableProperty] private bool _isAwaitingDecision;
    [ObservableProperty] private bool _isTransferring;
    [ObservableProperty] private bool _isCompleted;
    [ObservableProperty] private bool _isTextCopied;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string? _firstSavedFilePath;

    public event Action? RequestClosePopup;
    public event Action<string>? BeforeTextCopiedToClipboard;
    public event Action<string, string>? TextCopiedToClipboard;

    public Task<bool> PromptAsync(IncomingTransferRequest request)
    {
        _cancelReg.Dispose();
        _decisionTcs?.TrySetResult(false);
        _decisionTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _activeSessionId = request.SessionId;
        var sessionId = request.SessionId;

        SenderAlias = request.Sender.Alias;
        IsTextOnly = request.IsTextOnly;
        IsAwaitingDecision = true;
        IsTransferring = false;
        IsCompleted = false;
        IsTextCopied = false;
        ProgressPercent = 0;
        FirstSavedFilePath = null;

        if (request.IsTextOnly)
        {
            SummaryTitle = $"{request.Sender.Alias} gửi văn bản";
            SummarySubtitle = "LocalSend v2 (LAN)";
            TextPreview = request.TextPreview ?? string.Empty;
        }
        else
        {
            SummaryTitle = request.Files.Count == 1
                ? Path.GetFileName(request.Files[0].FileName)
                : $"{request.Files.Count} tệp từ {request.Sender.Alias}";
            SummarySubtitle = $"{request.Sender.Alias} · {FormatBytes(request.TotalSize)}";
            TextPreview = string.Empty;
        }

        IsVisible = true;

        _cancelReg = request.CancellationToken.Register(() =>
        {
            _decisionTcs?.TrySetResult(false);
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (_activeSessionId == sessionId && IsAwaitingDecision)
                    Dismiss();
            });
        });

        return _decisionTcs.Task;
    }

    public void OnTransferProgress(TransferProgress progress)
    {
        if (progress.SessionId != _activeSessionId)
            return;

        if (progress.Status == TransferStatus.Transferring)
        {
            IsAwaitingDecision = false;
            IsTransferring = true;
            ProgressPercent = progress.Percentage;
        }
        else if (progress.Status == TransferStatus.Completed)
        {
            IsAwaitingDecision = false;
            IsTransferring = false;
            ProgressPercent = 100;

            if (IsTextOnly)
            {
                var textToCopy = progress.ReceivedText ?? TextPreview;
                if (!string.IsNullOrEmpty(textToCopy))
                {
                    BeforeTextCopiedToClipboard?.Invoke(textToCopy);
                    if (TrySetClipboardText(textToCopy))
                        TextCopiedToClipboard?.Invoke(textToCopy, SenderAlias);
                }
                IsTextCopied = true;
                var sessionId = progress.SessionId;
                _ = AutoCloseAfterDelayAsync(sessionId, 1500);
            }
            else
            {
                FirstSavedFilePath = progress.SavedFilePaths?.FirstOrDefault();
                IsCompleted = true;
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
        IsAwaitingDecision = false;
        if (!IsTextOnly)
            IsTransferring = true;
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
        _cancelReg.Dispose();
        _decisionTcs?.TrySetResult(false);
        IsVisible = false;
        RequestClosePopup?.Invoke();
    }

    private async Task AutoCloseAfterDelayAsync(string sessionId, int delayMs)
    {
        await Task.Delay(delayMs);
        Application.Current?.Dispatcher.Invoke(() =>
        {
            if (_activeSessionId == sessionId)
                Dismiss();
        });
    }

    private static bool TrySetClipboardText(string text)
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
