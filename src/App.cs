using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ObsPluginManager
{
    public static class App
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Texts.Load();
            if (args.Length > 0 && args[0] == "--scan") {
                try {
                    string path = args.Length > 1 ? args[1] : Scanner.DetectInstall();
                    var result = new Scanner().Scan(ScanOptions.ForInstall(path, false));
                    string json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(result);
                    if (args.Length > 2) File.WriteAllText(args[2], json, System.Text.Encoding.UTF8);
                    return 0;
                } catch { return 1; }
            }
            var application = new Application();
            application.DispatcherUnhandledException += (s, e) => { MessageBox.Show(Texts.Translate(e.Exception.Message), "PluginHarbor", MessageBoxButton.OK, MessageBoxImage.Error); e.Handled = true; };
            var controller = new MainController();
            application.Run(controller.Window);
            return 0;
        }
    }
    internal sealed class MainController
    {
        public Window Window { get; private set; }
        private ScanResult result = new ScanResult();
        private ScanOptions options;
        private bool busy;
        private bool changingLanguage;
        private readonly List<Action> localize = new List<Action>();
        private readonly string backups = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObsPluginManager", "Backups");
        private T UI<T>(string name) where T : FrameworkElement { return (T)Window.FindName(name); }
        private Plugin Selected { get { return UI<DataGrid>("PluginGrid").SelectedItem as Plugin; } }
        public MainController()
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml")) Window = (Window)XamlReader.Load(input);
            CaptureText(Window, localize, true);
            UI<TextBox>("InstallPathBox").Text = Scanner.DetectInstall();
            DetectPortable();
            UI<ComboBox>("LanguageBox").SelectedIndex = Texts.IsEnglish ? 1 : 0;
            ApplyLanguage();
            UI<ComboBox>("LanguageBox").SelectionChanged += (s, e) => {
                if (changingLanguage || busy) return;
                try { Texts.Save(UI<ComboBox>("LanguageBox").SelectedIndex == 1); ApplyLanguage(); }
                catch (Exception error) {
                    changingLanguage = true; UI<ComboBox>("LanguageBox").SelectedIndex = Texts.IsEnglish ? 1 : 0; changingLanguage = false;
                    Error(new IOException(Texts.T("无法保存语言设置。", "Could not save the language preference.") + "\n" + error.Message, error));
                }
            };
            UI<Button>("ScanButton").Click += async (s, e) => await Scan();
            UI<Button>("BrowseButton").Click += async (s, e) => {
                using (var dialog = new System.Windows.Forms.FolderBrowserDialog()) {
                    dialog.Description = Texts.T("选择 OBS 安装根目录（包含 bin 文件夹）", "Select the OBS root folder (containing bin)");
                    if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) {
                        UI<TextBox>("InstallPathBox").Text = dialog.SelectedPath; DetectPortable(); await Scan();
                    }
                }
            };
            UI<TextBox>("InstallPathBox").TextChanged += (s, e) => Invalidate();
            UI<CheckBox>("PortableCheck").Click += (s, e) => Invalidate();
            UI<TextBox>("SearchBox").TextChanged += (s, e) => Filter();
            UI<CheckBox>("ShowCoreCheck").Click += (s, e) => Filter();
            UI<DataGrid>("PluginGrid").SelectionChanged += (s, e) => Detail();
            UI<Button>("PreviewButton").Click += async (s, e) => await Preview();
            UI<Button>("HistoryButton").Click += async (s, e) => await History();
            Window.Loaded += async (s, e) => await Scan();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => UpdateProcess(); timer.Start();
            Window.Closed += (s, e) => timer.Stop();
        }
        private static void CaptureText(DependencyObject root, List<Action> actions, bool mainWindow)
        {
            var text = root as TextBlock;
            var dynamicNames = new[] { "DetailName", "DetailKind", "DetailNote", "ThirdCount", "CoreCount", "ProcessState", "EmptyText", "StatusText" };
            if (text != null && (!mainWindow || !dynamicNames.Contains(text.Name))) { string original = text.Text; actions.Add(() => text.Text = Texts.Translate(original)); }
            var content = root as ContentControl;
            if (content != null && content.Content is string) { string original = (string)content.Content; actions.Add(() => content.Content = Texts.Translate(original)); }
            var element = root as FrameworkElement;
            if (element != null && element.ToolTip is string) { string original = (string)element.ToolTip; actions.Add(() => element.ToolTip = Texts.Translate(original)); }
            string automationName = AutomationProperties.GetName(root);
            if (!String.IsNullOrEmpty(automationName)) actions.Add(() => AutomationProperties.SetName(root, Texts.Translate(automationName)));
            var grid = root as DataGrid;
            if (grid != null) foreach (var column in grid.Columns) {
                var target = column; string original = column.Header as string;
                actions.Add(() => target.Header = Texts.Translate(original));
            }
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) CaptureText(child, actions, mainWindow);
        }
        private void ApplyLanguage()
        {
            foreach (var action in localize) action();
            Window.Title = "PluginHarbor";
            bool removeConfig = UI<CheckBox>("ConfigCheck").IsChecked == true;
            UI<DataGrid>("PluginGrid").Columns[1].Width = new DataGridLength(Texts.IsEnglish ? 115 : 105);
            UI<DataGrid>("PluginGrid").Columns[2].Width = new DataGridLength(Texts.IsEnglish ? 145 : 110);
            Filter(); UI<CheckBox>("ConfigCheck").IsChecked = removeConfig; UpdateProcess();
            SetBusy(false, options == null ? Texts.T("请选择目录并扫描插件。", "Choose an OBS folder and scan for plugins.") : ScanSummary());
        }
        private string ScanSummary()
        {
            string message = String.Format(Texts.T("扫描完成 · {0} 个插件 / 模块 · 已排除 {1} 个依赖 DLL", "Scan complete · {0} plugins / modules · {1} dependency DLLs excluded"), result.Plugins.Count, result.Dependencies.Count);
            if (result.Warnings.Count > 0) message += "\n" + String.Join(Texts.T("；", "; "), result.Warnings.Select(Texts.Translate));
            return message;
        }
        private static void ShowDialog(Window dialog)
        {
            var actions = new List<Action>(); CaptureText(dialog, actions, false); foreach (var action in actions) action(); dialog.ShowDialog();
        }
        private void DetectPortable() { string root = UI<TextBox>("InstallPathBox").Text; UI<CheckBox>("PortableCheck").IsChecked = File.Exists(Path.Combine(root, "portable_mode.txt")) || File.Exists(Path.Combine(root, "portable_mode")); }
        private void Invalidate() { options = null; result = new ScanResult(); Filter(); UI<TextBlock>("ThirdCount").Text = "—"; UI<TextBlock>("CoreCount").Text = "—"; SetBusy(false, "目录或模式已改变，请重新扫描。"); }
        private void UpdateProcess() { UI<TextBlock>("ProcessState").Text = Texts.Translate(PluginService.IsObsRunning() ? "运行中" : "已退出"); }
        private void SetBusy(bool value, string message)
        {
            busy = value; UI<Grid>("RootPanel").IsEnabled = !value; UI<TextBlock>("StatusText").Text = Texts.Translate(message); UI<TextBlock>("StatusText").ToolTip = Texts.Translate(message);
        }
        private void Error(Exception ex, Window owner = null)
        {
            string text = ex.Message;
            if (ex is UnauthorizedAccessException || ex.InnerException is UnauthorizedAccessException) text += "\n\n此位置可能需要管理员权限。可关闭程序后右键“以管理员身份运行”，再重新扫描和预览。";
            MessageBox.Show(owner ?? Window, Texts.Translate(text), Texts.Translate("操作未完成"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        private async Task Scan()
        {
            if (busy) return;
            SetBusy(true, "正在读取模块信息…");
            try {
                var scanOptions = ScanOptions.ForInstall(UI<TextBox>("InstallPathBox").Text.Trim(), UI<CheckBox>("PortableCheck").IsChecked == true);
                if (!File.Exists(Path.Combine(scanOptions.InstallPath, "bin", "64bit", "obs64.exe")) && !File.Exists(Path.Combine(scanOptions.InstallPath, "bin", "32bit", "obs32.exe"))) throw new IOException("请选择 OBS 根目录，目录中应包含 bin/64bit/obs64.exe。");
                result = await Task.Run(() => new Scanner().Scan(scanOptions)); options = scanOptions;
                UI<TextBlock>("ThirdCount").Text = result.Plugins.Count(p => !p.IsProtected).ToString();
                UI<TextBlock>("CoreCount").Text = result.Plugins.Count(p => p.IsProtected).ToString();
                Filter(); UpdateProcess();
                SetBusy(false, ScanSummary());
            } catch (Exception ex) { options = null; result = new ScanResult(); Filter(); SetBusy(false, "扫描未完成"); Error(ex); }
        }
        private void Filter()
        {
            var old = Selected;
            string term = UI<TextBox>("SearchBox").Text.Trim();
            bool showCore = UI<CheckBox>("ShowCoreCheck").IsChecked == true;
            var items = result.Plugins.Where(p => (showCore || !p.IsProtected) && (p.Name + " " + String.Join(" ", p.ModulePaths) + " " + p.VersionText).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            UI<DataGrid>("PluginGrid").ItemsSource = items;
            UI<DataGrid>("PluginGrid").SelectedItem = old != null && items.Contains(old) ? old : items.FirstOrDefault();
            UI<TextBlock>("EmptyText").Text = Texts.Translate(String.IsNullOrEmpty(term) ? "未发现第三方插件，可显示内置模块或更换目录。" : "没有匹配的插件");
            UI<TextBlock>("EmptyText").Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Detail();
        }
        private void Detail()
        {
            var p = Selected;
            UI<TextBlock>("DetailName").Text = p == null ? Texts.Translate("选择一个插件") : p.Name;
            UI<TextBlock>("DetailKind").Text = p == null ? "" : p.Kind + "  /  " + p.LayoutText;
            UI<TextBox>("DetailPath").Text = p == null ? "" : String.Join("\n", p.ModulePaths);
            UI<TextBlock>("DetailNote").Text = p == null ? Texts.Translate("选择左侧插件，查看关联文件与卸载范围。") : p.NoteText + (String.IsNullOrEmpty(p.BlockReason) ? "" : "\n" + Texts.Translate(p.BlockReason));
            UI<Button>("PreviewButton").IsEnabled = p != null && !p.IsProtected && String.IsNullOrEmpty(p.BlockReason) && options != null;
            UI<CheckBox>("ConfigCheck").IsChecked = false;
            UI<CheckBox>("ConfigCheck").IsEnabled = p != null && !p.IsProtected;
        }
        private PluginService Service() { if (options == null) throw new IOException("请先扫描当前 OBS 目录。"); return new PluginService(options, backups, PluginService.IsObsRunning); }
        private async Task Preview()
        {
            var p = Selected; if (p == null || busy) return;
            bool config = UI<CheckBox>("ConfigCheck").IsChecked == true;
            SetBusy(true, "正在计算文件清单并校验内容…");
            RemovalPlan plan;
            PluginService service;
            try { service = Service(); plan = await Task.Run(() => service.Preview(p, config)); }
            catch (Exception ex) { SetBusy(false, "无法生成卸载清单"); Error(ex); return; }
            SetBusy(false, "卸载清单已生成，等待核对。");
            var dialog = Dialog("卸载预览 · " + p.Name, 940, 680);
            var grid = new Grid { Margin = new Thickness(24) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string records = String.Format(Texts.T("同步清理 {0} 条 OBS 插件管理器记录；恢复备份时可还原。", "OBS Plugin Manager records to remove and back up: {0}."), plan.ManagerRecordCount);
            var head = new TextBlock { Text = "核对卸载文件\n" + plan.Files.Count + " 个文件 · " + Sizes.Format(plan.Bytes) + " · " + (config ? "包含插件配置" : "保留插件配置") + "\n" + records + "\n" + p.NoteText, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 18), LineHeight = 23 };
            grid.Children.Add(head);
            var list = new DataGrid { ItemsSource = plan.Files, RowHeight = 34, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            list.Columns.Add(new DataGridTextColumn { Header = "文件路径", Binding = new Binding("Path"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            list.Columns.Add(new DataGridTextColumn { Header = "归属", Binding = new Binding("RoleText"), Width = Texts.IsEnglish ? 140 : 100 });
            list.Columns.Add(new DataGridTextColumn { Header = "大小", Binding = new Binding("SizeText"), Width = 90 });
            Grid.SetRow(list, 1); grid.Children.Add(list);
            var footer = new StackPanel { Margin = new Thickness(0, 16, 0, 0) }; Grid.SetRow(footer, 2); grid.Children.Add(footer);
            footer.Children.Add(new TextBlock { Text = "完整备份将保存在：" + backups, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray, FontSize = 11 });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) }; footer.Children.Add(buttons);
            var cancel = new Button { Content = "取消", MinWidth = 90, Margin = new Thickness(0, 0, 10, 0), IsCancel = true }; buttons.Children.Add(cancel);
            var remove = new Button { Content = "备份并卸载", Background = new SolidColorBrush(Color.FromRgb(196, 64, 77)), Foreground = Brushes.White }; buttons.Children.Add(remove);
            cancel.Click += (s, e) => dialog.Close();
            remove.Click += async (s, e) => {
                string prompt = String.Format(Texts.T("将卸载 {0} 的 {1} 个文件。\n", "Uninstall {1} files belonging to {0}?\n"), p.Name, plan.Files.Count) + (config ? Texts.T("同时清理专属配置。", "Dedicated settings will also be removed. ") : Texts.T("保留配置。", "Settings will be kept. ")) + "\n" + records + Texts.T("\n\n确认继续？", "\n\nContinue?");
                if (MessageBox.Show(dialog, prompt, Texts.T("确认卸载", "Confirm uninstall"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                dialog.DialogResult = true; SetBusy(true, "正在备份并卸载…");
                try { string folder = await Task.Run(() => service.Remove(plan)); SetBusy(false, "插件已卸载，备份：" + folder); MessageBox.Show(Window, Texts.T("卸载完成。可在“备份与恢复”中还原。\n\n", "Uninstall complete. Use Backups to restore this plugin.\n\n") + p.NoteText, Texts.Translate("卸载完成")); }
                catch (Exception ex) { SetBusy(false, "卸载未完成"); Error(ex); }
                await Scan();
            };
            dialog.Content = grid; ShowDialog(dialog);
        }
        private Window Dialog(string title, double width, double height)
        {
            return new Window { Title = Texts.Translate(title), Owner = Window, Width = width, Height = height, MinWidth = 720, MinHeight = 440, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(Color.FromRgb(244, 246, 250)), FontFamily = Window.FontFamily, FontSize = 13, Resources = Window.Resources };
        }
        private async Task History()
        {
            if (busy) return;
            PluginService service; List<Journal> history;
            SetBusy(true, Texts.T("正在读取备份记录…", "Reading backup history…"));
            try { service = Service(); history = await Task.Run(() => service.History()); } catch (Exception ex) { SetBusy(false, Texts.T("无法读取备份", "Could not read backups")); Error(ex); return; }
            SetBusy(false, Texts.T("备份记录已载入。", "Backup history loaded."));
            var dialog = Dialog("备份与恢复", 980, 580);
            var panel = new DockPanel { Margin = new Thickness(24) };
            var header = new StackPanel(); DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            header.Children.Add(new TextBlock { Text = Texts.T("当前 OBS 安装的卸载记录", "Uninstall history for this OBS installation"), FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            header.Children.Add(new TextBlock { Text = service.BackupRoot, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray, FontSize = 11 });
            header.Children.Add(new TextBlock { Text = Texts.T("备份可直接删除。删除只释放备份空间，不影响已安装插件，但将失去这份备份的恢复能力。", "You may delete backups directly. This frees backup space without changing installed plugins, but permanently removes the ability to restore from that backup."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 16), LineHeight = 21 });
            var footer = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
            var note = new TextBlock { Text = Texts.T("未完成或需要恢复的备份暂不可清理。", "Backups for unfinished operations or required recovery cannot be deleted."), TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray, Margin = new Thickness(0, 0, 0, 12) }; footer.Children.Add(note);
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; footer.Children.Add(buttons);
            var openRoot = new Button { Content = Texts.T("打开备份文件夹", "Open backup folder"), Margin = new Thickness(0, 0, 8, 6) }; buttons.Children.Add(openRoot);
            var openSelected = new Button { Content = Texts.T("打开所选备份", "Open selected backup"), Margin = new Thickness(0, 0, 8, 6), IsEnabled = false }; buttons.Children.Add(openSelected);
            var delete = new Button { Content = Texts.T("删除所选备份", "Delete selected backup"), Margin = new Thickness(0, 0, 8, 6), IsEnabled = false, Foreground = new SolidColorBrush(Color.FromRgb(177, 49, 63)) }; buttons.Children.Add(delete);
            var restore = new Button { Content = Texts.T("恢复所选备份", "Restore selected backup"), Margin = new Thickness(0, 0, 0, 6), IsEnabled = false }; buttons.Children.Add(restore);
            var body = new Grid(); panel.Children.Add(body);
            var list = new ListBox { ItemsSource = history, DisplayMemberPath = "Display", Padding = new Thickness(10), BorderThickness = new Thickness(0), Background = Brushes.White }; body.Children.Add(list);
            var empty = new TextBlock { Text = Texts.T("还没有备份。完成首次卸载后，记录会显示在这里。", "No backups yet. Your first completed uninstall will appear here."), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20), IsHitTestVisible = false, Visibility = history.Count == 0 ? Visibility.Visible : Visibility.Collapsed }; body.Children.Add(empty);
            list.SelectionChanged += (s, e) => { var selected = list.SelectedItem as Journal; restore.IsEnabled = openSelected.IsEnabled = selected != null; delete.IsEnabled = selected != null && selected.CanDelete; };
            openRoot.Click += (s, e) => { try { OpenFolder(service.GetBackupFolder(null)); } catch (Exception ex) { Error(ex, dialog); } };
            openSelected.Click += (s, e) => { var journal = list.SelectedItem as Journal; if (journal == null) return; try { OpenFolder(service.GetBackupFolder(journal.Id)); } catch (Exception ex) { Error(ex, dialog); } };
            delete.Click += async (s, e) => {
                var journal = list.SelectedItem as Journal; if (journal == null || !journal.CanDelete) return;
                string prompt = String.Format(Texts.T("永久删除 {0} 的这份备份？\n\n时间：{1}\n备份编号：{2}\n\n不会卸载或更改已安装插件，但将无法再从这份备份恢复文件及 OBS 插件记录。此操作不可撤销。", "Permanently delete this backup of {0}?\n\nCreated: {1}\nBackup ID: {2}\n\nInstalled plugins will not be changed. Files and OBS plugin records can no longer be restored from this backup. This cannot be undone."), journal.PluginId, journal.Created, journal.Id);
                if (MessageBox.Show(dialog, prompt, Texts.T("永久删除备份", "Permanently delete backup"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                panel.IsEnabled = false;
                try {
                    await Task.Run(() => service.DeleteBackup(journal.Id));
                    history = await Task.Run(() => service.History()); list.ItemsSource = history;
                    empty.Visibility = history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                    note.Text = Texts.T("备份已删除。已安装插件未改变。", "Backup deleted. Installed plugins were not changed.");
                } catch (Exception ex) { Error(ex, dialog); }
                finally { panel.IsEnabled = true; }
            };
            restore.Click += async (s, e) => {
                var journal = list.SelectedItem as Journal; if (journal == null) return;
                if (MessageBox.Show(dialog, String.Format(Texts.T("恢复 {0}？\n原位置有不同文件时将停止，避免覆盖。", "Restore {0}?\nRestoration stops if different files already exist at the destination."), journal.PluginId), Texts.T("确认恢复", "Confirm restore"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                dialog.Close(); SetBusy(true, "正在校验并恢复备份…");
                try { await Task.Run(() => service.Restore(journal.Id)); SetBusy(false, "插件已恢复"); } catch (Exception ex) { SetBusy(false, "恢复未完成"); Error(ex); }
                await Scan();
            };
            dialog.Content = panel; ShowDialog(dialog);
        }
        private static void OpenFolder(string path) { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); }
    }
}
