using PCL.Core.App;
using PCL.Core.App.Localization;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms; // 文件夹选择器
using System.Windows.Input; // 必须引入这个，为了 MouseButtonEventArgs

namespace PCL
{
    public partial class PageDownloadGitClone : MyPageRight
    {
        public PageDownloadGitClone()
        {
            InitializeComponent();
        }

        // 【功能二】浏览文件夹
        private void BtnBrowsePath_Click(object sender, MouseButtonEventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = Lang.Text("Setup.GitClone.Window.SelectPath");
                dialog.ShowNewFolderButton = true;

                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    TxtLocalPath.Text = dialog.SelectedPath;
                }
            }
        }

        // 【修改点】把 RoutedEventArgs 换成了 PCL 专属的 MouseButtonEventArgs
        private async void BtnStartClone_Click(object sender, MouseButtonEventArgs e)
        {
            
            // 【功能一】无 Git 环境时，自动跳转下载网址
            if (!await IsGitInstalledAsync())
            {
                var result = System.Windows.MessageBox.Show(
                    Lang.Text("Setup.GitClone.MissingEnv.Hint"),
                    Lang.Text("Setup.GitClone.MissingEnv.Title"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("https://git-scm.com/downloads") { UseShellExecute = true });
                    }
                    catch { /* 忽略浏览器打开失败 */ }
                }
                return; // 拦截后续代码
            }

            string url = TxtGitUrl.Text?.Trim();
            string path = TxtLocalPath.Text?.Trim();

            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(path))
            {
                System.Windows.MessageBox.Show(Lang.Text("Setup.GitClone.PathEmpty.Hint"), Lang.Text("Setup.GitClone.Hint.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 【SSH 高阶】未开启 SSH 功能时，直接弹窗拦截 git@ / ssh:// 地址
            bool isSshUrl = url.StartsWith("git@") || url.StartsWith("ssh://");
            if (isSshUrl && !Config.Preference.EnableGitSsh)
            {
                System.Windows.MessageBox.Show(
                    Lang.Text("Setup.GitClone.Ssh.Disabled.Hint"),
                    Lang.Text("Setup.GitClone.Ssh.Disabled.Title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return; // 取消克隆
            }

            // 切换 UI 到“运行中”状态
            BtnStartClone.IsEnabled = false;
            BarProgress.Visibility = Visibility.Visible;
            CardLog.Visibility = Visibility.Visible;
            TxtLog.Text = Lang.Text("Setup.GitClone.RTS") + "\r\n";

            try
            {
                bool success = await GitHelper.CloneRepositoryAsync(url, path, (progress) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtLog.Text += FormatCloneProgress(progress) + "\r\n";
                    });
                });

                if (success)
                {
                    System.Windows.MessageBox.Show(Lang.Text("Setup.GitClone.Success"), Lang.Text("Setup.GitClone.Hint.Title"), MessageBoxButton.OK, MessageBoxImage.Information);

                    // 【功能三】克隆完成后，自动跳转（打开本地文件夹）
                    if (System.IO.Directory.Exists(path))
                    {
                        // 用 ArgumentList 传参，自动处理带空格/引号的路径，避免参数注入
                        var explorerInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                        explorerInfo.ArgumentList.Add(path);
                        Process.Start(explorerInfo);
                    }
                }
            }
            catch (Exception ex)
            {
                string errorMsg = ex.Message;
                if (errorMsg.Contains("???"))
                {
                    errorMsg = errorMsg.Split('?')[0].Trim();
                }

                // 【核心修改】极其宽泛的匹配逻辑，只要连不上就触发彩蛋
                if (url.Contains("github.com") &&
                    (errorMsg.Contains("github") || errorMsg.Contains("resolve") || errorMsg.Contains("connect") || errorMsg.Contains("timed out")))
                {
                    TxtLog.Text += Lang.Text("Setup.GitClone.Egg") + "\r\n";
                    TxtLog.Text += Lang.Text("Setup.GitClone.Egg.Solution") + "\r\n";
                }
                else if (errorMsg.Contains("is not owned by current user") || errorMsg.Contains("dubious ownership"))
                {
                    TxtLog.Text += Lang.Text("Setup.GitClone.PerError1") + "\r\n";
                    TxtLog.Text += Lang.Text("Setup.GitClone.PerError.Solution") + "\r\n";
                    TxtLog.Text += Lang.Text("Setup.GitClone.PerError.Solution.Command", path) + "\r\n";
                }
                else
                {
                    TxtLog.Text += Lang.Text("Setup.GitClone.Failed", errorMsg) + "\r\n";
                }
            }
            finally
            {
                // 【核心修复】无论成功还是失败（甚至报错），最后必然执行这里恢复 UI
                Dispatcher.Invoke(() =>
                {
                    BtnStartClone.IsEnabled = true;
                    BarProgress.Visibility = Visibility.Collapsed;
                });
            }
        }

        // 把结构化进度格式化为本地化文本。只在 UI 线程（Dispatcher.Invoke 内）调用，
        // 避免 Lang.Text 在后台线程访问 WPF 资源字典导致异常。
        private static string FormatCloneProgress(GitCloneProgress progress)
        {
            switch (progress.Kind)
            {
                case GitCloneProgressKind.FolderNotEmpty:
                    return Lang.Text("Setup.GitClone.Log.FolderNotEmpty");
                case GitCloneProgressKind.Checkout:
                    return Lang.Text("Setup.GitClone.Log.CheckoutProgress", progress.Value);
                case GitCloneProgressKind.Receiving:
                    return Lang.Text("Setup.GitClone.Log.Receiving", progress.Value);
                case GitCloneProgressKind.Done:
                    return Lang.Text("Setup.GitClone.Log.Done");
                default:
                    return progress.Line ?? string.Empty;
            }
        }

        // 环境检测辅助方法（异步，避免阻塞 UI 线程；同时排空输出流防止管道缓冲区满导致挂起）
        private async Task<bool> IsGitInstalledAsync()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var process = Process.Start(psi);
                if (process is null) return false;

                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                await stdoutTask;
                await stderrTask;
                return process.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
/* 如何使用语言文件？
 * 1. 在语言文件（zh-CN.xaml）中添加键值：
 *    <sys:String x:Key="(Setup.GitClone.Egg)">(检测到无法连接 GitHub，可能是网络问题。)</sys:String>（把用括号括起来的改成你自己的）
 * 2. .xaml 固定文本用 DynamicResource（语言切换时实时刷新）：
 *    <TextBlock Text="{DynamicResource Setup.GitClone.SavePath}" />
 * 3. C# 动态文本用 Lang.Text（取的是调用那一刻的译文）：
 *    Log("[克隆] " + Lang.Text("Setup.GitClone.Egg"))
 *    ⚠ 拼接的 + 号必须写在 Lang.Text() 外面，写在里面会去找不存在的键！
 * 4. 需要嵌动态内容时：译文写 {0}（可带格式如 {0:F1}），C# 调用带参重载 Lang.Text("键", 变量)
 */