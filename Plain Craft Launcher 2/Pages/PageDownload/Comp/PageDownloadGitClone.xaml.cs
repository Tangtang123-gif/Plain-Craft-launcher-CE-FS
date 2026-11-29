using System;
using System.Windows;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Forms; // 需要用到文件夹选择器

namespace PCL
{
    public partial class PageDownloadGitClone : MyPageRight
    {
        public PageDownloadGitClone()
        {
            InitializeComponent();
           
        }

        // 【功能二】浏览文件夹
        private void BtnBrowsePath_Click(object sender, RoutedEventArgs e)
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

        private async void BtnStartClone_Click(object sender, RoutedEventArgs e)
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
                        /*
                        if (TxtLog is MyTextBox myTextBox && myTextBox.InnerTextBox != null)
                            myTextBox.InnerTextBox.ScrollToEnd();
                        */
                        //临时注释掉，因为该属性不存在
                    });
                });

                if (success)
                {
                    System.Windows.MessageBox.Show("克隆成功！", "提示");

                    // 【功能三】克隆完成后，自动跳转（打开本地文件夹）
                    if (System.IO.Directory.Exists(path))
                    {
                        // 使用 explorer.exe 打开文件夹
                        Process.Start("explorer.exe", $"\"{path}\"");
                    }
                }
            }
            catch (Exception ex)
            {
                TxtLog.Text += $"❌ 发生异常：{ex.Message}\r\n";
            }
            finally
            {
                BtnStartClone.IsEnabled = true;
                BarProgress.Visibility = Visibility.Collapsed;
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