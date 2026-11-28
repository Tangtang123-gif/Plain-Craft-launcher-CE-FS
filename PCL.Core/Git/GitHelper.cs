using System;
using System.IO;
using System.Threading.Tasks;
using LibGit2Sharp;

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
            onProgress?.Invoke("目标文件夹非空，取消克隆。");
            return false;
        }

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
                            onProgress?.Invoke($"检出进度: {percent:F1}%");
                        }
                    }
                };

                options.FetchOptions.OnTransferProgress = progress =>
                {
                    double receivedMB = progress.ReceivedObjects / 1024.0 / 1024.0;
                    onProgress?.Invoke($"接收对象中... 已接收: {receivedMB:F2} MB");
                    return true;
                };

                Repository.Clone(repoUrl, localPath, options);
            });

            onProgress?.Invoke("克隆完成！");
            return true;
        }
        // 在你的 GitHelper.cs 里
        catch (Exception ex)
        {
            // 抛出真实的错误信息给 UI
            throw new Exception(ex.Message);
        }
    }
}