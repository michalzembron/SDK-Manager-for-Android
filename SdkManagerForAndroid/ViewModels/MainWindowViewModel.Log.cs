using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

// Terminal log: tool output collected off the UI thread and shown in batches
public partial class MainWindowViewModel
{
    private readonly LogBuffer _log = new();
    private DispatcherTimer? _logFlushTimer;

    /// <summary>Raised after new lines reach the log, so the view can follow them.</summary>
    public event Action? LogAppended;

    [ObservableProperty]
    private ObservableCollection<LogLine> _logEntries = [];

    private void StartLogTimer()
    {
        _logFlushTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => FlushLogToUi());
        _logFlushTimer.Start();
    }

    /// <summary>Safe from any thread: the lines reach the UI on the next flush.</summary>
    private void AppendLog(string message) => _log.Append(message);

    private void FlushLogToUi()
    {
        var changes = _log.TakeChanges(LogEntries.Count);
        if (changes == null) return;

        if (changes.ProgressStatus != null)
            LoadingStatus = changes.ProgressStatus;
        if (changes.ProgressPercent != null)
            ProgressPercent = changes.ProgressPercent;

        if (changes.Rebuild)
        {
            LogEntries = new ObservableCollection<LogLine>(changes.Lines.Select(LogLine.From));
        }
        else if (changes.Lines.Count > 0)
        {
            // Progress lines replace the last row, everything else is appended
            var shown = LogEntries.Count - changes.Start;
            if (shown > 0 && LogEntries[^1].Text != changes.Lines[0])
                LogEntries[^1] = LogLine.From(changes.Lines[0]);

            for (var i = shown; i < changes.Lines.Count; i++)
                LogEntries.Add(LogLine.From(changes.Lines[i]));
        }

        LogAppended?.Invoke();
    }

    [RelayCommand]
    public void ClearLog()
    {
        _log.Clear();
        LogEntries = [];
    }

    [RelayCommand]
    public async Task CopyLogAsync()
    {
        try
        {
            await _desktop.SetClipboardTextAsync(_log.GetText());
            ShowToast("Log copied to clipboard");
        }
        catch (Exception ex)
        {
            ShowError($"Could not copy the log to the clipboard: {ex.Message}");
        }
    }
}
