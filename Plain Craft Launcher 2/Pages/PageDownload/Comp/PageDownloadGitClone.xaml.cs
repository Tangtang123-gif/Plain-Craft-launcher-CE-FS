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

            //直接自动匹配就行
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
            TxtLog.Text = "开始连接远程仓库...\r\n";

            try
            {
                // 假装有逻辑
                await Task.Delay(1500);

                TxtLog.Text += "克隆完成！(模拟)\r\n";
                MessageBox.Show("克隆成功！", "提示");
            }
            catch (Exception ex)
            {
                TxtLog.Text += $"出错：{ex.Message}\r\n";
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