using System;
using System.IO;
using System.Threading.Tasks;
using LibGit2Sharp;

public class GitHelper
{
    /// <summary>
    /// 克隆 Git 仓库
    /// </summary>
    public static async Task<bool> CloneRepositoryAsync(string repoUrl, string localPath, string branch = "master")
    {
        // 如果目标文件夹已存在且不为空，取消克隆防止覆盖
        if (Directory.Exists(localPath) && Directory.EnumerateFileSystemEntries(localPath).GetEnumerator().MoveNext())
        {
            Console.WriteLine("目标文件夹非空，取消克隆。");
            return false;
        }

        try
        {
            await Task.Run(() =>
            {
                // 1. 基础配置，只放 BranchName 和 CheckoutProgress
                var options = new CloneOptions
                {
                    BranchName = branch,
                    OnCheckoutProgress = (path, completedSteps, totalSteps) =>
                    {
                        if (totalSteps > 0)
                        {
                            double percent = (double)completedSteps / totalSteps * 100;
                            Console.WriteLine($"检出进度: {percent:F1}%");
                        }
                    }
                };

                // 2. 直接给已经存在的 FetchOptions 的属性赋值（不要 new FetchOptions！）
                options.FetchOptions.OnTransferProgress = progress =>
                {
                    double receivedMB = progress.ReceivedObjects / 1024.0 / 1024.0;
                    Console.WriteLine($"接收对象中... 已接收: {receivedMB:F2} MB");
                    return true;
                };

                // 3. 执行克隆
                Repository.Clone(repoUrl, localPath, options);
            });

            Console.WriteLine("克隆完成！");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"克隆失败: {ex.Message}");
            return false;
        }
    }
}