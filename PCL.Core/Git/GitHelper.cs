using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LibGit2Sharp;
using PCL.Core.App.Localization;

public class GitHelper
{
    /// <summary>
    /// 克隆 Git 仓库
    /// </summary>
    /// <param name="repoUrl">仓库地址</param>
    /// <param name="localPath">保存路径</param>
    /// <param name="onProgress">
    /// 进度回调。回调可能在后台线程触发，因此只传出结构化数据（GitCloneProgress）；
    /// 本地化文本必须由 UI 层在 UI 线程上格式化（Lang.Text 会访问 WPF 资源字典，不能跨线程调用）。
    /// </param>
    /// <param name="branch">分支名（默认 master）</param>
    public static async Task<bool> CloneRepositoryAsync(string repoUrl, string localPath, Action<GitCloneProgress> onProgress, string branch = "master")
    {
        if (Directory.Exists(localPath) && Directory.EnumerateFileSystemEntries(localPath).Any())
        {
            onProgress?.Invoke(new GitCloneProgress(GitCloneProgressKind.FolderNotEmpty));
            return false;
        }

        // 【SSH 高阶】git@ / ssh:// 地址交给 git 命令行处理：
        // libgit2 在 Windows 上配置 SSH 密钥很折腾，而本机 git 自带的 SSH 通道直接复用用户已有的密钥和 known_hosts，最稳
        if (repoUrl.StartsWith("git@") || repoUrl.StartsWith("ssh://"))
            return await CloneViaGitCliAsync(repoUrl, localPath, onProgress);

        try
        {
            await Task.Run(() =>
            {
                var options = new CloneOptions
                {
                    BranchName = branch,
                    OnCheckoutProgress = (path, completedSteps, totalSteps) =>
                    {
                        if (totalSteps > 0)
                        {
                            double percent = (double)completedSteps / totalSteps * 100;
                            onProgress?.Invoke(new GitCloneProgress(GitCloneProgressKind.Checkout, percent));
                        }
                    }
                };

                options.FetchOptions.OnTransferProgress = progress =>
                {
                    double receivedMB = progress.ReceivedObjects / 1024.0 / 1024.0;
                    onProgress?.Invoke(new GitCloneProgress(GitCloneProgressKind.Receiving, receivedMB));
                    return true;
                };

                Repository.Clone(repoUrl, localPath, options);
            });

            onProgress?.Invoke(new GitCloneProgress(GitCloneProgressKind.Done));
            return true;
        }
        catch (Exception ex)
        {
            // 抛出真实的错误信息给 UI（保留原始异常作为 InnerException，不丢失堆栈）
            throw new Exception(ex.Message, ex);
        }
    }

    // 【SSH 高阶】用 git 命令行克隆 SSH 地址，把 git 的输出实时转发给 UI 日志
    private static async Task<bool> CloneViaGitCliAsync(string repoUrl, string localPath, Action<GitCloneProgress> onProgress)
    {
        var psi = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden, // 彻底防止个别系统上控制台窗口闪烁
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("clone");
        psi.ArgumentList.Add("--progress");
        psi.ArgumentList.Add(repoUrl);
        psi.ArgumentList.Add(localPath);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            // git 启动失败（权限不足、被安全软件拦截、文件损坏等）：给出友好的降级提示
            // 注：此处仍在 UI 线程（Start 与抛出均发生在方法首个 await 之前），调用 Lang.Text 安全
            throw new Exception(Lang.Text("Setup.GitClone.GitStartFailed", ex.Message));
        }

        // git 的进度写在 stderr 且用 \r 原地刷新，所以按字符泵出、按 \r/\n 切行转发
        var errorText = new StringBuilder();
        var pump = Task.Run(async () =>
        {
            var buffer = new char[256];
            var line = new StringBuilder();
            var stderr = process.StandardError;
            while (true)
            {
                int read = await stderr.ReadAsync(buffer, 0, buffer.Length);
                if (read <= 0) break;
                errorText.Append(buffer, 0, read);
                for (int i = 0; i < read; i++)
                {
                    if (buffer[i] == '\r' || buffer[i] == '\n')
                    {
                        if (line.Length > 0) { onProgress?.Invoke(new GitCloneProgress(GitCloneProgressKind.Output, line: line.ToString())); line.Clear(); }
                    }
                    else
                    {
                        line.Append(buffer[i]);
                    }
                }
            }
            if (line.Length > 0) onProgress?.Invoke(new GitCloneProgress(GitCloneProgressKind.Output, line: line.ToString()));
        });

        // stdout 不用但必须排空，否则缓冲区满了会卡死进程
        var stdoutDrain = process.StandardOutput.ReadToEndAsync();

        // 进程退出与两个输出流读取必须并行等待：若任一路缓冲区满，进程会先阻塞，
        // 顺序 await WaitForExitAsync 可能永远等不到退出（死锁）
        await Task.WhenAll(process.WaitForExitAsync(), pump, stdoutDrain);

        if (process.ExitCode != 0)
        {
            // 清洗错误信息：\r 统一转 \n，剔除含 % 的进度行与空行，只保留真正的错误内容
            // （保留 fatal:/ERROR: 等原文关键词，页面侧的 GitHub 彩蛋与权限匹配依赖它们）
            string rawError = errorText.ToString();
            string cleanError = string.Join(Environment.NewLine, rawError
                .Replace("\r", "\n")
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.Contains('%')));
            if (cleanError.Length == 0) cleanError = rawError.Trim(); // 兜底：全是进度行时保留原文
            throw new Exception(cleanError); // 交给页面侧统一处理（含 GitHub 连不上的彩蛋匹配）
        }

        onProgress?.Invoke(new GitCloneProgress(GitCloneProgressKind.Done));
        return true;
    }
}
