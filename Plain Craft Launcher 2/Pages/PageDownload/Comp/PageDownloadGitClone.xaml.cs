using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input; // 必须引入这个，为了 MouseButtonEventArgs

namespace PCL
{
    public partial class PageDownloadGitClone : MyPageRight
    {
        public PageDownloadGitClone()
        {
            InitializeComponent();
        }

        // 克隆进行中标志：供主窗口关闭时提示用
        public static bool IsCloning { get; private set; }

        // 【功能二】浏览文件夹（使用项目封装的 SystemDialogs，现代文件夹选择对话框）
        private void BtnBrowsePath_Click(object sender, MouseButtonEventArgs e)
        {
            var selected = SystemDialogs.SelectFolder(Lang.Text("Setup.GitClone.Window.SelectPath"));
            if (string.IsNullOrEmpty(selected)) return;

            // SelectFolder 返回值以 \ 结尾；去掉末尾分隔符，但不要把盘符根目录 "F:\" 变成 "F:"
            TxtLocalPath.Text = selected.Length > 3 ? selected.TrimEnd(Path.DirectorySeparatorChar) : selected;
        }

        // 【修改点】把 RoutedEventArgs 换成了 PCL 专属的 MouseButtonEventArgs
        private async void BtnStartClone_Click(object sender, MouseButtonEventArgs e)
        {
            
            // 【功能一】无 Git 环境时，自动跳转下载网址
            if (!await IsGitInstalledAsync())
            {
                // 统一使用项目弹窗服务：返回 1 表示确认（跳转下载）
                var result = ModMain.MyMsgBox(
                    Lang.Text("Setup.GitClone.MissingEnv.Hint"),
                    Lang.Text("Setup.GitClone.MissingEnv.Title"),
                    button2: Lang.Text("Common.Action.Cancel"),
                    isWarn: true);

                if (result == 1)
                {
                    try
                    {
                        // 捕获返回值并释放，避免进程句柄泄漏
                        using var browser = Process.Start(new ProcessStartInfo("https://git-scm.com/downloads") { UseShellExecute = true });
                    }
                    catch { /* 忽略浏览器打开失败 */ }
                }
                return; // 拦截后续代码
            }

            string url = TxtGitUrl.Text?.Trim();
            string path = TxtLocalPath.Text?.Trim();

            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(path))
            {
                ModMain.MyMsgBox(Lang.Text("Setup.GitClone.PathEmpty.Hint"), Lang.Text("Setup.GitClone.Hint.Title"), isWarn: true);
                return;
            }

            // 【SSH 高阶】未开启 SSH 功能时，直接弹窗拦截 git@ / ssh:// 地址
            bool isSshUrl = url.StartsWith("git@") || url.StartsWith("ssh://");
            if (isSshUrl && !Config.Preference.EnableGitSsh)
            {
                ModMain.MyMsgBox(
                    Lang.Text("Setup.GitClone.Ssh.Disabled.Hint"),
                    Lang.Text("Setup.GitClone.Ssh.Disabled.Title"),
                    isWarn: true);
                return; // 取消克隆
            }

            // 切换 UI 到“运行中”状态
            BtnStartClone.IsEnabled = false;
            BarProgress.Visibility = Visibility.Visible;
            CardLog.Visibility = Visibility.Visible;
            TxtLog.Text = Lang.Text("Setup.GitClone.RTS") + "\r\n";

            try
            {
                IsCloning = true;
                // 进度回调在后台线程高频触发，用 BeginInvoke 异步排队，避免同步阻塞下载线程
                bool success = await GitHelper.CloneRepositoryAsync(url, path, (progress) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        // 日志缓冲区上限：超过 100KB 时丢弃最早的一半，避免长时间克隆内存无限增长
                        const int LogCap = 100_000;
                        if (TxtLog.Text.Length > LogCap)
                            TxtLog.Text = TxtLog.Text[(TxtLog.Text.Length - LogCap / 2)..];
                        TxtLog.Text += FormatCloneProgress(progress) + "\r\n";
                    }));
                });

                if (success)
                {
                    ModMain.MyMsgBox(Lang.Text("Setup.GitClone.Success"), Lang.Text("Setup.GitClone.Hint.Title"));

                    // 【功能三】克隆完成后，自动跳转（打开本地文件夹）
                    if (System.IO.Directory.Exists(path))
                    {
                        // 用 ArgumentList 传参，自动处理带空格/引号的路径，避免参数注入
                        var explorerInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                        explorerInfo.ArgumentList.Add(path);
                        // 捕获返回值并释放，避免进程句柄泄漏
                        using var explorer = Process.Start(explorerInfo);
                    }
                }
            }
            catch (Exception ex)
            {
                // 线程安全说明：try 块以 await 开头，无论异常发生在被调方法的同步段还是异步段，
                // 都会通过调用方 await 捕获的 WPF SynchronizationContext 派发回来（UI 线程），
                // 因此此处直接更新 UI 控件是安全的，无需 Dispatcher 包装（与 finally 的处理保持一致）
                string errorMsg = ex.Message;
                // 仅截断首个连续 "???" 乱码序列之前的部分，避免误伤正常含问号的错误信息
                int garbledIndex = errorMsg.IndexOf("???", StringComparison.Ordinal);
                if (garbledIndex >= 0) errorMsg = errorMsg[..garbledIndex].Trim();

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
                IsCloning = false;
                // 【核心修复】无论成功还是失败（甚至报错），最后必然执行这里恢复 UI
                // await 之后 continuation 已由 SynchronizationContext 回到 UI 线程，直接更新即可
                BtnStartClone.IsEnabled = true;
                BarProgress.Visibility = Visibility.Collapsed;
            }
        }

        // 把结构化进度格式化为本地化文本。只在 UI 线程（Dispatcher.BeginInvoke 排队后）调用，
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
                    // git CLI 的原始输出行种类繁多，无法逐条本地化，统一加前缀标识为工具原始输出；
                    // git 进度行不含本地路径，远程地址为用户自行输入，无需脱敏
                    return "[git] " + (progress.Line ?? string.Empty);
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
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden // 与其他进程启动保持一致的防闪烁策略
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
            catch (Exception ex)
            {
                ModBase.Log(ex, "Git 环境检测失败");
                return false;
            }
        }
    }
}
