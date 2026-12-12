using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Tools;

namespace PCL
{
    public partial class PageSetupGradle
    {
        // 构造器填充下拉框时会触发 SelectionChanged，用这个开关避免把“程序赋值”误当成用户修改
        private bool _isLoad;

        public PageSetupGradle()
        {
            InitializeComponent();

            _FillDefaultCombo();
            _FillJavaComboAsync(); // 异步扫描 JDK，扫描完成后自行恢复选中项
            _RefreshInstalled();

            _isLoad = true;
            ComboDefault.SelectedIndex = _IndexOfVersion(Config.Preference.GradleDefaultVersion);
            _isLoad = false;
            CheckFullLog.SetChecked(Config.Preference.GradleFullLog, false);
            CheckUseMirror.SetChecked(Config.Preference.GradleUseMirror, false);
        }

        // 国内镜像开关 → 写回配置
        private void CheckUseMirror_OnChange(object sender, bool user)
        {
            if (!user) return;
            Config.Preference.GradleUseMirror = CheckUseMirror.Checked == true;
        }

        // 完整日志开关 → 写回配置
        private void CheckFullLog_OnChange(object sender, bool user)
        {
            if (!user) return;
            Config.Preference.GradleFullLog = CheckFullLog.Checked == true;
        }

        // 打开构建日志目录
        private void BtnOpenLog_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                string logDir = Path.Combine(Paths.Data, "GradleBuildLogs");
                Directory.CreateDirectory(logDir);
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                psi.ArgumentList.Add(logDir);
                using var explorer = Process.Start(psi);
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, "[Gradle] 打开构建日志目录失败");
                ModMain.MyMsgBox(Lang.Text("Gradle.Setup.Open.Failed", ex.Message),
                    Lang.Text("Gradle.Setup.Cache.Title"), isWarn: true);
            }
        }

        /// <summary>JDK 下拉框索引 0 固定是“自动”。</summary>
        private int _IndexOfJava(string? home)
        {
            if (string.IsNullOrWhiteSpace(home) || _javaHomes.Count == 0) return 0;
            int index = _javaHomes.FindIndex(h => string.Equals(h, home, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? 0 : index + 1;
        }

        private readonly System.Collections.Generic.List<string> _javaHomes = new();

        /// <summary>
        /// 填充 JDK 下拉框。Gradle 构建时会用这里指定的 JDK 设置 JAVA_HOME，
        /// 默认“自动”会按所选 Gradle 版本挑选兼容的 JDK。
        /// 扫描涉及文件枚举与可能的进程探测，异步执行避免阻塞 UI。
        /// </summary>
        private async void _FillJavaComboAsync()
        {
            ComboJava.Items.Clear();
            ComboJava.Items.Add(new MyComboBoxItem { Content = Lang.Text("Gradle.Setup.JavaHome.Auto") });

            var installations = await JavaDetector.ScanAsync();
            foreach (var java in installations)
            {
                _javaHomes.Add(java.Home);
                ComboJava.Items.Add(new MyComboBoxItem
                {
                    Content = Lang.Text("Gradle.Setup.JavaHome.Item",
                        java.FullVersion ?? java.MajorVersion.ToString(), java.Home),
                    Tag = java.Home
                });
            }

            // 扫描完成后恢复已保存的选择
            _isLoad = true;
            ComboJava.SelectedIndex = _IndexOfJava(Config.Preference.GradleJavaHome);
            _isLoad = false;
        }

        // 构建用 JDK 变化 → 写回配置
        private void ComboJava_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_isLoad) return;
            Config.Preference.GradleJavaHome = ComboJava.SelectedIndex <= 0
                ? ""
                : (ComboJava.SelectedItem as MyComboBoxItem)?.Tag as string ?? "";
        }

        /// <summary>下拉框索引 0 固定是“自动”。</summary>
        private static int _IndexOfVersion(string? version)
        {
            if (string.IsNullOrWhiteSpace(version)) return 0;
            int index = GradleManager.CommonVersions.ToList().IndexOf(version);
            return index < 0 ? 0 : index + 1;
        }

        private void _FillDefaultCombo()
        {
            ComboDefault.Items.Clear();
            ComboDefault.Items.Add(new MyComboBoxItem { Content = Lang.Text("Gradle.Build.Version.Auto") });
            foreach (var version in GradleManager.CommonVersions)
                ComboDefault.Items.Add(new MyComboBoxItem { Content = version, Tag = version });
        }

        private void _RefreshInstalled()
        {
            var installed = GradleManager.GetInstalledVersions();
            ListInstalled.ItemsSource = installed;
            LblEmpty.Visibility = installed.Count == 0 ? System.Windows.Visibility.Visible
                : System.Windows.Visibility.Collapsed;
        }

        // 默认版本变化 → 写回配置
        private void ComboDefault_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_isLoad) return;
            if (ComboDefault.SelectedIndex <= 0)
            {
                Config.Preference.GradleDefaultVersion = "";
                return;
            }

            if (ComboDefault.SelectedItem is MyComboBoxItem item && item.Tag is string version)
                Config.Preference.GradleDefaultVersion = version;
        }

        // 删除某个已下载的版本（释放磁盘空间）
        private void BtnDelete_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not MyButton button || button.Tag is not string version) return;

            if (ModMain.MyMsgBox(Lang.Text("Gradle.Setup.Cache.Delete.Confirm", version),
                    Lang.Text("Gradle.Setup.Cache.Title"), button2: Lang.Text("Common.Action.Cancel"),
                    isWarn: true) != 1)
                return;

            try
            {
                string dir = GradleManager.GetVersionDirectory(version);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                _RefreshInstalled();
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, $"[Gradle] 删除 Gradle {version} 失败");
                ModMain.MyMsgBox(Lang.Text("Gradle.Setup.Cache.Delete.Failed", ex.Message),
                    Lang.Text("Gradle.Setup.Cache.Title"), isWarn: true);
            }
        }

        // 打开 Gradle 缓存目录
        private void BtnOpenCache_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(GradleManager.GradleHome);
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                psi.ArgumentList.Add(GradleManager.GradleHome);
                using var explorer = Process.Start(psi);
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, "[Gradle] 打开 Gradle 缓存目录失败");
                ModMain.MyMsgBox(Lang.Text("Gradle.Setup.Open.Failed", ex.Message),
                    Lang.Text("Gradle.Setup.Cache.Title"), isWarn: true);
            }
        }

        private void BtnRefreshCache_Click(object sender, MouseButtonEventArgs e) => _RefreshInstalled();
    }
}
