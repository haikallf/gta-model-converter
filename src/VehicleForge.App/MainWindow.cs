using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using Microsoft.Web.WebView2.Core;

namespace VehicleForge.App;

/// <summary>
/// Thin WPF host (D16): a window, a WebView2, a native file dialog, and the
/// message bridge to <see cref="EngineBridge"/>. All UI is rendered in the web layer.
/// </summary>
public sealed class MainWindow : Window, IDisposable
{
    private readonly Microsoft.Web.WebView2.Wpf.WebView2 _webView = new();
    private readonly EngineBridge _engine = new();
    private readonly string? _initialPath;

    /// <summary>
    /// The web layer speaks camelCase; the host must serialize the same way or the
    /// TypeScript bridge sees undefined fields.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly string WebRoot = FindWebRoot();

    public MainWindow(string? initialPath = null)
    {
        _initialPath = initialPath;
        Title = "VehicleForge";
        Width = 1280;
        Height = 800;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // A 36 px native caption strip on top of the WebView2: the WindowChrome
        // caption region owns the drag (HTML cannot own a drag region in WebView2)
        // and the window buttons live there.
        var chrome = new WindowChrome
        {
            CaptionHeight = 36,
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(6),
            UseAeroCaptionButtons = false,
        };
        WindowChrome.SetWindowChrome(this, chrome);

        var grid = new System.Windows.Controls.Grid { Background = System.Windows.Media.Brushes.Black };
        grid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new System.Windows.GridLength(36) });
        grid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new System.Windows.GridLength(1, System.Windows.GridUnitType.Star) });

        // Caption: drag surface + window buttons (WPF, not HTML).
        var titleText = new System.Windows.Controls.TextBlock
        {
            Text = "VehicleForge",
            Foreground = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0xA1, 0xA1, 0xA1)),
            FontSize = 12,
            FontWeight = System.Windows.FontWeights.SemiBold,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        var caption = new System.Windows.Controls.Border { Background = System.Windows.Media.Brushes.Black };
        System.Windows.Controls.Grid.SetRow(caption, 0);
        grid.Children.Add(caption);

        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = System.Windows.VerticalAlignment.Stretch,
        };
        AddCaptionButton(buttons, "\u2013", () => WindowState = WindowState.Minimized, "Minimize window");
        AddCaptionButton(buttons, "\u25A1", () => WindowState = WindowState is WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, "Maximize window");
        AddCaptionButton(buttons, "\u2715", Close, "Close window", isClose: true);

        var captionContent = new System.Windows.Controls.DockPanel();
        System.Windows.Controls.DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Right);
        captionContent.Children.Add(buttons);
        captionContent.Children.Add(titleText);
        caption.Child = captionContent;

        // The caption strip drags the window (WindowChrome caption region). The
        // buttons opt out of the caption region so they stay clickable.
        foreach (var b in buttons.Children)
        {
            WindowChrome.SetIsHitTestVisibleInChrome((System.Windows.UIElement)b, true);
        }

        System.Windows.Controls.Grid.SetRow(_webView, 1);
        grid.Children.Add(_webView);
        Content = grid;
        _webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x0A, 0x0A, 0x0A);
        // External file drops must reach the page (the web layer hands the path to
        // the host so the engine can read the real format).
        _webView.AllowExternalDrop = true;
        Loaded += async (_, _) => await InitializeWebViewAsync();
        Closing += (_, _) => Dispose();

        // OS drag and drop of a model file onto the window.
        // WebView2 hosts its own OLE drop target that swallows the drag before the
        // WPF window events fire, so the handlers are registered on the WebView2
        // itself (routed events tunnel up to the window) and with
        // handledEventsToo:true so an already-handled event still opens the file.
        SetupFileDrop(_webView);
    }

    private void SetupFileDrop(System.Windows.UIElement element)
    {
        element.AllowDrop = true;
        element.AddHandler(
            UIElement.DragOverEvent,
            new System.Windows.DragEventHandler((_, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                }

                e.Handled = true;
            }),
            handledEventsToo: true);
        element.AddHandler(
            UIElement.DropEvent,
            new System.Windows.DragEventHandler((_, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
                {
                    Log($"drop: {files[0]}");
                    OpenPathInViewer(files[0]);
                }

                e.Handled = true;
            }),
            handledEventsToo: true);
    }

    private void AddCaptionButton(
        System.Windows.Controls.Panel parent,
        string glyph,
        System.Action action,
        string name,
        bool isClose = false)
    {
        var button = new System.Windows.Controls.Button
        {
            Content = glyph,
            Width = 44,
            FontSize = 12,
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = System.Windows.Media.Brushes.Gray,
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = false,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        if (isClose)
        {
            button.MouseEnter += (_, _) =>
                button.Foreground = System.Windows.Media.Brushes.White;
            button.MouseLeave += (_, _) =>
                button.Foreground = System.Windows.Media.Brushes.Gray;
        }
        parent.Children.Add(button);
    }

    /// <summary>Convert a file and push it to the viewer in the web layer.</summary>
    private void OpenPathInViewer(string path)
    {
        try
        {
            Log($"opening {path}");
            var result = _engine.OpenFile(path);
            PostJson(new Dictionary<string, object?>
            {
                ["type"] = "modelLoaded",
                ["result"] = result,
            });
            // M8: the Convert page consumes the raw path (detection) when it is
            // the active page; the viewer event is always posted for the fall-through.
            PostJson(new Dictionary<string, object?>
            {
                ["type"] = "sourceDropped",
                ["path"] = path,
            });
            Log($"opened {path}: ok={result.Ok} {result.Error}");
        }
        catch (Exception ex)
        {
            Log($"open failed: {ex}");
        }
    }

    /// <summary>Open a file by path (from the web layer's drop handler).</summary>
    private EngineBridge.OpenResult? OpenPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        Log($"openPath: {path}");
        return _engine.OpenFile(path);
    }

    /// <summary>
    /// Open a file that was dropped onto the page. The page sends the bytes when
    /// the OS did not expose a path (some WebView2 drops).
    /// </summary>
    private EngineBridge.OpenResult? OpenDroppedFile(JsonElement? args)
    {
        if (args is null || !args.Value.TryGetProperty("name", out var nameEl))
        {
            return null;
        }

        var name = nameEl.GetString() ?? "model.dff";
        if (!args.Value.TryGetProperty("base64", out var dataEl))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(dataEl.GetString() ?? string.Empty);
            var tempPath = Path.Combine(Path.GetTempPath(), $"vehicleforge-drop-{Guid.NewGuid():N}{Path.GetExtension(name)}");
            File.WriteAllBytes(tempPath, bytes);
            Log($"openDroppedFile: {name} ({bytes.Length} bytes) -> {tempPath}");
            return _engine.OpenFile(tempPath);
        }
        catch (Exception ex)
        {
            Log($"openDroppedFile failed: {ex.Message}");
            return new EngineBridge.OpenResult(false, Error: $"Could not read the dropped file: {ex.Message}");
        }
    }

    private async Task InitializeWebViewAsync()
    {
        Directory.CreateDirectory(UserDataFolder);
        await _webView.EnsureCoreWebView2Async();
        var core = _webView.CoreWebView2;
        Log($"webview ready; web root = {WebRoot}");

        // Virtual host mapping: app.local -> built web assets, vfassets -> staged glbs.
        core.SetVirtualHostNameToFolderMapping(
            "app.local", WebRoot, CoreWebView2HostResourceAccessKind.Allow);
        Directory.CreateDirectory(EngineBridge.StagedModelFolder);
        core.SetVirtualHostNameToFolderMapping(
            EngineBridge.ModelHostName,
            EngineBridge.StagedModelFolder,
            CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += OnWebMessageReceived;

        core.Navigate("https://app.local/index.html");

        if (!string.IsNullOrWhiteSpace(_initialPath))
        {
            // The page may not be ready yet; post once the DOM is there.
            core.DOMContentLoaded += (_, _) =>
            {
                Dispatcher.BeginInvoke(new Action(() => OpenPathInViewer(_initialPath)));
            };
        }
    }
    /// <summary>Folder the virtual host maps <c>vfassets</c> onto; the engine stages glbs here.</summary>
    public static string StagedModelFolder => Path.Combine(Path.GetTempPath(), "vehicleforge-staged");

    private static string UserDataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VehicleForge", "webview2");

    private static string FindWebRoot()
    {
        // web\app\dist is copied to the output dir under web\; fall back to the repo layout for dev runs.
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "web"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "web", "app", "dist"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "web", "app", "dist"),
        };
        foreach (var c in candidates)
        {
            if (File.Exists(Path.Combine(c, "index.html")))
            {
                return Path.GetFullPath(c);
            }
        }

        return Path.GetFullPath(candidates[0]);
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var id = -1;
        try
        {
            // A dropped File arrives as an additional object (CoreWebView2File) and
            // carries the absolute path - the reliable way to handle a drop.
            if (e.AdditionalObjects is { Count: > 0 } additional)
            {
                foreach (var obj in additional)
                {
                    if (obj is CoreWebView2File file)
                    {
                        Log($"dropped file: {file.Path}");
                        OpenPathInViewer(file.Path);
                        return;
                    }
                }

                Log($"dropped: {additional.Count} additional objects, none was a file");
            }

            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("id", out var idEl) || !root.TryGetProperty("method", out var methodEl))
            {
                // A message without an id (e.g. the dropped-file ping) is not a call.
                return;
            }

            id = idEl.GetInt32();
            var method = methodEl.GetString();
            var hasArgs = root.TryGetProperty("args", out var argsEl);
            var args = hasArgs ? argsEl : (JsonElement?)null;

            object? result = method switch
            {
                "openFile" => OpenFileWithDialog(),
                "openPath" => OpenPath(args?.GetString()),
                "openDroppedFile" => OpenDroppedFile(args),
                "getSettings" => _engine.GetSettings(),
                "saveSettings" => SaveSettings(args),
                "runDoctor" => _engine.RunDoctor(),
                "pickDirectory" => PickDirectory(),
                "detectDefaults" => _engine.DetectDefaults(),
                "revealInExplorer" => RevealInExplorer(args?.GetString()),
                "windowAction" => WindowAction(args?.GetString()),
                "log" => LogWeb(args?.GetString() ?? string.Empty),
                "detectSource" => _engine.DetectSource(args?.GetString() ?? string.Empty),
                "convert" => ConvertAsync(id, args),
                "openFolder" => OpenFolder(args?.GetString()),
                "pickFile" => PickModelFile(),
                "getGeneratedMaps" => _engine.GetGeneratedMaps(args?.GetString() ?? string.Empty),
                "getInstallGuide" => _engine.GetInstallGuide(args?.GetString() ?? string.Empty),
                "checkReadiness" => _engine.CheckReadiness(
                    args?.GetProperty("path").GetString() ?? string.Empty,
                    args?.GetProperty("target").GetString()),
                "stageGlb" => _engine.StageGlb(args?.GetString() ?? string.Empty),
                "getHandlingPreview" => _engine.GetHandlingPreview(args?.GetString() ?? string.Empty),
                "analyzeTuning" => _engine.AnalyzeTuning(args?.GetString() ?? string.Empty),
                "getLiveryPreview" => _engine.GetLiveryPreview(args?.GetString() ?? string.Empty),
                "generateDamage" => GenerateDamage(args),
                _ => null,
            };

            // Async conversion replies itself (progress events arrive first).
            if (method == "convert")
            {
                return;
            }

            Reply(id, result);
        }
        catch (Exception ex)
        {
            // Never let a bridge error crash the host; report it to the web layer instead.
            Log($"bridge error: {ex}");
            ReplyError(id, ex.Message);
        }
    }

    private void Reply(int id, object? result)
    {
        PostJson(new Dictionary<string, object?> { ["id"] = id, ["result"] = result });
    }

    /// <summary>
    /// M8 L4: run a conversion in the background; progress is pushed as
    /// `convertProgress` events (the existing PostJson channel), the final
    /// result as the reply to the original call id. The reply races with the
    /// events but arrives after the last one because it is posted from the
    /// continuation.
    /// </summary>
    private async Task ConvertAsync(int id, JsonElement? args)
    {
        var request = args?.Deserialize<EngineBridge.ConvertRequest>(Json);
        if (request is null)
        {
            Reply(id, new { ok = false, error = "Invalid conversion request." });
            return;
        }

        try
        {
            var result = await _engine.ConvertAsync(request, (step, done, total) =>
                Dispatcher.BeginInvoke(new Action(() =>
                    PostJson(new Dictionary<string, object?>
                    {
                        ["type"] = "convertProgress",
                        ["step"] = step,
                        ["done"] = done,
                        ["total"] = total,
                    }))));
            Reply(id, result);
        }
        catch (Exception ex)
        {
            Log($"convert failed: {ex}");
            Reply(id, new { ok = false, error = ex.Message });
        }
    }

    /// <summary>Native dialog that returns a .dff/.yft path without opening it (M8 L1 Browse).</summary>
    private string? PickModelFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a vehicle model",
            Filter = "Vehicle models (*.dff;*.yft)|*.dff;*.yft|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        return dialog.ShowDialog(this) is true ? dialog.FileName : null;
    }

    /// <summary>
    /// M8: generate the damage variants (path + optional severity).
    /// </summary>
    private EngineBridge.GenerateDamageResult? GenerateDamage(JsonElement? args)
    {
        if (args is null)
        {
            return null;
        }

        var path = args.Value.TryGetProperty("path", out var pathEl) ? pathEl.GetString() ?? string.Empty : args.Value.GetString() ?? string.Empty;
        var severity = args.Value.TryGetProperty("severity", out var sevEl) ? sevEl.GetString() : null;
        return _engine.GenerateDamage(path, severity);
    }

    /// <summary>Opens Explorer on a folder (L4 OpenFolder).</summary>
    private bool OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return false;
        }

        try
        {
            using var explorer = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"")
                {
                    UseShellExecute = true,
                },
            };
            explorer.Start();
            return true;
        }
        catch (Exception ex)
        {
            Log($"openFolder failed: {ex.Message}");
            return false;
        }
    }

    private void ReplyError(int id, string message)
    {
        PostJson(new Dictionary<string, object?> { ["id"] = id, ["error"] = message });
    }

    /// <summary>
    /// Posting to a disposed WebView2 throws ObjectDisposedException, which otherwise
    /// floods the log after a native dialog recreated the control.
    /// </summary>
    private void PostJson(Dictionary<string, object?> payload)
    {
        try
        {
            var core = _webView.CoreWebView2;
            if (core is null)
            {
                return;
            }

            core.PostWebMessageAsJson(JsonSerializer.Serialize(payload, Json));
        }
        catch (System.ObjectDisposedException)
        {
            // The WebView was recreated (e.g. after a native dialog); drop the message.
        }
        catch (Exception ex)
        {
            Log($"post failed: {ex.Message}");
        }
    }

    private static void Log(string message)
    {
        System.Diagnostics.Debug.WriteLine(message);
        try
        {
            var logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "VehicleForge", "vehicleforge.log");
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            File.AppendAllText(logPath, $"{DateTime.Now:s} {message}{Environment.NewLine}");
        }
        catch
        {
            // logging must never break the app
        }
    }

    private static bool LogWeb(string message)
    {
        Log($"web: {message}");
        return true;
    }

    private EngineBridge.OpenResult? OpenFileWithDialog()
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Open vehicle model",
                Filter = "SA vehicle models (*.dff)|*.dff|All files (*.*)|*.*",
                CheckFileExists = true,
            };
            Log($"openFile: showing dialog, owner={new WindowInteropHelper(this).Handle}");
            var result = dialog.ShowDialog(this);
            Log($"openFile: dialog returned {result}");
            if (result is not true)
            {
                return null;
            }

            Log($"openFile: selected {dialog.FileName}");
            return _engine.OpenFile(dialog.FileName);
        }
        catch (Exception ex)
        {
            Log($"openFile failed: {ex}");
            throw;
        }
    }

    private VehicleForge.Core.Settings SaveSettings(JsonElement? args)
    {
        if (args is null)
        {
            return _engine.GetSettings();
        }

        var patch = args.Value.Deserialize<EngineBridge.SettingsPatch>(Json);
        return _engine.SaveSettings(patch ?? new EngineBridge.SettingsPatch());
    }

    private string? PickDirectory()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose folder",
        };
        return dialog.ShowDialog(this) is true ? dialog.FolderName : null;
    }

    /// <summary>Open Explorer on the given folder (or select the file inside it).</summary>
    private bool RevealInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(path);
            var target = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(target) || !Directory.Exists(target))
            {
                return false;
            }

            if (File.Exists(full))
            {
                // Select the file inside its folder.
                using var explorer = new System.Diagnostics.Process
                {
                    StartInfo = new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{full}\"")
                    {
                        UseShellExecute = true,
                    },
                };
                explorer.Start();
            }
            else
            {
                using var explorer = new System.Diagnostics.Process
                {
                    StartInfo = new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{target}\"")
                    {
                        UseShellExecute = true,
                    },
                };
                explorer.Start();
            }

            return true;
        }
        catch (Exception ex)
        {
            Log($"reveal failed: {ex.Message}");
            return false;
        }
    }

    private bool WindowAction(string? action)
    {
        Dispatcher.Invoke(() =>
        {
            switch (action)
            {
                case "minimize": WindowState = WindowState.Minimized; break;
                case "maximize":
                    WindowState = WindowState is WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    break;
                case "close": Close(); break;
            }
        });
        return true;
    }

    public void Dispose()
    {
        _engine.ClearStagedModels();
        _webView.Dispose();
    }
}
