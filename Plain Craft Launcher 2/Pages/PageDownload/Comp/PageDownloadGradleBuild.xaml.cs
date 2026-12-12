using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Tools;
using PCL.Core.UI;

namespace PCL
{
    public partial class PageDownloadGradleBuild : MyPageRight
    {
        // 日志缓冲区上限：构建输出量很大，超过就丢弃最早的一半，避免内存无限增长
        private const int LogCap = 100_000;

        // 下拉框索引 0 固定是“自动”，其后依次对应 CommonVersions
        private const int AutoIndex = 0;

        // 构建中的取消令牌；非 null 表示正在构建（再次点击按钮即取消）
        private CancellationTokenSource? _buildCts;

        // 构建进行中标志：供主窗口关闭时提示用
        public static bool IsBuilding { get; private set; }

        public PageDownloadGradleBuild()
        {
            InitializeComponent();
            _RefreshVersionCombo();
            ListVersionTable.ItemsSource = GradleManager.VersionTable;
        }

        /// <summary>填充 Gradle 版本下拉框，并标出本地已下载的版本。</summary>
        private void _RefreshVersionCombo()
        {
            int keep = Math.Max(AutoIndex, ComboVersion.SelectedIndex);
            ComboVersion.Items.Clear();
            ComboVersion.Items.Add(new MyComboBoxItem { Content = Lang.Text("Gradle.Build.Version.Auto") });

            foreach (var version in GradleManager.CommonVersions)
            {
                bool installed = GradleManager.IsInstalled(version);
                ComboVersion.Items.Add(new MyComboBoxItem
                {
                    Content = installed
                        ? Lang.Text("Gradle.Build.Version.Installed", version)
                        : version,
                    Tag = version
                });
            }

            // 恢复上次的选择；越界则回落到配置的默认值
            if (keep < ComboVersion.Items.Count)
            {
                ComboVersion.SelectedIndex = keep;
            }
            else
            {
                ComboVersion.SelectedIndex = _IndexOfVersion(Config.Preference.GradleDefaultVersion);
            }
        }

        private static int _IndexOfVersion(string? version)
        {
            if (string.IsNullOrWhiteSpace(version)) return AutoIndex;
            int index = GradleManager.CommonVersions.ToList().IndexOf(version);
            return index < 0 ? AutoIndex : index + 1;
        }

        /// <summary>当前选中的 Gradle 版本；null 表示“自动”。</summary>
        private string? _SelectedVersion()
        {
            if (ComboVersion.SelectedIndex <= AutoIndex) return null;
            return (ComboVersion.SelectedItem as MyComboBoxItem)?.Tag as string;
        }

        // 浏览项目目录
        private void BtnBrowse_Click(object sender, MouseButtonEventArgs e)
        {
            var selected = SystemDialogs.SelectFolder(Lang.Text("Gradle.Build.Window.SelectDir"));
            if (string.IsNullOrEmpty(selected)) return;
            TxtProjectDir.Text = selected.Length > 3
                ? selected.TrimEnd(System.IO.Path.DirectorySeparatorChar)
                : selected;
        }

        // 对照表里点「应用」：把该行的 Gradle 版本填进下拉框
        private void BtnApplyVersion_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not MyButton button || button.Tag is not string version) return;
            int index = _IndexOfVersion(version);
            if (index == AutoIndex)
            {
                // 对照表里的版本不在常用列表中：提示用户在设置页手动添加
                ModMain.MyMsgBox(Lang.Text("Gradle.Build.Table.NotInList", version),
                    Lang.Text("Gradle.Build.Name"), isWarn: true);
                return;
            }

            ComboVersion.SelectedIndex = index;
            HintService.Hint(Lang.Text("Gradle.Build.Table.Applied", version));
        }

        private async void BtnStartBuild_Click(object sender, MouseButtonEventArgs e)
        {
            // 构建进行中再次点击 = 取消
            if (_buildCts is not null)
            {
                _buildCts.Cancel();
                return;
            }

            string projectDir = TxtProjectDir.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(projectDir))
            {
                ModMain.MyMsgBox(Lang.Text("Gradle.Build.DirEmpty"), Lang.Text("Gradle.Build.Name"), isWarn: true);
                return;
            }

            string? version = _SelectedVersion();

            // 切换 UI 到“运行中”状态：按钮保持可点击，方便中途取消
            _buildCts = new CancellationTokenSource();
            IsBuilding = true;
            BtnStartBuild.Text = Lang.Text("Gradle.Build.BtnCancel");
            BarProgress.Visibility = Visibility.Visible;
            CardLog.Visibility = Visibility.Visible;
            TxtLog.Text = Lang.Text("Gradle.Build.RTS") + "\r\n";

            try
            {
                // 进度回调在后台线程高频触发，用 BeginInvoke 异步排队，避免阻塞构建线程
                bool success = await GradleManager.BuildAsync(projectDir, version, progress =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (TxtLog.Text.Length > LogCap)
                            TxtLog.Text = TxtLog.Text[(TxtLog.Text.Length - LogCap / 2)..];
                        TxtLog.Text += FormatBuildProgress(progress) + "\r\n";
                    }));
                }, _buildCts.Token);

                if (success)
                {
                    ModMain.MyMsgBox(Lang.Text("Gradle.Build.Success"), Lang.Text("Gradle.Build.Name"));
                    // 构建产物通常在这些目录里，直接帮用户打开
                    _TryOpenOutput(projectDir);
                }
                else
                {
                    ModMain.MyMsgBox(Lang.Text("Gradle.Build.Failed"), Lang.Text("Gradle.Build.Name"), isWarn: true);
                }
            }
            catch (OperationCanceledException)
            {
                TxtLog.Text += Lang.Text("Gradle.Build.Cancelled") + "\r\n";
            }
            catch (GradleException gex)
            {
                // Core 层只抛出语言键，真正格式化在这里（UI 线程）完成
                string msg = Lang.Text(gex.MessageKey, gex.Args);
                TxtLog.Text += Lang.Text("Gradle.Build.Error", msg) + "\r\n";
                ModMain.MyMsgBox(Lang.Text("Gradle.Build.Error", msg), Lang.Text("Gradle.Build.Name"), isWarn: true);
            }
            catch (Exception ex)
            {
                // 非 GradleException 属未预料的内部异常：完整异常写日志，UI 只给通用提示，避免把堆栈/路径抛给用户
                LogWrapper.Error(ex, "[Gradle] 构建流程出现未预料的异常");
                string tip = Lang.Text("Gradle.Build.Err.Unknown");
                TxtLog.Text += Lang.Text("Gradle.Build.Error", tip) + "\r\n";
                ModMain.MyMsgBox(Lang.Text("Gradle.Build.Error", tip), Lang.Text("Gradle.Build.Name"), isWarn: true);
            }
            finally
            {
                IsBuilding = false;
                // await 之后 continuation 已由 SynchronizationContext 回到 UI 线程，直接更新即可
                _buildCts?.Dispose();
                _buildCts = null;
                BtnStartBuild.Text = Lang.Text("Gradle.Build.BtnStart");
                BarProgress.Visibility = Visibility.Collapsed;
                _RefreshVersionCombo(); // 构建过程中可能下载了新版本，刷新标记
            }
        }

        /// <summary>构建成功后尝试打开产物目录（build/libs 优先）。</summary>
        private static void _TryOpenOutput(string projectDir)
        {
            try
            {
                string libs = System.IO.Path.Combine(projectDir, "build", "libs");
                string target = System.IO.Directory.Exists(libs) ? libs : projectDir;
                var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                psi.ArgumentList.Add(target);
                using var explorer = System.Diagnostics.Process.Start(psi);
            }
            catch
            {
                // 打开目录失败不影响构建结果
            }
        }

        /// <summary>
        /// 把结构化进度格式化为本地化文本。只在 UI 线程（Dispatcher.BeginInvoke 排队后）调用，
        /// 避免 Lang.Text 在后台线程访问 WPF 资源字典导致异常。
        /// </summary>
        private static string FormatBuildProgress(GradleBuildProgress progress)
        {
            switch (progress.Kind)
            {
                case GradleBuildProgressKind.DownloadStart:
                    return Lang.Text("Gradle.Build.Log.DownloadStart", progress.Version ?? "");
                case GradleBuildProgressKind.Download:
                    // Value >= 0 为百分比；为负表示服务端未提供总长度，按已下载 MB 显示
                    return progress.Value >= 0
                        ? Lang.Text("Gradle.Build.Log.Download", progress.Value)
                        : Lang.Text("Gradle.Build.Log.DownloadMb", -progress.Value);
                case GradleBuildProgressKind.DownloadDone:
                    return Lang.Text("Gradle.Build.Log.DownloadDone");
                case GradleBuildProgressKind.Extract:
                    return Lang.Text("Gradle.Build.Log.Extract", progress.Value);
                case GradleBuildProgressKind.ExtractDone:
                    return Lang.Text("Gradle.Build.Log.ExtractDone");
                case GradleBuildProgressKind.BuildStart:
                    return Lang.Text("Gradle.Build.Log.BuildStart");
                case GradleBuildProgressKind.BuildSuccess:
                    return Lang.Text("Gradle.Build.Log.BuildSuccess");
                case GradleBuildProgressKind.BuildFailed:
                    return Lang.Text("Gradle.Build.Log.BuildFailed", progress.Line ?? "");
                case GradleBuildProgressKind.MissingBuildScript:
                    return Lang.Text("Gradle.Build.Log.MissingScript");
                case GradleBuildProgressKind.MissingGradle:
                    return Lang.Text("Gradle.Build.Log.MissingGradle");
                case GradleBuildProgressKind.JavaSelected:
                    return Lang.Text("Gradle.Build.Log.JavaSelected", progress.Version ?? "", progress.Line ?? "");
                case GradleBuildProgressKind.WrapperBypass:
                    return Lang.Text("Gradle.Build.Log.WrapperBypass", progress.Version ?? "");
                case GradleBuildProgressKind.Heartbeat:
                    return Lang.Text("Gradle.Build.Log.Heartbeat", progress.Value);
                case GradleBuildProgressKind.FullLogSaved:
                    return Lang.Text("Gradle.Build.Log.FullLogSaved", progress.Line ?? "");
                case GradleBuildProgressKind.BuildTimeout:
                    return Lang.Text("Gradle.Build.Log.BuildTimeout");
                case GradleBuildProgressKind.NoCompatibleJava:
                    return Lang.Text("Gradle.Build.Log.NoCompatibleJava", progress.Value);
                default:
                    // Gradle 输出行种类繁多，统一加前缀标识为工具原始输出
                    return "[gradle] " + (progress.Line ?? string.Empty);
            }
        }
    }
}
