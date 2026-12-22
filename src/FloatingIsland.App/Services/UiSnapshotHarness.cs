using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Agents;
using FloatingIsland.Core.Capture;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Media;
using FloatingIsland.Core.Notes;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.Media;

namespace FloatingIsland.App.Services;

public static class UiSnapshotHarness
{
    private sealed class NoOpScreenshotService : IScreenshotService
    {
        public PixelRect GetVirtualScreenBounds() => new(0, 0, 1920, 1080);
        public CapturedBitmapData CaptureRect(PixelRect rectPx) => new(1, 1, 4, new byte[4]);
        public CapturedBitmapData CaptureMonitor(string? deviceName) => new(1, 1, 4, new byte[4]);
        public IReadOnlyList<WindowCaptureCandidate> GetVisibleWindows(IntPtr excludeHwnd) => Array.Empty<WindowCaptureCandidate>();
    }

    private sealed class NoOpRecorderService : IScreenRecorderService
    {
        public RecordingState State { get; set; } = RecordingState.Idle;
        public TimeSpan Elapsed { get; set; } = TimeSpan.Zero;
        public event Action<RecordingState>? StateChanged;
        public event Action<CaptureResultInfo>? RecordingCompleted;
        public event Action<string>? RecordingFailed;
        public event Action<string>? RecordingWarning;
        public Task StartAsync(RecordingRequest request, CancellationToken ct = default) { _ = StateChanged; _ = RecordingCompleted; _ = RecordingFailed; _ = RecordingWarning; return Task.CompletedTask; }
        public void Pause() { }
        public void Resume() { }
        public Task StopAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Dispose() { }
    }

    public static int Run(string outputDir)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"fi-snap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        Directory.CreateDirectory(outputDir);

        try
        {
            var settingsPath = Path.Combine(tempRoot, "settings.json");
            var settingsStore = new SettingsStore(settingsPath);
            var settings = new AppSettings
            {
                IslandShape = IslandShape.Notch,
                DisplayMode = NotchDisplayMode.AlwaysFullPill,
                ShowClockDateOnPill = false,
                LyricsSyncEnabled = true,
                AdaptiveSpectrumColors = true,
                ClipboardPersistToDisk = true,
                DeviceAlias = "MacBook-Desk"
            };
            settingsStore.Save(settings);

            var secretStore = new DpapiSecretStore();
            var certPath = Path.Combine(tempRoot, "localsend-cert.dpapi");
            var certInfo = new LocalSendCertificateProvider(certPath, secretStore).GetOrCreateCertificate();
            var peerRegistry = new PeerRegistry(certInfo.Sha256Fingerprint);
            var fileTrayStore = new FileTrayStore();

            var localSendServer = new LocalSendServer(settings, certInfo, peerRegistry);
            var discoveryService = new LocalSendDiscoveryService(peerRegistry, localSendServer.BuildSelfInfo, certInfo.Certificate);
            var localSendClient = new LocalSendClient(localSendServer.BuildSelfInfo, certInfo.Certificate);

            var clipboardStore = new ClipboardHistoryStore(settings, Path.Combine(tempRoot, "clipboard"));
            var notesStore = new NotesStore(Path.Combine(tempRoot, "notes.json"));
            var agentStore = new AgentSessionStore();
            var mediaService = new MediaSessionService();
            var spectrumService = new WasapiSpectrumService();
            var lyricsService = new SyncedLyricsService(settings);

            var sampleArt = CreateSampleGradientBitmap(160, 160, Color.FromRgb(79, 124, 255), Color.FromRgb(186, 104, 255));
            var sampleThumbPng = EncodePng(CreateSampleGradientBitmap(120, 76, Color.FromRgb(56, 189, 248), Color.FromRgb(79, 124, 255)));
            var sampleShot = CreateSampleGradientBitmap(640, 400, Color.FromRgb(22, 27, 45), Color.FromRgb(79, 124, 255));

            // Sample files for Clipboard/FileTray
            var sampleFile1 = Path.Combine(tempRoot, "Architecture-Notes.pdf");
            var sampleFile2 = Path.Combine(tempRoot, "Design-System-v2.fig");
            var sampleFile3 = Path.Combine(tempRoot, "Release-Notes.md");
            File.WriteAllText(sampleFile1, "pdf");
            File.WriteAllText(sampleFile2, "fig");
            File.WriteAllText(sampleFile3, "md");

            // Populate peers
            var peer1 = new LocalSendPeer("192.168.1.42", 53317, "https", "iPhone 16 Pro", "2.1", "iPhone", "mobile", "fp-1", DateTimeOffset.UtcNow);
            var peer2 = new LocalSendPeer("192.168.1.58", 53317, "https", "iPad Air M2", "2.1", "iPad", "tablet", "fp-2", DateTimeOffset.UtcNow);
            peerRegistry.Upsert(peer1);
            peerRegistry.Upsert(peer2);

            // Populate clipboard
            clipboardStore.AddText("https://developer.apple.com/design/human-interface-guidelines/", "Chrome", bypassPause: true, bypassSuppression: true);
            clipboardStore.AddFiles(new[] { sampleFile1, sampleFile2 }, "Explorer", bypassPause: true);
            clipboardStore.AddImage(sampleThumbPng, sampleThumbPng, "Snipping Tool", bypassPause: true);

            // Populate notes
            var note1 = notesStore.CreateNote("Apple UI Polish", "- Thang chu 15 / 12 / 11\n- Luoi khoang cach 4 / 8 / 12 / 16 / 20\n- Bo goc 12 va pill nua chieu cao\n- Giu spring 280 / 26 muot ma");
            notesStore.TogglePin(note1.Id);
            notesStore.CreateNote("LocalSend checklist", "Kiem tra port 53317 va chung chi TLS LAN.");

            // Populate FileTray
            fileTrayStore.AddPaths(new[] { sampleFile1, sampleFile2, sampleFile3 });

            // Build ViewModels
            var nowVm = new NowTabViewModel(settings, mediaService, spectrumService, agentStore, lyricsService);
            var localSendVm = new LocalSendTabViewModel(peerRegistry, discoveryService, localSendClient, fileTrayStore);
            var clipboardVm = new ClipboardTabViewModel(clipboardStore, localSendVm);
            var notesVm = new NotesTabViewModel(notesStore, localSendVm, clipboardStore);
            var popupVm = new IncomingPopupViewModel();
            var captureVm = new CaptureTabViewModel(settings, new NoOpScreenshotService(), new NoOpRecorderService(), localSendVm, clipboardStore, Application.Current.Dispatcher);
            var notchVm = new NotchViewModel(settings, nowVm, localSendVm, clipboardVm, notesVm, popupVm, captureVm);

            // Populate Bluetooth devices
            nowVm.UpdateBluetoothDevices(new[]
            {
                new BluetoothBatteryDevice("bt-1", "AirPods Pro", 82, "audio"),
                new BluetoothBatteryDevice("bt-2", "MX Master 3S", 14, "mouse")
            });

            // Flush dispatcher so ObservableCollections populate
            FlushDispatcher();

            // Create and show NotchWindow offscreen
            var notchWindow = new NotchWindow(settings, notchVm, clipboardStore)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                Top = -10000
            };
            notchWindow.Show();
            FlushDispatcher();

            var applyStateMethod = typeof(NotchWindow).GetMethod("ApplyVisualState", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var updateTabMethod = typeof(NotchWindow).GetMethod("UpdateActiveTabContent", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var revealMethod = typeof(NotchWindow).GetMethod("RevealContentHost", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var navRevealMethod = typeof(Controls.ExpandingNavTabButton).GetMethod("UpdateRevealState", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var rootGrid = (FrameworkElement)notchWindow.FindName("RootGrid");

            // Stop live timers so deterministic sample states stay pinned
            (typeof(NotchWindow).GetField("_pointerTimer", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(notchWindow) as DispatcherTimer)?.Stop();
            (typeof(NotchWindow).GetField("_clockTimer", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(notchWindow) as DispatcherTimer)?.Stop();

            void ForceAllHostsOpaque()
            {
                string[] hostNames =
                {
                    "UltraThinView", "FullPillView", "ExpandedView", "DropToSendView",
                    "IncomingApprovalView", "CaptureResultView",
                    "PillMediaHost", "PillToastHost", "PillAgentHost",
                    "PillTransferHost", "PillClockHost", "PillSystemFlyoutHost", "PillRecordingHost"
                };
                foreach (var n in hostNames)
                {
                    if (notchWindow.FindName(n) is FrameworkElement el)
                    {
                        el.BeginAnimation(UIElement.OpacityProperty, null);
                        el.Opacity = 1.0;
                    }
                }
            }

            void SnapNotch(string fileName, NotchVisualState state, OuterPillMode mode = OuterPillMode.Clock)
            {
                notchVm.ActiveOuterMode = mode;
                notchVm.VisualState = state;
                applyStateMethod.Invoke(notchWindow, new object[] { state, true, true });
                FlushDispatcher();
                ForceAllHostsOpaque();
                foreach (var btnName in new[] { "BtnNow", "BtnClipboard", "BtnFileTray", "BtnNotes" })
                {
                    if (notchWindow.FindName(btnName) is Controls.ExpandingNavTabButton navBtn)
                        navRevealMethod.Invoke(navBtn, new object[] { true });
                }
                FlushDispatcher();
                SaveVisualPng(rootGrid, Path.Combine(outputDir, fileName), NotchWindow.FixedCanvasWidth, NotchWindow.FixedCanvasHeight, Color.FromRgb(0x18, 0x1A, 0x22));
            }

            // Force sample clock text
            nowVm.ClockTime = "22:14";
            nowVm.ClockDate = "Thứ Ba, 22/12";
            nowVm.SpectrumLevels = new float[] { 0.35f, 0.85f, 0.55f, 0.72f };
            nowVm.AdaptiveSpectrumColors = new[]
            {
                Color.FromRgb(79, 124, 255),
                Color.FromRgb(120, 146, 255),
                Color.FromRgb(166, 124, 255),
                Color.FromRgb(196, 112, 240)
            };

            // 1. UltraThinStrip Pills
            nowVm.IsPlaying = false;
            notchVm.UpdateMicPrivacy(false, false, "");
            SnapNotch("pill-ultrathin-clock.png", NotchVisualState.UltraThinStrip, OuterPillMode.Clock);

            nowVm.IsPlaying = true;
            SnapNotch("pill-ultrathin-playing.png", NotchVisualState.UltraThinStrip, OuterPillMode.Media);

            notchVm.UpdateMicPrivacy(true, false, "Zoom");
            SnapNotch("pill-ultrathin-mic.png", NotchVisualState.UltraThinStrip, OuterPillMode.Media);
            notchVm.UpdateMicPrivacy(false, false, "");

            // 2. FullPill states
            nowVm.IsPlaying = false;
            notchVm.ShowClockDateOnPill = false;
            SnapNotch("pill-clock.png", NotchVisualState.FullPill, OuterPillMode.Clock);

            notchVm.ShowClockDateOnPill = true;
            SnapNotch("pill-clock-date.png", NotchVisualState.FullPill, OuterPillMode.Clock);
            notchVm.ShowClockDateOnPill = false;

            // Sample media state
            nowVm.HasMedia = true;
            nowVm.IsPlaying = true;
            nowVm.MediaTitle = "Midnight City";
            nowVm.MediaArtist = "M83";
            nowVm.MediaSubtitle = "M83 · Hurry Up, We're Dreaming";
            nowVm.HasMediaArtist = true;
            nowVm.AlbumArt = sampleArt;
            nowVm.MediaProgressPercent = 48;
            nowVm.ElapsedTimeText = "01:58";
            nowVm.DurationTimeText = "04:03";
            SnapNotch("pill-media.png", NotchVisualState.FullPill, OuterPillMode.Media);

            // Sample AI sessions
            nowVm.AgentSessions.Clear();
            nowVm.AgentSessions.Add(new AgentSessionItemViewModel(new AgentSessionInfo
            {
                SessionId = "s-1",
                Agent = AgentKind.Antigravity,
                WorkspaceName = "FloatingIsland",
                DisplayTitle = "FloatingIsland",
                Status = AgentSessionStatus.Working,
                StartedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-2).AddSeconds(-18)
            }));
            nowVm.AgentSessions.Add(new AgentSessionItemViewModel(new AgentSessionInfo
            {
                SessionId = "s-2",
                Agent = AgentKind.Codex,
                WorkspaceName = "design-tokens",
                DisplayTitle = "design-tokens",
                Status = AgentSessionStatus.Done,
                CompletedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-4),
                LastActivityAtUtc = DateTimeOffset.UtcNow.AddMinutes(-4)
            }));
            nowVm.HasAgentSessions = true;
            nowVm.HasWorkingAgent = true;
            nowVm.HasRecentDoneAgent = true;
            nowVm.AgentSummaryText = "1 working";
            nowVm.ShowAiInRightColumn = false;

            // Agent Working pill
            nowVm.IsPlaying = false;
            SnapNotch("pill-agent.png", NotchVisualState.FullPill, OuterPillMode.AgentWorking);

            // Transient toast pill
            notchVm.ToastTitle = "Đã sao chép";
            notchVm.ToastSubtitle = "Human Interface Guidelines";
            notchVm.ToastIconKind = "Check";
            notchVm.HasActiveToast = true;
            SnapNotch("pill-toast.png", NotchVisualState.FullPill, OuterPillMode.TransientToast);
            notchVm.HasActiveToast = false;

            // Active transfer pill
            localSendVm.IsSending = true;
            localSendVm.ActiveProgressPercent = 64;
            localSendVm.ActiveTransferLabel = "Đang gửi Architecture-Notes.pdf → iPhone 16 Pro";
            SnapNotch("pill-transfer.png", NotchVisualState.FullPill, OuterPillMode.ActiveTransfer);

            // System flyout pill
            localSendVm.IsSending = false;
            notchVm.FlyoutIconKind = "Volume";
            notchVm.FlyoutPercent = 72;
            notchVm.HasSystemFlyout = true;
            SnapNotch("pill-flyout.png", NotchVisualState.FullPill, OuterPillMode.SystemFlyout);
            notchVm.HasSystemFlyout = false;

            // Recording pills
            captureVm.IsRecordingActive = true;
            captureVm.IsRecordingPaused = false;
            captureVm.RecordingElapsedText = "01:24";
            SnapNotch("pill-recording.png", NotchVisualState.FullPill, OuterPillMode.Recording);

            captureVm.IsRecordingPaused = true;
            SnapNotch("pill-recording-paused.png", NotchVisualState.FullPill, OuterPillMode.Recording);
            captureVm.IsRecordingActive = false;
            captureVm.IsRecordingPaused = false;

            // 3. Expanded Tabs
            nowVm.LyricLines.Clear();
            nowVm.LyricLines.Add(new LyricLineViewModel("Waiting in a car"));
            nowVm.LyricLines.Add(new LyricLineViewModel("Waiting for a ride in the dark") { IsActive = true });
            nowVm.LyricLines.Add(new LyricLineViewModel("The night city grows"));
            nowVm.LyricLines.Add(new LyricLineViewModel("Look at the horizon glow"));
            nowVm.HasSyncedLyrics = true;
            nowVm.HasPlainLyrics = false;

            void SnapTab(string fileName, NotchTabKind tab)
            {
                notchVm.ActiveTab = tab;
                updateTabMethod.Invoke(notchWindow, null);
                notchVm.VisualState = NotchVisualState.Expanded;
                applyStateMethod.Invoke(notchWindow, new object[] { NotchVisualState.Expanded, true, true });
                FlushDispatcher();
                if (notchWindow.FindName("ExpandedView") is FrameworkElement expanded)
                    revealMethod.Invoke(notchWindow, new object[] { expanded, true, false });
                ForceAllHostsOpaque();
                foreach (var btnName in new[] { "BtnNow", "BtnClipboard", "BtnFileTray", "BtnNotes" })
                {
                    if (notchWindow.FindName(btnName) is Controls.ExpandingNavTabButton navBtn)
                        navRevealMethod.Invoke(navBtn, new object[] { true });
                }
                FlushDispatcher();
                SaveVisualPng(rootGrid, Path.Combine(outputDir, fileName), NotchWindow.FixedCanvasWidth, NotchWindow.FixedCanvasHeight, Color.FromRgb(0x18, 0x1A, 0x22));
            }

            // Now - Media + Lyrics
            nowVm.HasMedia = true;
            nowVm.IsPlaying = true;
            nowVm.ShowAiInRightColumn = false;
            SnapTab("tab-now-media-lyrics.png", NotchTabKind.Now);

            // Now - Media + AI
            nowVm.ShowAiInRightColumn = true;
            SnapTab("tab-now-media-ai.png", NotchTabKind.Now);

            // Now - Idle AI
            nowVm.HasMedia = false;
            nowVm.IsPlaying = false;
            nowVm.LocalSendStatusText = "LocalSend LAN sẵn sàng";
            SnapTab("tab-now-idle-ai.png", NotchTabKind.Now);

            // Clipboard, FileTray, Notes, LocalSend
            SnapTab("tab-clipboard.png", NotchTabKind.Clipboard);
            SnapTab("tab-filetray.png", NotchTabKind.FileTray);
            SnapTab("tab-notes.png", NotchTabKind.Notes);

            localSendVm.IsSending = true;
            localSendVm.ActiveProgressPercent = 64;
            localSendVm.ActiveTransferLabel = "Đang gửi Architecture-Notes.pdf → iPhone 16 Pro";
            SnapTab("tab-localsend.png", NotchTabKind.LocalSend);
            localSendVm.IsSending = false;

            // Screenshot + Record tabs (before Task 4 merges them) or Capture sub-modes (after Task 4)
            captureVm.LastScreenshot = sampleShot;
            captureVm.HasLastScreenshot = true;
            captureVm.LastScreenshotDimensionsText = "1920 × 1080";
            captureVm.LastScreenshotTimeText = "22:14";
            captureVm.RecordSystemAudio = true;
            captureVm.RecordMicrophone = false;
            captureVm.RecordingFps = 60;
            captureVm.RecordingQualityText = "Chuẩn";

            if (Enum.TryParse<NotchTabKind>("Screenshot", out var screenshotTab) &&
                Enum.TryParse<NotchTabKind>("Record", out var recordTab))
            {
                SnapTab("tab-screenshot.png", screenshotTab);
                SnapTab("tab-record.png", recordTab);
            }
            else if (Enum.TryParse<NotchTabKind>("Capture", out var captureTab))
            {
                var modeProp = typeof(CaptureTabViewModel).GetProperty("ActiveCaptureMode");
                if (modeProp is not null)
                {
                    var shotVal = Enum.Parse(modeProp.PropertyType, "Screenshot");
                    var recVal = Enum.Parse(modeProp.PropertyType, "Record");
                    modeProp.SetValue(captureVm, shotVal);
                    SnapTab("tab-capture-screenshot.png", captureTab);
                    modeProp.SetValue(captureVm, recVal);
                    SnapTab("tab-capture-record.png", captureTab);
                }
            }

            // 4. Popups
            SnapNotch("popup-drop-to-send.png", NotchVisualState.DropToSend);

            popupVm.IsVisible = true;
            popupVm.IsTextOnly = false;
            popupVm.IsAwaitingDecision = true;
            popupVm.IsTransferring = false;
            popupVm.IsCompleted = false;
            popupVm.SummaryTitle = "Architecture-Notes.pdf";
            popupVm.SummarySubtitle = "iPhone 16 Pro · 4.2 MB";
            SnapNotch("popup-incoming-file.png", NotchVisualState.IncomingApproval);

            popupVm.IsTextOnly = true;
            popupVm.SummaryTitle = "iPhone 16 Pro gửi văn bản";
            popupVm.SummarySubtitle = "LocalSend v2 (LAN)";
            popupVm.TextPreview = "Mình vừa cập nhật thiết kế Figma cho FloatingIsland — xem giúp mình tỷ lệ bo góc 12 và khoảng cách 16 nhé.";
            SnapNotch("popup-incoming-text.png", NotchVisualState.IncomingApproval);
            popupVm.IsVisible = false;

            captureVm.HasCaptureResult = true;
            captureVm.CaptureResultTitle = "Đã lưu bản quay màn hình";
            captureVm.CaptureResultSubtitle = "01:24 · 18.4 MB · MP4";
            SnapNotch("popup-capture-result.png", NotchVisualState.CaptureResult);
            captureVm.HasCaptureResult = false;

            notchWindow.Close();

            // 5. SettingsWindow (all 8 sections + scrolled bottoms)
            var settingsVm = new SettingsViewModel(settings, settingsStore, localSendServer, discoveryService, peerRegistry, clipboardStore, secretStore: secretStore);
            var settingsWindow = new SettingsWindow(settingsVm)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                Top = -10000
            };
            settingsWindow.Show();
            FlushDispatcher();

            var settingsScroll = FindDescendant<ScrollViewer>(settingsWindow);
            foreach (SettingsSection section in Enum.GetValues<SettingsSection>())
            {
                settingsVm.ActiveSection = section;
                settingsScroll?.ScrollToTop();
                FlushDispatcher();
                var slug = section.ToString().ToLowerInvariant();
                SaveVisualPng((FrameworkElement)settingsWindow.Content, Path.Combine(outputDir, $"settings-{slug}.png"), settingsWindow.ActualWidth, settingsWindow.ActualHeight, Color.FromRgb(0x0C, 0x0C, 0x0F));

                if (settingsScroll is not null && settingsScroll.ScrollableHeight > 20)
                {
                    settingsScroll.ScrollToEnd();
                    FlushDispatcher();
                    SaveVisualPng((FrameworkElement)settingsWindow.Content, Path.Combine(outputDir, $"settings-{slug}-bottom.png"), settingsWindow.ActualWidth, settingsWindow.ActualHeight, Color.FromRgb(0x0C, 0x0C, 0x0F));
                    settingsScroll.ScrollToTop();
                }
            }
            settingsWindow.Close();

            // 6. AnnotationWindow
            var annotationWindow = new AnnotationWindow(sampleShot, settings)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                Top = -10000
            };
            annotationWindow.Show();
            FlushDispatcher();
            SaveVisualPng((FrameworkElement)annotationWindow.Content, Path.Combine(outputDir, "window-annotation.png"), annotationWindow.ActualWidth, annotationWindow.ActualHeight, Color.FromRgb(0x0C, 0x0C, 0x0F));
            annotationWindow.Close();

            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(outputDir, "snapshot-error.txt"), ex.ToString());
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup races
            }
        }
    }

    private static void FlushDispatcher()
    {
        var frame = new DispatcherFrame();
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static void SaveVisualPng(FrameworkElement element, string path, double width, double height, Color background)
    {
        int pxW = Math.Max(1, (int)Math.Ceiling(width));
        int pxH = Math.Max(1, (int)Math.Ceiling(height));
        element.UpdateLayout();

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, pxW, pxH));
            var vb = new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
            dc.DrawRectangle(vb, null, new Rect(0, 0, pxW, pxH));
        }

        var rtb = new RenderTargetBitmap(pxW, pxH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    private static BitmapSource CreateSampleGradientBitmap(int w, int h, Color c1, Color c2)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            double ty = h > 1 ? (double)y / (h - 1) : 0;
            for (int x = 0; x < w; x++)
            {
                double tx = w > 1 ? (double)x / (w - 1) : 0;
                double t = (tx * 0.65 + ty * 0.35);
                int idx = (y * w + x) * 4;
                pixels[idx + 0] = (byte)(c1.B + (c2.B - c1.B) * t);
                pixels[idx + 1] = (byte)(c1.G + (c2.G - c1.G) * t);
                pixels[idx + 2] = (byte)(c1.R + (c2.R - c1.R) * t);
                pixels[idx + 3] = 255;
            }
        }
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                return match;
            var nested = FindDescendant<T>(child);
            if (nested is not null)
                return nested;
        }
        return null;
    }
}
