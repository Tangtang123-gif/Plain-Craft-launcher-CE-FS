using System;
using System.Diagnostics;
using System.IO;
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
    /// <param name="onProgress">进度回调事件（用来传给 UI）</param>
    /// <param name="branch">分支名（默认 master）</param>
    public static async Task<bool> CloneRepositoryAsync(string repoUrl, string localPath, Action<string> onProgress, string branch = "master")
    {
        if (Directory.Exists(localPath) && Directory.EnumerateFileSystemEntries(localPath).GetEnumerator().MoveNext())
        {
            onProgress?.Invoke(Lang.Text("Setup.GitClone.Log.FolderNotEmpty"));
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
                            onProgress?.Invoke(Lang.Text("Setup.GitClone.Log.CheckoutProgress", percent));
                        }
                    }
                };

                options.FetchOptions.OnTransferProgress = progress =>
                {
                    double receivedMB = progress.ReceivedObjects / 1024.0 / 1024.0;
                    onProgress?.Invoke(Lang.Text("Setup.GitClone.Log.Receiving", receivedMB));
                    return true;
                };

                Repository.Clone(repoUrl, localPath, options);
            });

            onProgress?.Invoke(Lang.Text("Setup.GitClone.Log.Done"));
            return true;
        }
        catch (Exception ex)
        {
            // 抛出真实的错误信息给 UI
            throw new Exception(ex.Message);
        }
    }

    // 【SSH 高阶】用 git 命令行克隆 SSH 地址，把 git 的输出实时转发给 UI 日志
    private static async Task<bool> CloneViaGitCliAsync(string repoUrl, string localPath, Action<string> onProgress)
    {
        var psi = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("clone");
        psi.ArgumentList.Add("--progress");
        psi.ArgumentList.Add(repoUrl);
        psi.ArgumentList.Add(localPath);

        using var process = new Process { StartInfo = psi };
        process.Start();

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
                        if (line.Length > 0) { onProgress?.Invoke(line.ToString()); line.Clear(); }
                    }
                    else
                    {
                        line.Append(buffer[i]);
                    }
                }
            }
            if (line.Length > 0) onProgress?.Invoke(line.ToString());
        });

        // stdout 不用但必须排空，否则缓冲区满了会卡死进程
        var stdoutDrain = process.StandardOutput.ReadToEndAsync();

        await process.WaitForExitAsync();
        await pump;
        await stdoutDrain;

        if (process.ExitCode != 0)
            throw new Exception(errorText.ToString().Trim()); // 交给页面侧统一处理（含 GitHub 连不上的彩蛋匹配）

        onProgress?.Invoke(Lang.Text("Setup.GitClone.Log.Done"));
        return true;
    }
}