using System;
using System.Windows;
using System.Threading.Tasks;

namespace PCL
{
    public partial class PageDownloadGitClone : MyPageRight
    {
        public PageDownloadGitClone()
        {
            InitializeComponent();
        }

        // 这里的方法名必须和 XAML 里的 Click="BtnStartClone_Click" 一模一样
        private async void BtnStartClone_Click(object sender, RoutedEventArgs e)
        {
            string url = TxtGitUrl.Text?.Trim();
            string path = TxtLocalPath.Text?.Trim();

            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(path))
            {
                MessageBox.Show("地址或路径不能为空！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 切换 UI 状态
            BtnStartClone.IsEnabled = false;
            BarProgress.Visibility = Visibility.Visible;
            LblLogTitle.Visibility = Visibility.Visible;
            TxtLog.Visibility = Visibility.Visible;
            TxtLog.Text = "准备开始...\r\n";

            try
            {
                // 【核心修改】真正调用 Helper，并把输出文字传回 UI
                // 注意：这里需要你的 GitHelper 已经按照上一版改成了带有 Action<string> 参数的版本
                bool success = await GitHelper.CloneRepositoryAsync(url, path, (msg) =>
                {
                    // 因为 LibGit2Sharp 在子线程跑，必须用 Dispatcher 切回 UI 线程更新文本框
                    Dispatcher.Invoke(() =>
                    {
                        TxtLog.Text += msg + "\r\n";
                    });
                });

                if (success)
                {
                    MessageBox.Show("克隆成功！", "提示");
                }
            }
            catch (Exception ex)
            {
                // 【核心拦截】既然错误抛到了这里，直接在这里做判断！
                Dispatcher.Invoke(() =>
                {
                    if (ex.Message.Contains("not owned by current user") || ex.Message.Contains("dubious ownership"))
                    {
                        TxtLog.Text += "❌ 克隆失败：目标路径的权限过于严格，Git 拒绝了操作。\r\n";
                        TxtLog.Text += "💡 解决方案：请以管理员身份运行 CMD，并输入以下命令：\r\n";
                        TxtLog.Text += "git config --global --add safe.directory \"*\"\r\n";

                        // 如果你写了那个一键修复按钮，让它显示出来
                        // BtnFixPermission.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        TxtLog.Text += $"❌ 发生异常：{ex.Message}\r\n";
                    }
                });
            }
            finally
            {
                // 恢复 UI 状态
                BtnStartClone.IsEnabled = true;
                BarProgress.Visibility = Visibility.Collapsed;
            }
        }
    }
}