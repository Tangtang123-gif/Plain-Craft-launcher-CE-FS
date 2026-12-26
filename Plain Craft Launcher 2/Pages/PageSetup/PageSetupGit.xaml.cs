using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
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

            // 情形一：私钥在、公钥丢了（被删除/移动）→ 从私钥推导公钥，绝不覆盖用户的私钥
            if (File.Exists(keyPath) && !File.Exists(pubPath))
            {
                var derivePsi = new ProcessStartInfo("ssh-keygen")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden, // 彻底防止个别系统上控制台窗口闪烁
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true // 防止交互提示导致挂起
                };
                derivePsi.ArgumentList.Add("-y");
                derivePsi.ArgumentList.Add("-f");
                derivePsi.ArgumentList.Add(keyPath);

                using var deriveProcess = Process.Start(derivePsi);
                if (deriveProcess is null)
                    throw new Exception(Lang.Text("Setup.Git.Keygen.StartFailed"));
                deriveProcess.StandardInput.Close(); // 无口令密钥不会提示；带口令密钥直接失败而不是挂起
                var deriveOutTask = deriveProcess.StandardOutput.ReadToEndAsync();
                var deriveErrTask = deriveProcess.StandardError.ReadToEndAsync();
                await deriveProcess.WaitForExitAsync();
                string derivedKey = (await deriveOutTask).Trim();
                string deriveErr = (await deriveErrTask).Trim();
                if (deriveProcess.ExitCode != 0 || derivedKey.Length == 0)
                    throw new Exception(string.IsNullOrWhiteSpace(deriveErr)
                        ? Lang.Text("Setup.Git.Keygen.ExitCode", deriveProcess.ExitCode)
                        : deriveErr);
                File.WriteAllText(pubPath, derivedKey + Environment.NewLine);
            }
            // 情形二：没有任何密钥 → 生成新的 ed25519 密钥（无口令）
            else if (!File.Exists(keyPath))
            {
                var psi = new ProcessStartInfo("ssh-keygen")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden, // 彻底防止个别系统上控制台窗口闪烁
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true // 防止意外交互提示导致挂起
                };
                psi.ArgumentList.Add("-t");
                psi.ArgumentList.Add("ed25519");
                psi.ArgumentList.Add("-N");
                psi.ArgumentList.Add(""); // 空口令，克隆时免输入
                psi.ArgumentList.Add("-f");
                psi.ArgumentList.Add(keyPath);
                psi.ArgumentList.Add("-C");
                psi.ArgumentList.Add("PCL-CE-FS");

                using var process = Process.Start(psi);
                if (process is null)
                    throw new Exception(Lang.Text("Setup.Git.Keygen.StartFailed"));
                process.StandardInput.Close(); // 不存在旧密钥，正常情况下不会提示
                // 并行排空 stdout / stderr，防止管道缓冲区满导致进程挂起
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                string err = await stderrTask;
                _ = await stdoutTask;
                if (process.ExitCode != 0 || !File.Exists(pubPath))
                    throw new Exception(string.IsNullOrWhiteSpace(err) ? Lang.Text("Setup.Git.Keygen.ExitCode", process.ExitCode) : err.Trim());
            }

            // 【安全】收紧私钥文件 ACL：禁用继承并移除继承规则，仅保留当前用户读写权限（最小权限原则），
            // 防止同机其他用户读取无口令私钥；所有者隐式权利保证不会把自己锁死
            try
            {
                var priv = new FileInfo(keyPath);
                var acl = priv.GetAccessControl();
                acl.SetAccessRuleProtection(true, false);
                acl.SetAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.Read | FileSystemRights.Write, AccessControlType.Allow));
                priv.SetAccessControl(acl);
            }
            catch
            {
                // 个别文件系统（如 FAT32）不支持 ACL：收紧失败不阻断主流程
            }

            string publicKey = File.ReadAllText(pubPath).Trim();
            try
            {
                Clipboard.SetText(publicKey);
            }
            catch
            {
                // 剪贴板可能被其他进程占用（ExternalException）：此时仍展示公钥，让用户手动复制
            }
            ModMain.MyMsgBox(
                Lang.Text("Setup.Git.Keygen.Done.Hint", Environment.NewLine + publicKey),
                Lang.Text("Setup.Git.Keygen.Done.Title"));
        }
        catch (Exception ex)
        {
            ModMain.MyMsgBox(
                Lang.Text("Setup.Git.Keygen.Failed", ex.Message),
                Lang.Text("Setup.GitClone.Hint.Title"),
                isWarn: true);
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
        // 捕获返回值并释放，避免进程句柄泄漏
        using var explorer = Process.Start(psi);
    }
}
