using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using OneManBand.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OneManBand.App;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<VideoChoice> _videoChoices = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private NewVersion? _newVersion;
    private Project? _project;
    private RecordingSession? _recording;
    private VideoChoice? _manualGuide;
    private bool _updatingDevices;
    private bool _busy;
    private bool Recording => _recording?.IsRecording == true;

    public MainWindow()
    {
        InitializeComponent();
        GuideVideoBox.ItemsSource = _videoChoices;
        GuideVideoBox.DisplayMemberPath = nameof(VideoChoice.Label);
        AudioSourceBox.SelectedIndex = 0;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            DriverBox.ItemsSource = new[] { "Select an audio interface…" }.Concat(DuplexAudioEngine.GetDrivers()).ToArray();
            DriverBox.SelectedIndex = 0;
            DeviceStatusText.Text = "Choose an audio interface, or select phone audio";
        }
        catch (Exception ex)
        {
            DeviceStatusText.Text = "Could not read ASIO devices";
            FooterText.Text = ex.Message;
        }
        SetButtons();
        VersionItem.Header = $"Version {UpdateCheck.CurrentVersion}";
        UpdateSetting.IsChecked = _settings.CheckForUpdates;
        CheckForUpdates();
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Choose where to save the new project",
            FileName = "project.json",
            DefaultExt = ".json",
            Filter = "1ManBand project (project.json)|project.json",
            OverwritePrompt = false,
            CheckPathExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        string folder = Path.GetDirectoryName(dialog.FileName)!;
        if (File.Exists(Path.Combine(folder, "project.json")))
        {
            MessageBox.Show("That folder already contains a project. Use Open Project instead.", "Project already exists", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var project = Project.Create(folder, new DirectoryInfo(folder).Name);
        project.Takes.Add(new Take { Index = 1, Label = "Take 1 · Main part" });
        project.Save();
        SetProject(project);
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a 1ManBand project",
            FileName = "project.json",
            Filter = "1ManBand project (project.json)|project.json|JSON files (*.json)|*.json"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var project = Project.Load(dialog.FileName);
            if (project.Takes.Count == 0) project.Takes.Add(new Take { Index = 1, Label = "Take 1 · Main part" });
            SetProject(project);
        }
        catch (Exception ex) { ShowError("Could not open project", ex); }
    }

    private void SetProject(Project project)
    {
        if (_recording?.IsRecording == true) _recording.Stop();
        _recording?.Dispose();
        _project = project;
        _recording = new RecordingSession(project);
        _recording.Log += message => Dispatcher.BeginInvoke(() => FooterText.Text = message);
        ProjectNameText.Text = project.Name;
        ShowSongSettings();
        RefreshTakes();
        RefreshGuideChoices();
        StatusText.Text = "Project ready. Choose an audio interface to record.";
        SetButtons();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_project == null) return;
        try { _project.Save(); StatusText.Text = "Project saved."; }
        catch (Exception ex) { ShowError("Could not save project", ex); }
    }

    private void AddTake_Click(object sender, RoutedEventArgs e)
    {
        if (_project == null) return;
        int number = _project.Takes.Count + 1;
        var take = new Take { Index = number, Label = $"Take {number} · New part" };
        _project.Takes.Add(take);
        _project.Save();
        RefreshTakes(take);
        SetButtons();
    }

    private void RefreshTakes(Take? select = null)
    {
        TakesList.ItemsSource = null;
        TakesList.ItemsSource = _project?.Takes;
        if (select != null) TakesList.SelectedItem = select;
        else if (_project?.Takes.Count > 0) TakesList.SelectedIndex = 0;
        DurationText.Text = _project == null ? "No project open" : $"{_project.Takes.Count} take(s) · {_project.DurationSec:0} sec";
        SetButtons();
    }

    private void TakesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TakesList.SelectedItem is Take take)
            AudioSourceBox.SelectedIndex = take.UsePhoneAudio ? 1 : 0;
        SetButtons();
    }

    private void AudioSourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TakesList.SelectedItem is Take take && AudioSourceBox.SelectedItem is ComboBoxItem item)
        {
            take.UsePhoneAudio = Equals(item.Tag, "phone");
            if (take.UsePhoneAudio && string.IsNullOrWhiteSpace(take.PhoneAudioPath))
                StatusText.Text = "Record video on your phone, then attach it to this take to use its audio.";
            else if (take.UsePhoneAudio)
                StatusText.Text = "This take will use audio extracted from its phone video.";
            SetButtons();
        }
    }

    private void DriverBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingDevices || DriverBox.SelectedItem is not string driver || driver.StartsWith("Select an audio interface", StringComparison.Ordinal)) return;
        try
        {
            var counts = DuplexAudioEngine.GetDriverChannelCounts(driver);
            _updatingDevices = true;
            InputChannelsBox.ItemsSource = Enumerable.Range(1, Math.Max(1, counts.Inputs)).ToArray();
            OutputChannelsBox.ItemsSource = Enumerable.Range(2, Math.Max(1, counts.Outputs - 1)).ToArray();
            if (_project != null)
            {
                InputChannelsBox.SelectedItem = Math.Clamp(_project.RecordChannels, 1, Math.Max(1, counts.Inputs));
                int maxOutputs = Math.Max(2, counts.Outputs);
                OutputChannelsBox.SelectedItem = Math.Clamp(_project.OutputChannels, 2, maxOutputs);
            }
            else
            {
                InputChannelsBox.SelectedIndex = 0;
                OutputChannelsBox.SelectedIndex = Math.Min(2, OutputChannelsBox.Items.Count - 1);
            }
            _updatingDevices = false;
            DeviceStatusText.Text = $"{counts.Inputs} input · {counts.Outputs} output channel(s)";
            if (counts.Outputs <= 2)
                FooterText.Text = "Two-output interface: the sync beep will also be heard in the monitor mix.";
            else
                FooterText.Text = "Extra outputs are available for a separate sync-tone route.";
        }
        catch (Exception ex)
        {
            _updatingDevices = false;
            DeviceStatusText.Text = "Could not open selected interface";
            FooterText.Text = ex.Message;
            InputChannelsBox.ItemsSource = new[] { 1, 2 };
            OutputChannelsBox.ItemsSource = new[] { 2 };
            InputChannelsBox.SelectedIndex = 1;
            OutputChannelsBox.SelectedIndex = 0;
        }
        SetButtons();
    }

    private void ChannelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingDevices || _project == null) return;
        if (InputChannelsBox.SelectedItem is int inputs) _project.RecordChannels = inputs;
        if (OutputChannelsBox.SelectedItem is int outputs) _project.OutputChannels = outputs;
    }

    private void ShowSongSettings()
    {
        LengthBox.Text = _project?.DurationSec.ToString("0.##") ?? "";
        TempoBox.Text = _project?.Bpm.ToString("0.##") ?? "";
    }

    private void Song_LostFocus(object sender, RoutedEventArgs e) => ApplySongSettings();

    // Keeps the old value if what was typed isn't a sensible number.
    private void ApplySongSettings()
    {
        if (_project == null) return;
        if (double.TryParse(LengthBox.Text, out double length) && length is >= 5 and <= 1200) _project.DurationSec = length;
        if (double.TryParse(TempoBox.Text, out double tempo) && tempo is >= 30 and <= 300) _project.Bpm = tempo;
        ShowSongSettings();
        DurationText.Text = $"{_project.Takes.Count} take(s) · {_project.DurationSec:0} sec";
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_project == null || _recording == null) return;
        bool phoneMode = AudioSourceBox.SelectedItem is ComboBoxItem source && Equals(source.Tag, "phone");
        if (DriverBox.SelectedItem is not string driver || driver.StartsWith("Select an audio interface", StringComparison.Ordinal))
        {
            if (phoneMode)
                MessageBox.Show("To overdub with phone audio, the app still needs an audio interface to play the backing tracks and the sync beep. For a first take with nothing to play along to, just record on your phone and choose Attach video to selected take.", "Phone audio", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show("Choose an audio interface first.", "Audio interface required", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (TakesList.SelectedItem is not Take take)
        {
            MessageBox.Show("Choose or add a take first.", "Take required", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (take.HasAudio)
        {
            MessageBox.Show("This take already has a recording. Add a new take before recording again.", "Take already recorded", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (InputChannelsBox.SelectedItem is int inputs) _project.RecordChannels = inputs;
        if (OutputChannelsBox.SelectedItem is int outputs) _project.OutputChannels = outputs;
        take.Index = _project.Takes.IndexOf(take) + 1;
        try
        {
            ApplySongSettings();
            _recording.Start(driver, take, MetronomeBox.IsChecked == true);
            HideTip();
            _ = PlayGuideAfterPreRollAsync();
            StatusText.Text = $"Recording {take.Label}.";
            FooterText.Text = "Recording in progress — press Stop when finished.";
        }
        catch (Exception ex) { ShowError("Could not start recording", ex); }
        SetButtons();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_recording?.IsRecording != true) return;
        try
        {
            _recording.Stop();
            TipReminder.CountUse(_settings, DateTime.Now);
            GuidePlayer.Pause();
            _project?.Save();
            RefreshTakes(TakesList.SelectedItem as Take);
            RefreshGuideChoices();
            StatusText.Text = "Take saved. Attach its phone video when available, then add the next take.";
        }
        catch (Exception ex) { ShowError("Could not finish recording", ex); }
        SetButtons();
        ShowUpdateNote();
    }

    private void ChooseGuideVideo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose the video to play as your guide", Filter = "Video files|*.mp4;*.mov;*.m4v;*.avi;*.mkv|All files|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        _manualGuide = new VideoChoice(Path.GetFileName(dialog.FileName), dialog.FileName);
        RefreshGuideChoices(_manualGuide.Path);
        LoadGuide(_manualGuide?.Path);
    }

    private async void AttachTakeVideo_Click(object sender, RoutedEventArgs e)
    {
        if (_project == null || TakesList.SelectedItem is not Take take)
        {
            MessageBox.Show("Select the take that belongs with this video first.", "Select a take", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new OpenFileDialog { Title = $"Choose the phone video for {take.Label}", Filter = "Video files|*.mp4;*.mov;*.m4v;*.avi;*.mkv|All files|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        take.VideoPath = dialog.FileName;
        bool usePhoneAudio = AudioSourceBox.SelectedItem is ComboBoxItem source && Equals(source.Tag, "phone");
        take.UsePhoneAudio = usePhoneAudio;
        SetBusy(true);
        try
        {
            if (usePhoneAudio)
            {
                StatusText.Text = "Extracting audio from the phone video…";
                string audioPath = Path.Combine(_project.AudioFolder, $"take{take.Index:00}_phone.wav");
                var project = _project;
                var tone = await Task.Run(() => PhoneAudio.ExtractAligned(project, dialog.FileName, audioPath, LogFromWorker));
                take.PhoneAudioPath = audioPath;
                if (tone.Found)
                {
                    take.ToneInVideoSec = tone.ToneTimeSec;
                    take.ToneConfidence = tone.Confidence;
                    take.VideoStartInTimelineSec = PhoneAudio.TimelineStart(project, tone.ToneTimeSec);
                }
                else
                {
                    // No beep (e.g. a first take recorded on the phone alone): the video and
                    // its sound both start at the top of the song.
                    take.ToneInVideoSec = null;
                    take.ToneConfidence = null;
                    take.VideoStartInTimelineSec = 0;
                }
            }
            _project.Save();
            RefreshTakes(take);
            RefreshGuideChoices();
            StatusText.Text = !usePhoneAudio
                ? $"Video attached to {take.Label}."
                : take.ToneInVideoSec.HasValue
                    ? $"Phone video attached and lined up using the sync beep. Its audio is now used for {take.Label}."
                    : $"Phone video attached, but no sync beep was found, so it is placed at the start of the song. Its audio is now used for {take.Label}.";
        }
        catch (Exception ex) { ShowError("Could not attach video", ex); }
        finally { SetBusy(false); }
    }

    private void RefreshGuideChoices(string? preferPath = null)
    {
        if (_project == null) return;
        var choices = _project.Takes.Where(t => t.HasVideo).OrderBy(t => t.Index)
            .Select(t => new VideoChoice($"Take {t.Index} · {t.Label}", t.VideoPath!)).ToList();
        if (_manualGuide != null && File.Exists(_manualGuide.Path) && choices.All(c => !SamePath(c.Path, _manualGuide.Path)))
            choices.Add(_manualGuide);
        _videoChoices.Clear();
        foreach (var choice in choices) _videoChoices.Add(choice);
        string? selected = preferPath ?? (GuideVideoBox.SelectedItem as VideoChoice)?.Path;
        selected ??= _project.Takes.Where(t => t.HasVideo).OrderBy(t => t.Index).FirstOrDefault()?.VideoPath;
        GuideVideoBox.SelectedItem = _videoChoices.FirstOrDefault(c => SamePath(c.Path, selected));
        if (GuideVideoBox.SelectedItem is VideoChoice video) LoadGuide(video.Path);
        else if (_videoChoices.Count == 0) LoadGuide(null);
    }

    private void GuideVideoBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GuideVideoBox.SelectedItem is VideoChoice choice) LoadGuide(choice.Path);
    }

    private void LoadGuide(string? path)
    {
        try
        {
            GuidePlayer.Stop();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                GuidePlayer.Source = null;
                PreviewPlaceholder.Visibility = Visibility.Visible;
                GuideLabel.Text = "Guide video";
                return;
            }
            GuidePlayer.Source = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            PreviewPlaceholder.Visibility = Visibility.Collapsed;
            GuideLabel.Text = $"Guide · {Path.GetFileName(path)}";
        }
        catch (Exception ex) { FooterText.Text = ex.Message; }
    }

    private async Task PlayGuideAfterPreRollAsync()
    {
        if (GuidePlayer.Source == null || _project == null) return;
        // The phone usually starts filming before the song does, so skip to where the song begins.
        string guidePath = GuidePlayer.Source.LocalPath;
        double videoStart = _project.Takes.FirstOrDefault(t => t.HasVideo && SamePath(t.VideoPath!, guidePath))?.VideoStartInTimelineSec ?? 0;
        GuidePlayer.Position = TimeSpan.FromSeconds(Math.Max(0, -videoStart));
        await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, _project.PreRollSec + Math.Max(0, videoStart))));
        if (_recording?.IsRecording == true) GuidePlayer.Play();
    }
    private void GuidePlayer_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (_recording?.IsRecording == true)
        {
            GuidePlayer.Position = TimeSpan.Zero;
            GuidePlayer.Play();
        }
    }

    private void GuidePlayer_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        FooterText.Text = $"Windows could not play this guide video: {e.ErrorException?.Message}";
        PreviewPlaceholder.Text = "This video format could not be previewed. You can still attach it and sync later.";
        PreviewPlaceholder.Visibility = Visibility.Visible;
    }

    private async void Sync_Click(object sender, RoutedEventArgs e)
    {
        if (_project == null) return;
        var project = _project;
        if (!project.Takes.Any(t => t.HasVideo))
        {
            MessageBox.Show("Attach at least one phone video to a take before syncing.", "No videos attached", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SetBusy(true);
        try
        {
            await Task.Run(() => ProjectSync.Run(project, LogFromWorker));
            RefreshTakes(TakesList.SelectedItem as Take);
            StatusText.Text = "Sync complete. The project has been saved.";
        }
        catch (Exception ex) { ShowError("Sync failed", ex); }
        finally { SetBusy(false); }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_project == null) return;
        var dialog = new SaveFileDialog { Title = "Save split-screen export", FileName = _project.Export.OutputFileName, DefaultExt = ".mp4", Filter = "MP4 video (*.mp4)|*.mp4" };
        if (dialog.ShowDialog(this) != true) return;
        var project = _project;
        SetBusy(true);
        try
        {
            int result = await Task.Run(() => Exporter.Export(project, dialog.FileName, LogFromWorker));
            if (result != 0) throw new InvalidOperationException($"FFmpeg returned error code {result}. Check that FFmpeg is installed and available on PATH.");
            StatusText.Text = "Export finished.";
            TipReminder.CountUse(_settings, DateTime.Now);
            ShowTipIfDue();
        }
        catch (Exception ex) { ShowError("Export failed", ex); }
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
        bool show = _newVersion != null && _settings.CheckForUpdates && !Recording && TipCard.Visibility != Visibility.Visible;
        if (show) UpdateText.Text = $"Version {_newVersion!.Version} is available";
        UpdateCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowTipIfDue()
    {
        if (Recording || !TipReminder.ShouldShow(_settings, DateTime.Now)) return;
        TipText.Text = TipReminder.Text;
        TipCard.Visibility = Visibility.Visible;
        ShowUpdateNote();
    }

    private void HideTip()
    {
        TipCard.Visibility = Visibility.Collapsed;
        ShowUpdateNote();
    }

    private void UpdateDownload_Click(object sender, RoutedEventArgs e) => OpenPage(_newVersion!.Url);

    private void UpdateClose_Click(object sender, RoutedEventArgs e)
    {
        _newVersion = null; // back the next time the app is opened
        ShowUpdateNote();
    }

    private void Tip_Click(object sender, RoutedEventArgs e)
    {
        TipReminder.NeverAgain(_settings);
        HideTip();
        OpenPage(TipReminder.Link(int.TryParse((sender as Button)?.Tag as string, out int dollars) ? dollars : null));
    }

    private void TipLater_Click(object sender, RoutedEventArgs e) { TipReminder.MaybeLater(_settings, DateTime.Now); HideTip(); }
    private void TipNever_Click(object sender, RoutedEventArgs e) { TipReminder.NeverAgain(_settings); HideTip(); }
    private void Support_Click(object sender, RoutedEventArgs e) => OpenPage(TipReminder.Link());
    private void ProjectPage_Click(object sender, RoutedEventArgs e) => OpenPage("https://github.com/paulmcevoy75/1ManBand");

    private void UpdateSetting_Click(object sender, RoutedEventArgs e)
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

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        HelpButton.ContextMenu.PlacementTarget = HelpButton;
        HelpButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        HelpButton.ContextMenu.IsOpen = true;
    }

    private void LogFromWorker(string message) => Dispatcher.BeginInvoke(() => FooterText.Text = message);

    private static bool SamePath(string a, string? b) => !string.IsNullOrWhiteSpace(b) && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private void SetButtons()
    {
        bool projectOpen = _project != null;
        bool recording = _recording?.IsRecording == true;
        bool phoneAudio = AudioSourceBox.SelectedItem is ComboBoxItem source && Equals(source.Tag, "phone");
        bool validDriver = DriverBox.SelectedItem is string driver && !driver.StartsWith("Select an audio interface", StringComparison.Ordinal);
        RecordButton.IsEnabled = projectOpen && !recording && validDriver && TakesList.SelectedItem is Take take && !take.HasAudio && !_busy;
        AttachVideoButton.Content = phoneAudio ? "Attach video and use its audio…" : "Attach video to selected take…";
        StopButton.IsEnabled = recording;
        NewProjectButton.IsEnabled = !recording && !_busy;
        OpenProjectButton.IsEnabled = !recording && !_busy;
        SaveButton.IsEnabled = projectOpen && !_busy;
        LengthBox.IsEnabled = TempoBox.IsEnabled = projectOpen && !recording && !_busy;
        AddTakeButton.IsEnabled = projectOpen && !recording && !_busy;
        GuideBrowseButton.IsEnabled = !recording && !_busy;
        AttachVideoButton.IsEnabled = projectOpen && !recording && !_busy;
        SyncButton.IsEnabled = projectOpen && !recording && !_busy;
        ExportButton.IsEnabled = projectOpen && !recording && !_busy;
        GuideVideoBox.IsEnabled = !recording && !_busy;
        TakesList.IsEnabled = projectOpen && !recording && !_busy;
        DriverBox.IsEnabled = !recording && !_busy;
        InputChannelsBox.IsEnabled = !recording && !_busy;
        OutputChannelsBox.IsEnabled = !recording && !_busy;
    }
    private void SetBusy(bool busy)
    {
        _busy = busy;
        SetButtons();
        GuideVideoBox.IsEnabled = !busy && _recording?.IsRecording != true;
    }

    private void ShowError(string title, Exception exception)
    {
        StatusText.Text = title;
        FooterText.Text = exception.Message;
        MessageBox.Show(exception.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_recording?.IsRecording == true) _recording.Stop();
        _recording?.Dispose();
    }

    private sealed record VideoChoice(string Label, string Path)
    {
        public override string ToString() => Label;
    }
}





