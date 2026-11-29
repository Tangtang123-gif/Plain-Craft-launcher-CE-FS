using System;
using System.Windows;
using System.Windows.Input; // 必须引入这个，为了 MouseButtonEventArgs
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Forms; // 文件夹选择器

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
                dialog.Description = "请选择克隆保存的文件夹路径";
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
            if (!IsGitInstalled())
            {
                var result = System.Windows.MessageBox.Show(
                    "检测到您的电脑未安装 Git 环境！\n\n是否立即跳转到 Git 官方下载页面进行安装？",
                    "环境缺失",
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
                System.Windows.MessageBox.Show("地址或路径不能为空！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 切换 UI 到“运行中”状态
            BtnStartClone.IsEnabled = false;
            BarProgress.Visibility = Visibility.Visible;
            LblLogTitle.Visibility = Visibility.Visible;
            TxtLog.Visibility = Visibility.Visible;
            TxtLog.Text = "准备开始...\r\n";

            try
            {
                bool success = await GitHelper.CloneRepositoryAsync(url, path, (msg) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtLog.Text += msg + "\r\n";
                    });
                });

                if (success)
                {
                    System.Windows.MessageBox.Show("克隆成功！", "提示");

                    // 【功能三】克隆完成后，自动跳转（打开本地文件夹）
                    if (System.IO.Directory.Exists(path))
                    {
                        Process.Start("explorer.exe", $"\"{path}\"");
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
                    TxtLog.Text += "[Git] 尝试通过一种不可能的方式访问 GitHub……失败\r\n";
                    TxtLog.Text += "💡 提示：当前网络可能无法直连 GitHub。建议检查网络连接，或使用合法的网络加速工具（如 Watt Toolkit）后重试。\r\n";
                }
                else if (errorMsg.Contains("is not owned by current user") || errorMsg.Contains("dubious ownership"))
                {
                    TxtLog.Text += "❌ 克隆失败：目标路径的权限过于严格，Git 出于安全考虑拒绝了操作。\r\n";
                    TxtLog.Text += "💡 解决方案：请复制下方命令，以管理员身份打开 CMD 运行，然后再试：\r\n";
                    TxtLog.Text += $"git config --global --add safe.directory \"{path}\"\r\n";
                }
                else
                {
                    TxtLog.Text += $"❌ 发生异常：{errorMsg}\r\n";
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

        // 环境检测辅助方法
        private bool IsGitInstalled()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (Process process = Process.Start(psi))
                {
                    if (process != null)
                    {
                        process.WaitForExit();
                        return process.ExitCode == 0;
                    }
                }
            }
            catch { return false; }
            return false;
        }
    }
}