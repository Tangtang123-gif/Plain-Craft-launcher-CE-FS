using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using PCL.Core.App;
using PCL.Core.App.Localization;

namespace PCL;

public partial class PageSetupGit
{
    public PageSetupGit()
    {
        InitializeComponent();
        // 从配置加载开关状态；SetChecked 的 user=false 表示程序赋值，不算用户手动操作
        CheckSshEnable.SetChecked(Config.Preference.EnableGitSsh, false);
    }

    // 开关变化 → 写回配置（关着的时候，克隆页会拦截 SSH 地址）
    private void CheckSshEnable_OnChange(object sender, bool user)
    {
        Config.Preference.EnableGitSsh = CheckSshEnable.Checked == true;
    }

    // 【SSH 高阶】一键生成 ed25519 密钥（无口令），公钥自动复制到剪贴板
    // 注意：MyButton 的 Click 事件要求 MouseButtonEventArgs，不能用 RoutedEventArgs！
    private async void BtnKeygen_OnClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            string sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
            Directory.CreateDirectory(sshDir);
            string keyPath = Path.Combine(sshDir, "id_ed25519");
            string pubPath = keyPath + ".pub";

            // 已有密钥就不重新生成，直接复制公钥（避免覆盖用户已登记到平台的旧密钥）
            if (!File.Exists(pubPath))
            {
                var psi = new ProcessStartInfo("ssh-keygen")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add("-t");
                psi.ArgumentList.Add("ed25519");
                psi.ArgumentList.Add("-N");
                psi.ArgumentList.Add(""); // 空口令，克隆时免输入
                psi.ArgumentList.Add("-f");
                psi.ArgumentList.Add(keyPath);
                psi.ArgumentList.Add("-C");
                psi.ArgumentList.Add("PCL-CE-FS");

                using var process = Process.Start(psi)!;
                // 并行排空 stdout / stderr，防止管道缓冲区满导致进程挂起
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                string err = await stderrTask;
                _ = await stdoutTask;
                if (process.ExitCode != 0 || !File.Exists(pubPath))
                    throw new Exception(string.IsNullOrWhiteSpace(err) ? "ssh-keygen 退出码 " + process.ExitCode : err.Trim());
            }

            string publicKey = File.ReadAllText(pubPath).Trim();
            Clipboard.SetText(publicKey);
            System.Windows.MessageBox.Show(
                Lang.Text("Setup.Git.Keygen.Done.Hint", Environment.NewLine + publicKey),
                Lang.Text("Setup.Git.Keygen.Done.Title"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                Lang.Text("Setup.Git.Keygen.Failed", ex.Message),
                Lang.Text("Setup.GitClone.Hint.Title"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // 打开 .ssh 文件夹（没有就先建一个）
    private void BtnOpenSshDir_OnClick(object sender, MouseButtonEventArgs e)
    {
        string sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        Directory.CreateDirectory(sshDir);
        // 用 ArgumentList 传参，自动处理带空格/引号的路径，避免参数注入
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
        psi.ArgumentList.Add(sshDir);
        Process.Start(psi);
    }
}
