using System;
using System.IO;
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
}