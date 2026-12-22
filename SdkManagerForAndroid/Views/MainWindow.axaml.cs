using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SdkManagerForAndroid.ViewModels;

namespace SdkManagerForAndroid.Views;

public partial class MainWindow : Window
{
    private readonly Dictionary<ScrollViewer, Vector> _minimizedOffsets = new();
    private MainWindowViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        // Minimizing collapses the layout and would otherwise reset every list to the top
        PropertyChanged += (s, e) =>
        {
            if (e.Property != WindowStateProperty) return;

            if (WindowState == WindowState.Minimized)
                SaveScrollOffsets();
            else
                Dispatcher.UIThread.Post(RestoreScrollOffsets, DispatcherPriority.Loaded);
        };

        Closed += (_, _) => _viewModel?.Close();

        DataContextChanged += (s, e) =>
        {
            if (_viewModel != null)
            {
                _viewModel.LogAppended -= OnLogAppended;
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            }

            _viewModel = DataContext as MainWindowViewModel;
            if (_viewModel != null)
            {
                App.ApplyPalette(_viewModel.SelectedPalette);
                _viewModel.LogAppended += OnLogAppended;
                _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            }
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.Escape)
        {
            _viewModel?.HandleEscape();
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            FocusActiveSearch();
            e.Handled = true;
        }
    }

    private void FocusActiveSearch()
    {
        var search = new[] { InstalledTabView.InstalledSearch, AvailableTabView.AvailableSearch, UpdatesTabView.UpdatesSearch }.FirstOrDefault(box => box.IsEffectivelyVisible);
        search?.Focus();
        search?.SelectAll();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.SelectedPalette) when _viewModel != null:
                App.ApplyPalette(_viewModel.SelectedPalette);
                break;

            case nameof(MainWindowViewModel.IsLicenseDialogVisible) when _viewModel?.IsLicenseDialogVisible == true:
                FocusAfterLayout(DeclineLicenseButton);
                break;

            // Enter must not confirm something destructive by accident
            case nameof(MainWindowViewModel.IsConfirmDialogVisible) when _viewModel?.IsConfirmDialogVisible == true:
                FocusAfterLayout(_viewModel.IsConfirmDangerous ? ConfirmCancelButton : ConfirmSafeButton);
                break;

            case nameof(MainWindowViewModel.IsLogsTabActive) when _viewModel?.IsLogsTabActive == true:
                Dispatcher.UIThread.Post(() => GetLogScrollViewer()?.ScrollToEnd(), DispatcherPriority.Loaded);
                break;
        }
    }

    private static void FocusAfterLayout(Button button)
    {
        Dispatcher.UIThread.Post(() => button.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
    }

    private ScrollViewer? GetLogScrollViewer() => LogsTabView.LogList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();

    // Follows the output, unless the user scrolled up to read something
    private void OnLogAppended()
    {
        var scrollViewer = GetLogScrollViewer();
        if (scrollViewer == null) return;

        var isAtEnd = scrollViewer.Offset.Y + scrollViewer.Viewport.Height >= scrollViewer.Extent.Height - 48;
        if (isAtEnd)
            Dispatcher.UIThread.Post(scrollViewer.ScrollToEnd, DispatcherPriority.Loaded);
    }

    private void SaveScrollOffsets()
    {
        _minimizedOffsets.Clear();
        foreach (var scrollViewer in this.GetVisualDescendants().OfType<ScrollViewer>())
            _minimizedOffsets[scrollViewer] = scrollViewer.Offset;
    }

    private void RestoreScrollOffsets()
    {
        foreach (var (scrollViewer, offset) in _minimizedOffsets)
            scrollViewer.Offset = offset;

        _minimizedOffsets.Clear();
    }
}
