using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using Microsoft.Web.WebView2.Core;
using PluginSnatch.App.Models;
using PluginSnatch.App.Services;
using PluginSnatch.App.ViewModels;

namespace PluginSnatch.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _isWebViewReady;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;
        InitializeComponent();
        _viewModel.NavigateRequested += OnNavigateRequested;
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e) =>
        DwmWindowHelper.ApplyModernChrome(this);

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        var isMaximized = WindowState == WindowState.Maximized;
        WindowRoot.CornerRadius = isMaximized ? new CornerRadius(0) : new CornerRadius(12);
        WindowRoot.BorderThickness = isMaximized ? new Thickness(0) : new Thickness(1);
        MaximizeIcon.Kind = isMaximized ? PackIconKind.WindowRestore : PackIconKind.WindowMaximize;
        MaximizeButton.ToolTip = isMaximized ? "Restore" : "Maximize";
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) =>
        ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) =>
        Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel.SearchAllCommand.CanExecute(null))
        {
            _viewModel.SearchAllCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PluginSnatch",
                "WebView2");

            Directory.CreateDirectory(userDataFolder);

            var environmentOptions = new CoreWebView2EnvironmentOptions
            {
                Language = "en-US",
                AreBrowserExtensionsEnabled = true
            };
            var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder, environmentOptions);
            await Browser.EnsureCoreWebView2Async(environment);

            var core = Browser.CoreWebView2;
            core.NavigationStarting += Core_NavigationStarting;
            core.NavigationCompleted += Core_NavigationCompleted;
            core.SourceChanged += Core_SourceChanged;
            core.HistoryChanged += Core_HistoryChanged;

            await WebView2ExtensionHelper.InstallBundledExtensionsAsync(
                core,
                entry => _viewModel.AddEvent(entry));

            var networkCapture = new NetworkCaptureService(core, entry =>
                Dispatcher.Invoke(() => _viewModel.AddEvent(entry)));
            await networkCapture.EnableAsync();

            await FileCrAssistantHelper.PrepareAsync(core);
            await AppstorrentEnglishHelper.PrepareAsync(core, CancellationToken.None);

            _viewModel.SetPageContentProvider(new WebView2PageContentProvider(Browser, Dispatcher));

            _isWebViewReady = true;
            _viewModel.StatusText = "Browser ready. Pick a site preset and click Go.";
            _viewModel.AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Info,
                Message = $"WebView2 initialized. User data: {userDataFolder}"
            });
        }
        catch (Exception ex)
        {
            _viewModel.StatusText = "Failed to initialize WebView2.";
            _viewModel.AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Error,
                Message = ex.Message
            });
        }
    }

    private void OnNavigateRequested(string url)
    {
        if (!_isWebViewReady || Browser.CoreWebView2 is null)
        {
            _viewModel.StatusText = "Browser is not ready yet.";
            _viewModel.AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Error,
                Message = "Navigation skipped because WebView2 is not initialized."
            });
            return;
        }

        Browser.CoreWebView2.Navigate(url);
    }

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            _viewModel.AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.NavigationStarting,
                Message = "Navigation starting",
                Url = e.Uri,
                IsSuccess = null
            });
        });
    }

    private async void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (Browser.CoreWebView2 is null)
        {
            return;
        }

        var url = Browser.Source?.ToString();
        if (e.IsSuccess &&
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            FileCrAssistantHelper.IsFileCr(uri))
        {
            try
            {
                await FileCrAssistantHelper.EnsureAssistantAsync(Browser.CoreWebView2);
            }
            catch
            {
                // Ignore injection failures; navigation event logging still runs below.
            }
        }

        Dispatcher.Invoke(() =>
        {
            var url = Browser.Source?.ToString();
            _viewModel.AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.NavigationCompleted,
                Message = e.IsSuccess
                    ? $"Navigation completed ({e.HttpStatusCode})"
                    : $"Navigation failed ({e.WebErrorStatus})",
                Url = url,
                IsSuccess = e.IsSuccess,
                HttpStatus = e.IsSuccess ? e.HttpStatusCode : null
            });

            _viewModel.StatusText = e.IsSuccess
                ? $"Loaded {url} ({e.HttpStatusCode})"
                : $"Navigation failed: {e.WebErrorStatus}";
        });
    }

    private void Core_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            _viewModel.AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.SourceChanged,
                Message = e.IsNewDocument ? "Source changed (new document)" : "Source changed",
                Url = Browser.Source?.ToString()
            });
        });
    }

    private void Core_HistoryChanged(object? sender, object e)
    {
        Dispatcher.Invoke(() =>
        {
            if (Browser.CoreWebView2 is null)
            {
                return;
            }

            _viewModel.AddEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.HistoryChanged,
                Message = "History changed (back/forward or pushState)",
                Url = Browser.Source?.ToString()
            });
        });
    }
}
