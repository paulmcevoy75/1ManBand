using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OneManBand.Core;

namespace OneManBand.Mac;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType VideoFiles = new("Video files") { Patterns = ["*.mp4", "*.mov", "*.m4v", "*.avi", "*.mkv"], AppleUniformTypeIdentifiers = ["public.movie"] };
    private static readonly FilePickerFileType ProjectFiles = new("1ManBand project") { Patterns = ["*.json"], AppleUniformTypeIdentifiers = ["public.json"] };
    private static readonly FilePickerFileType Mp4Files = new("MP4 video") { Patterns = ["*.mp4"], AppleUniformTypeIdentifiers = ["public.mpeg-4"] };

    private readonly GuidePlayer _guide = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly AppSettings _settings = AppSettings.Load();
    private NewVersion? _newVersion;
    private PortAudioEngine? _engine;
    private RecordingSession? _recording;
    private Project? _project;
    private VideoChoice? _manualGuide;
    private bool _updating, _busy;

    private bool Recording => _recording?.IsRecording == true;
    private bool PhoneSound => AudioSourceBox.SelectedIndex == 1;

    public MainWindow()
    {
        InitializeComponent();
        _clock.Tick += (_, _) => ClockTick();
        Closing += (_, _) => { _clock.Stop(); _guide.Stop(); _recording?.Dispose(); _engine?.Dispose(); };
        LoadDevices();
        SetButtons();
        VersionItem.Header = $"Version {UpdateCheck.CurrentVersion}";
        UpdateSetting.IsChecked = _settings.CheckForUpdates;
        Opened += (_, _) => CheckForUpdates();
    }

    // ---- Audio devices

    private void LoadDevices()
    {
        try
        {
            // Starting the audio system afresh is what makes it notice newly plugged-in devices.
            string? oldInput = (InputBox.SelectedItem as AudioDevice)?.Name, oldOutput = (OutputBox.SelectedItem as AudioDevice)?.Name;
            _recording = null;
            _engine?.Dispose();
            _engine = new PortAudioEngine();
            var (devices, defaultInput, defaultOutput) = _engine.ListDevices();
            var inputs = devices.Where(d => d.Inputs > 0).ToArray();
            var outputs = devices.Where(d => d.Outputs >= 2).ToArray();
            _updating = true;
            InputBox.ItemsSource = inputs;
            OutputBox.ItemsSource = outputs;
            InputBox.SelectedItem = inputs.FirstOrDefault(d => d.Name == oldInput) ?? inputs.FirstOrDefault(d => d.Index == defaultInput) ?? inputs.FirstOrDefault();
            OutputBox.SelectedItem = outputs.FirstOrDefault(d => d.Name == oldOutput) ?? outputs.FirstOrDefault(d => d.Index == defaultOutput) ?? outputs.FirstOrDefault();
            _updating = false;
            RefreshChannels();
            if (_project != null) NewSession();
            FooterText.Text = $"Found {inputs.Length} input and {outputs.Length} output device(s).";
        }
        catch (Exception ex)
        {
            _updating = false;
            FooterText.Text = $"Could not read the audio devices: {ex.Message}";
        }
    }

    private void RefreshChannels()
    {
        _updating = true;
        int inputs = (InputBox.SelectedItem as AudioDevice)?.Inputs ?? 0, outputs = (OutputBox.SelectedItem as AudioDevice)?.Outputs ?? 0;
        InputChannelsBox.ItemsSource = Enumerable.Range(1, inputs).ToArray();
        OutputChannelsBox.ItemsSource = Enumerable.Range(2, Math.Max(0, outputs - 1)).ToArray();
        if (inputs > 0) InputChannelsBox.SelectedItem = Math.Clamp(_project?.RecordChannels ?? 2, 1, inputs);
        if (outputs > 1) OutputChannelsBox.SelectedItem = Math.Clamp(_project?.OutputChannels ?? 2, 2, outputs);
        _updating = false;
        SetButtons();
    }

    private void Device_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updating) RefreshChannels();
    }

    private void Channels_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || _project == null) return;
        if (InputChannelsBox.SelectedItem is int inputs) _project.RecordChannels = inputs;
        if (OutputChannelsBox.SelectedItem is int outputs) _project.OutputChannels = outputs;
    }

    private void RefreshDevices_Click(object? sender, RoutedEventArgs e) => LoadDevices();

    // ---- Projects and takes

    private async void NewProject_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose or make an empty folder for the new project" });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
        try
        {
            if (File.Exists(Path.Combine(folder, "project.json")))
                throw new InvalidOperationException("That folder already contains a project. Use Open project instead.");
            SetProject(Project.Create(folder, new DirectoryInfo(folder).Name));
            _project!.Save();
        }
        catch (Exception ex) { await ShowErrorAsync("Could not create the project", ex.Message); }
    }

    private async void OpenProject_Click(object? sender, RoutedEventArgs e)
    {
        if (await PickFileAsync("Open a 1ManBand project", ProjectFiles) is not { } path) return;
        try { SetProject(Project.Load(path)); }
        catch (Exception ex) { await ShowErrorAsync("Could not open the project", ex.Message); }
    }

    private void SetProject(Project project)
    {
        if (project.Takes.Count == 0) project.Takes.Add(new Take { Index = 1, Label = "Take 1 · Main part" });
        _project = project;
        _manualGuide = null;
        NewSession();
        _updating = true;
        LengthBox.Value = (decimal)project.DurationSec;
        TempoBox.Value = (decimal)project.Bpm;
        _updating = false;
        ProjectNameText.Text = project.Name;
        RefreshChannels();
        RefreshTakes();
        RefreshGuideChoices();
        StatusText.Text = "Project ready. Choose what to record from, then press Record take.";
    }

    private void NewSession()
    {
        if (_engine == null) { _recording = null; return; }
        _recording = new RecordingSession(_project!, _engine);
        _recording.Log += Log;
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (SaveProject()) StatusText.Text = "Project saved.";
    }

    private bool SaveProject()
    {
        try { _project?.Save(); return true; }
        catch (Exception ex) { _ = ShowErrorAsync("Could not save the project", ex.Message); return false; }
    }

    private void AddTake_Click(object? sender, RoutedEventArgs e)
    {
        if (_project == null) return;
        int number = _project.Takes.Count + 1;
        var take = new Take { Index = number, Label = $"Take {number} · New part" };
        _project.Takes.Add(take);
        SaveProject();
        RefreshTakes(take);
    }

    private void RefreshTakes(Take? select = null)
    {
        TakesList.ItemsSource = _project?.Takes.ToArray();
        TakesList.SelectedItem = select ?? _project?.Takes.FirstOrDefault();
        SetButtons();
    }

    private void TakesList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (TakesList.SelectedItem is Take take)
        {
            _updating = true;
            AudioSourceBox.SelectedIndex = take.UsePhoneAudio ? 1 : 0;
            _updating = false;
        }
        SetButtons();
    }

    private void AudioSourceBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsInitialized || _updating || TakesList.SelectedItem is not Take take) return;
        take.UsePhoneAudio = PhoneSound;
        StatusText.Text = !PhoneSound ? "This take will use the sound recorded here."
            : take.PhoneAudioPath == null ? "Film the take on your phone, then attach the video to use its sound."
            : "This take will use the sound from its phone video.";
        SetButtons();
    }

    private void Song_ValueChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_updating || _project == null) return;
        if (LengthBox.Value is { } length) _project.DurationSec = (double)length;
        if (TempoBox.Value is { } tempo) _project.Bpm = (double)tempo;
    }

    // ---- Recording

    private async void Record_Click(object? sender, RoutedEventArgs e)
    {
        if (_project == null || _recording == null || _engine == null || TakesList.SelectedItem is not Take take) return;
        if (take.HasAudio)
        {
            await ShowErrorAsync("Take already recorded", "This take already has a recording. Add a new take before recording again.");
            return;
        }
        if (InputChannelsBox.SelectedItem is int inputs) _project.RecordChannels = inputs;
        if (OutputChannelsBox.SelectedItem is int outputs) _project.OutputChannels = outputs;
        _engine.InputDevice = InputBox.SelectedItem as AudioDevice;
        _engine.OutputDevice = OutputBox.SelectedItem as AudioDevice;
        var guide = GuideVideoBox.SelectedItem as VideoChoice;
        SetBusy(true);
        StatusText.Text = "Getting ready…";
        try
        {
            bool metronome = MetronomeBox.IsChecked == true;
            // Mixing the earlier takes can take a moment, so keep the window responsive.
            await Task.Run(() => _recording.Start("", take, metronome));
            if (guide != null)
                _guide.Play(guide.Path, VideoStart(guide.Path), () => _engine.TimelineSeconds, frame => Dispatcher.UIThread.Post(() => ShowGuideFrame(frame)));
            HideTip();
            StatusText.Text = $"Recording {take.Label}. Press Stop when you have finished.";
            FooterText.Text = $"Sound delay being corrected: {_engine.RoundTripMs:0} ms";
            ClockPanel.IsVisible = true;
            _clock.Start();
        }
        catch (Exception ex) { await ShowErrorAsync("Could not start recording", ex.Message); }
        finally { SetBusy(false); }
    }

    private void ClockTick()
    {
        if (_engine == null || _project == null || !Recording) return;
        double t = _engine.TimelineSeconds;
        ClockText.Text = t < 0 ? $"Starts in {Math.Ceiling(-t):0}" : $"{(int)t / 60}:{(int)t % 60:00}";
        if (_engine.Error != null || t >= _project.DurationSec) StopRecording();
    }

    private void Stop_Click(object? sender, RoutedEventArgs e) => StopRecording();

    private void StopRecording()
    {
        if (!Recording) return;
        _clock.Stop();
        ClockPanel.IsVisible = false;
        _guide.Stop();
        try
        {
            var take = _recording!.Stop();
            TipReminder.CountUse(_settings, DateTime.Now);
            RefreshTakes(take);
            RefreshGuideChoices();
            StatusText.Text = "Take saved. Attach its phone video when you have it, then add the next take.";
            if (_engine?.Error is { } error) _ = ShowErrorAsync("Recording stopped early", error.Message);
        }
        catch (Exception ex) { _ = ShowErrorAsync("Could not finish recording", ex.Message); }
        SetButtons();
        ShowUpdateNote();
    }

    // ---- Videos

    private async void ChooseGuideVideo_Click(object? sender, RoutedEventArgs e)
    {
        if (await PickFileAsync("Choose the video to play as your guide", VideoFiles) is not { } path) return;
        _manualGuide = new VideoChoice(Path.GetFileName(path), path);
        RefreshGuideChoices(path);
    }

    private async void AttachTakeVideo_Click(object? sender, RoutedEventArgs e)
    {
        if (_project is not { } project || TakesList.SelectedItem is not Take take) return;
        if (await PickFileAsync($"Choose the phone video for {take.Label}", VideoFiles) is not { } path) return;
        bool phoneSound = PhoneSound;
        SetBusy(true);
        StatusText.Text = phoneSound ? "Reading the sound from the phone video…" : "Attaching video…";
        try
        {
            string result = await Task.Run(() => AttachVideo(project, take, path, phoneSound, Log));
            RefreshTakes(take);
            RefreshGuideChoices();
            StatusText.Text = result;
        }
        catch (Exception ex) { await ShowErrorAsync("Could not attach the video", Explain(ex)); }
        finally { SetBusy(false); }
    }

    private static string AttachVideo(Project project, Take take, string path, bool phoneSound, Action<string> log)
    {
        SyncResult? tone = null;
        string audioPath = Path.Combine(project.AudioFolder, $"take{take.Index:00}_phone.wav");
        if (phoneSound) tone = PhoneAudio.ExtractAligned(project, path, audioPath, log);
        take.VideoPath = path;
        take.UsePhoneAudio = phoneSound;
        // Anything known about a previously attached video no longer applies.
        take.ToneInVideoSec = take.ToneConfidence = take.VideoStartInTimelineSec = null;
        if (tone is { } t)
        {
            take.PhoneAudioPath = audioPath;
            take.VideoStartInTimelineSec = 0;
            if (t.Found)
            {
                take.ToneInVideoSec = t.ToneTimeSec;
                take.ToneConfidence = t.Confidence;
                take.VideoStartInTimelineSec = PhoneAudio.TimelineStart(project, t.ToneTimeSec);
            }
        }
        project.Save();
        return tone == null ? $"Video attached to {take.Label}. Press Sync takes to line it up."
            : tone.Value.Found ? $"Video attached and lined up using the sync beep. {take.Label} now uses its sound."
            : $"Video attached, but no sync beep was found, so it is placed at the start of the song. {take.Label} now uses its sound.";
    }

    private void RefreshGuideChoices(string? prefer = null)
    {
        if (_project == null) return;
        var choices = _project.Takes.Where(t => t.HasVideo).Select(t => new VideoChoice(t.Label, t.VideoPath!)).ToList();
        if (_manualGuide != null && choices.All(c => c.Path != _manualGuide.Path)) choices.Add(_manualGuide);
        prefer ??= (GuideVideoBox.SelectedItem as VideoChoice)?.Path;
        GuideVideoBox.ItemsSource = choices;
        GuideVideoBox.SelectedItem = choices.FirstOrDefault(c => c.Path == prefer) ?? choices.FirstOrDefault();
        if (choices.Count == 0) _ = LoadGuideAsync(null);
    }

    private void GuideVideoBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (GuideVideoBox.SelectedItem is VideoChoice choice) _ = LoadGuideAsync(choice);
    }

    private double VideoStart(string path) => _project?.Takes.FirstOrDefault(t => t.VideoPath == path)?.VideoStartInTimelineSec ?? 0;

    private async Task LoadGuideAsync(VideoChoice? choice)
    {
        GuideImage.Source = null;
        GuideLabel.Text = choice == null ? "Guide video" : $"Guide · {choice.Label}";
        PreviewPlaceholder.IsVisible = choice == null;
        if (choice == null) return;
        try
        {
            var frame = await GuidePlayer.FirstFrameAsync(choice.Path, Math.Max(0, -VideoStart(choice.Path)));
            if (Recording || !Equals(GuideVideoBox.SelectedItem, choice)) return;
            if (frame == null) throw new InvalidOperationException("This video could not be shown. You can still attach and sync it.");
            ShowGuideFrame(frame);
        }
        catch (Exception ex)
        {
            PreviewPlaceholder.Text = Explain(ex);
            PreviewPlaceholder.IsVisible = true;
        }
    }

    private void ShowGuideFrame(Bitmap frame)
    {
        (GuideImage.Source as IDisposable)?.Dispose();
        GuideImage.Source = frame;
        PreviewPlaceholder.IsVisible = false;
    }

    // ---- Sync and export

    private async void Sync_Click(object? sender, RoutedEventArgs e)
    {
        if (_project is not { } project) return;
        if (!project.Takes.Any(t => t.HasVideo))
        {
            await ShowErrorAsync("No videos attached", "Attach at least one phone video to a take before syncing.");
            return;
        }
        SetBusy(true);
        StatusText.Text = "Syncing…";
        try
        {
            await Task.Run(() => ProjectSync.Run(project, Log));
            var missing = project.Takes.Where(t => t.HasVideo && t.VideoStartInTimelineSec == null).Select(t => t.Label).ToArray();
            StatusText.Text = missing.Length == 0 ? "Sync complete. The project has been saved."
                : $"Sync finished, but no beep was found in: {string.Join(", ", missing)}. Those videos will be left out of the export.";
        }
        catch (Exception ex) { await ShowErrorAsync("Sync failed", Explain(ex)); }
        finally { SetBusy(false); }
    }

    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        if (_project is not { } project) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save split-screen video", SuggestedFileName = project.Export.OutputFileName, DefaultExtension = "mp4", FileTypeChoices = [Mp4Files] });
        if (file?.TryGetLocalPath() is not { } path) return;
        SetBusy(true);
        StatusText.Text = "Exporting…";
        try
        {
            int result = await Task.Run(() => Exporter.Export(project, path, Log));
            if (result != 0) throw new InvalidOperationException($"FFmpeg stopped with error code {result}.");
            StatusText.Text = $"Export finished: {path}";
            TipReminder.CountUse(_settings, DateTime.Now);
            ShowTipIfDue();
        }
        catch (Exception ex) { await ShowErrorAsync("Export failed", Explain(ex)); }
        finally { SetBusy(false); }
    }

    // ---- Update note and tip card. Both sit in a corner of the guide video, never together and never while recording.

    private async void CheckForUpdates()
    {
        _newVersion = await Task.Run(() => UpdateCheck.RunAsync(_settings, DateTime.Now));
        ShowUpdateNote();
    }

    private void ShowUpdateNote()
    {
        bool show = _newVersion != null && _settings.CheckForUpdates && !Recording && !TipCard.IsVisible;
        if (show) UpdateText.Text = $"Version {_newVersion!.Version} is available";
        UpdateCard.IsVisible = show;
    }

    private void ShowTipIfDue()
    {
        if (Recording || !TipReminder.ShouldShow(_settings, DateTime.Now)) return;
        TipText.Text = TipReminder.Text;
        TipCard.IsVisible = true;
        ShowUpdateNote();
    }

    private void HideTip()
    {
        TipCard.IsVisible = false;
        ShowUpdateNote();
    }

    private void UpdateDownload_Click(object? sender, RoutedEventArgs e) => OpenPage(_newVersion!.Url);

    private void UpdateClose_Click(object? sender, RoutedEventArgs e)
    {
        _newVersion = null; // back the next time the app is opened
        ShowUpdateNote();
    }

    private void Tip_Click(object? sender, RoutedEventArgs e)
    {
        TipReminder.NeverAgain(_settings);
        HideTip();
        OpenPage(TipReminder.Link(int.TryParse((sender as Button)?.Tag as string, out int dollars) ? dollars : null));
    }

    private void TipLater_Click(object? sender, RoutedEventArgs e) { TipReminder.MaybeLater(_settings, DateTime.Now); HideTip(); }
    private void TipNever_Click(object? sender, RoutedEventArgs e) { TipReminder.NeverAgain(_settings); HideTip(); }
    private void Support_Click(object? sender, RoutedEventArgs e) => OpenPage(TipReminder.Link());
    private void ProjectPage_Click(object? sender, RoutedEventArgs e) => OpenPage("https://github.com/paulmcevoy75/1ManBand");

    private void UpdateSetting_Click(object? sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdates = UpdateSetting.IsChecked;
        _settings.Save();
        if (_settings.CheckForUpdates) CheckForUpdates(); else ShowUpdateNote();
    }

    private void OpenPage(string url)
    {
        try { UpdateCheck.OpenInBrowser(url); }
        catch (Exception ex) { FooterText.Text = $"Could not open the web browser: {ex.Message}"; }
    }

    // ---- Helpers

    private async Task<string?> PickFileAsync(string title, FilePickerFileType type) =>
        (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [type] })).FirstOrDefault()?.TryGetLocalPath();

    private void Log(string message) => Dispatcher.UIThread.Post(() => FooterText.Text = message);

    private static string Explain(Exception ex) => ex is System.ComponentModel.Win32Exception
        ? "FFmpeg was not found. Install it (on a Mac with Homebrew: brew install ffmpeg), then open 1ManBand again." : ex.Message;

    private void SetBusy(bool busy) { _busy = busy; SetButtons(); }

    private void SetButtons()
    {
        bool idle = !_busy && !Recording, ready = idle && _project != null, take = TakesList.SelectedItem is Take;
        RecordButton.IsEnabled = ready && take && InputBox.SelectedItem != null && OutputBox.SelectedItem != null;
        StopButton.IsEnabled = Recording && !_busy;
        NewProjectButton.IsEnabled = OpenProjectButton.IsEnabled = RefreshButton.IsEnabled = idle;
        InputBox.IsEnabled = OutputBox.IsEnabled = InputChannelsBox.IsEnabled = OutputChannelsBox.IsEnabled = idle;
        SaveButton.IsEnabled = AddTakeButton.IsEnabled = TakesList.IsEnabled = LengthBox.IsEnabled = TempoBox.IsEnabled = ready;
        GuideVideoBox.IsEnabled = GuideBrowseButton.IsEnabled = SyncButton.IsEnabled = ExportButton.IsEnabled = MetronomeBox.IsEnabled = ready;
        AttachVideoButton.IsEnabled = AudioSourceBox.IsEnabled = ready && take;
        AttachVideoButton.Content = PhoneSound ? "Attach video and use its sound…" : "Attach video to selected take…";
    }

    private async Task ShowErrorAsync(string title, string message)
    {
        StatusText.Text = title;
        FooterText.Text = message;
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        var dialog = new Window
        {
            Title = title, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, ok } }
        };
        ok.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
    }

    // Opens a project, waits for the guide picture and saves a picture of the window.
    public async Task<int> SmokeTestAsync(string projectPath, string picturePath)
    {
        try
        {
            if (_engine == null) throw new InvalidOperationException(FooterText.Text);
            Console.WriteLine(FooterText.Text);
            SetProject(Project.Load(projectPath));
            for (int i = 0; i < 100 && GuideImage.Source == null; i++) await Task.Delay(100);
            if (GuideImage.Source == null) throw new InvalidOperationException("The guide video did not appear: " + PreviewPlaceholder.Text);
            ShowTipIfDue();
            await Task.Delay(300);
            using var picture = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
            picture.Render(this);
            picture.Save(picturePath);
            int shown = 0;
            var song = System.Diagnostics.Stopwatch.StartNew();
            var guide = (VideoChoice)GuideVideoBox.SelectedItem!;
            _guide.Play(guide.Path, VideoStart(guide.Path), () => song.Elapsed.TotalSeconds - 1, frame => Dispatcher.UIThread.Post(() => { shown++; ShowGuideFrame(frame); }));
            await Task.Delay(900);
            int early = shown;
            await Task.Delay(1600);
            _guide.Stop();
            Console.WriteLine($"Guide video: {early} frames before the song started, {shown} in its first 1.5 seconds.");
            if (early > 0 || shown < 20) throw new InvalidOperationException("The guide video did not follow the song.");
            Console.WriteLine("Smoke test passed.");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("Smoke test failed: " + ex); return 1; }
    }

    private sealed record VideoChoice(string Label, string Path)
    {
        public override string ToString() => Label;
    }
}
