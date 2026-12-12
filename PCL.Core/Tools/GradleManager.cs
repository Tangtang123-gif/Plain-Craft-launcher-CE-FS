using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.IO.Net.Http;

namespace PCL.Core.Tools;

/// <summary>
/// Gradle 构建支持：版本对照表、发行包按需下载、以及执行 mod 项目构建。
/// 说明：本类不返回本地化文本，只通过 <see cref="GradleBuildProgress"/> 上报结构化进度，
/// 由 UI 层在 UI 线程完成格式化（后台线程不能访问 WPF 资源字典）。
/// </summary>
public static class GradleManager
{
    /// <summary>腾讯云镜像（国内快），失败时回退官方源。</summary>
    private const string TencentMirror = "https://mirrors.cloud.tencent.com/gradle";

    private const string OfficialSource = "https://services.gradle.org/distributions";

    /// <summary>UI 下拉框里可选的常用 Gradle 版本（由新到旧）。</summary>
    public static IReadOnlyList<string> CommonVersions { get; } =
    [
        "9.8.2", "9.2.1", "9.0.0", "8.14.3", "8.12.1", "8.10.2", "8.8",
        "8.5", "8.4", "8.1.1", "7.6.4", "7.5.1", "7.4.2", "7.2", "6.9.4", "4.10.3"
    ];

    /// <summary>
    /// Minecraft 版本 ↔ Java / Gradle 对照表，用于帮用户快速确定该用哪个 Gradle。
    /// 数据依据官方 MDK 模板（2026-12 核对）：NeoForge MDK 全系 wrapper 为 9.2.1，
    /// Fabric 1.21 示例模组为 9.8.2，Forge 1.20.1（ForgeGradle 6）为 8.1.1 且不支持 Gradle 9。
    /// 另注意：NeoGradle 是已被淘汰的旧构建体系（NeoForge 官方已转向 ModDevGradle），
    /// 其依赖只存在于 maven.neoforged.net，国内网络常无法访问，遇到 NeoGradle 7.x 项目
    /// （gradle.properties 里出现 neogradle_version）构建卡死/失败属于正常现象，建议迁移到 ModDevGradle。
    /// </summary>
    public static IReadOnlyList<McGradleMapping> VersionTable { get; } =
    [
        new("1.21.9",       "21", "9.2.1",  "NeoForge 21.9"),
        new("1.21.8",       "21", "9.2.1",  "NeoForge 21.8"),
        new("1.21.5",       "21", "9.2.1",  "NeoForge 21.5"),
        new("1.21.4",       "21", "9.2.1",  "NeoForge 21.4"),
        new("1.21.1",       "21", "9.2.1",  "NeoForge 21.1"),
        new("NeoGradle 7",  "21", "8.8",    "旧体系（已淘汰，建议迁移 ModDevGradle）"),
        new("1.21",         "21", "9.2.1",  "NeoForge 21.0"),
        new("1.20.6",       "21", "9.2.1",  "NeoForge 20.6"),
        new("1.20.4",       "17", "9.2.1",  "NeoForge 20.4"),
        new("1.20.1",       "17", "8.1.1",  "Forge 47.x"),
        new("1.19.4",       "17", "7.6.4",  "Forge 45.x"),
        new("1.19.2",       "17", "7.5.1",  "Forge 43.x"),
        new("1.18.2",       "17", "7.4.2",  "Forge 40.x"),
        new("1.17.1",       "16", "7.2",    "Forge 37.x"),
        new("1.16.5",       "8",  "7.2",    "Forge 36.x"),
        new("1.12.2",       "8",  "4.10.3", "Forge 14.x"),
        new("Fabric 1.21+", "21", "9.8.2",  "Fabric Loom")
    ];

    /// <summary>Gradle 发行包缓存目录（位于可随时重新下载的共享本地数据目录下）。</summary>
    public static string GradleHome => Path.Combine(Paths.SharedLocalData, "GradleCache");

    /// <summary>指定版本的解压目录。</summary>
    public static string GetVersionDirectory(string version) =>
        Path.Combine(GradleHome, $"gradle-{version}");

    /// <summary>该版本是否已下载并解压完成。</summary>
    public static bool IsInstalled(string version) => GetGradleExecutable(version) is not null;

    /// <summary>已下载的版本列表。</summary>
    public static IReadOnlyList<string> GetInstalledVersions()
    {
        try
        {
            if (!Directory.Exists(GradleHome)) return [];
            return Directory.EnumerateDirectories(GradleHome, "gradle-*")
                .Select(d => Path.GetFileName(d)["gradle-".Length..])
                .OrderByDescending(v => Version.TryParse(v, out var ver) ? ver : new Version(0, 0))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// 取得该版本可执行的 gradle 启动脚本路径（Windows 为 gradle.bat），未安装则返回 null。
    /// </summary>
    public static string? GetGradleExecutable(string version)
    {
        try
        {
            string bat = Path.Combine(GetVersionDirectory(version), "bin", "gradle.bat");
            return File.Exists(bat) ? bat : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 按需安装指定 Gradle 版本：已安装直接返回，否则下载 + 解压。失败抛异常。
    /// </summary>
    public static async Task EnsureInstalledAsync(string version,
        Action<GradleBuildProgress>? onProgress = null, CancellationToken ct = default)
    {
        if (IsInstalled(version)) return;

        Directory.CreateDirectory(GradleHome);
        string zipPath = Path.Combine(GradleHome, $"gradle-{version}-bin.zip");
        string fileName = $"gradle-{version}-bin.zip";

        onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.DownloadStart, version: version));

        // 腾讯镜像优先，失败回退官方源
        var sources = new[] { $"{TencentMirror}/{fileName}", $"{OfficialSource}/{fileName}" };
        Exception? lastError = null;
        foreach (var url in sources)
        {
            try
            {
                await _DownloadAsync(url, zipPath, onProgress, ct);
                lastError = null;
                break;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        if (lastError is not null)
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { /* 忽略 */ }
            throw new GradleException("Gradle.Build.Err.Download", lastError.Message);
        }

        onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.DownloadDone, version: version));

        // 解压到临时目录再改名，避免中断留下半个可用目录被当成已安装
        string target = GetVersionDirectory(version);
        string staging = target + ".tmp";
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            await Task.Run(() => _ExtractZip(zipPath, staging, onProgress, ct), ct);

            // Gradle 发行包内自带一层 gradle-X/ 根目录，必须把它提到正式位置，
            // 否则 bin/gradle.bat 会多套一层，导致“已安装”校验失败
            string inner = Path.Combine(staging, $"gradle-{version}");
            if (Directory.Exists(inner))
            {
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(inner, target);
            }
            else
            {
                // 兜底：结构不符合预期时整体移动
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(staging, target);
            }
        }
        finally
        {
            if (Directory.Exists(staging)) { try { Directory.Delete(staging, true); } catch { /* 忽略 */ } }
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { /* 忽略 */ }
        }

        if (!IsInstalled(version))
            throw new GradleException("Gradle.Build.Err.ExtractNoBat", target);
    }

    /// <summary>
    /// 在指定项目目录执行 Gradle 构建。
    /// </summary>
    /// <param name="projectDir">项目根目录（含 build.gradle / settings.gradle）。</param>
    /// <param name="gradleVersion">
    /// 指定使用的 Gradle 版本；传 null 表示“自动”：优先项目自带的 gradlew，其次是系统 PATH 中的 gradle。
    /// </param>
    /// <param name="onProgress">结构化进度回调（可能在后台线程触发）。</param>
    /// <returns>构建是否成功。</returns>
    public static async Task<bool> BuildAsync(string projectDir, string? gradleVersion,
        Action<GradleBuildProgress>? onProgress = null, CancellationToken ct = default)
    {
        // 1. 基本校验
        if (!Directory.Exists(projectDir))
            throw new DirectoryNotFoundException(projectDir);

        bool hasWrapper = File.Exists(Path.Combine(projectDir, "gradlew.bat")) ||
                          File.Exists(Path.Combine(projectDir, "gradlew"));
        bool hasScript = File.Exists(Path.Combine(projectDir, "build.gradle")) ||
                         File.Exists(Path.Combine(projectDir, "build.gradle.kts")) ||
                         File.Exists(Path.Combine(projectDir, "settings.gradle")) ||
                         File.Exists(Path.Combine(projectDir, "settings.gradle.kts"));
        if (!hasScript)
        {
            onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.MissingBuildScript));
            return false;
        }

        // 2. 决定用哪个 gradle 命令
        string command;
        string? effectiveVersion = gradleVersion;
        if (!string.IsNullOrWhiteSpace(gradleVersion))
        {
            // 用户指定了版本：确保已安装，然后用缓存里的那份
            await EnsureInstalledAsync(gradleVersion, onProgress, ct);
            command = GetGradleExecutable(gradleVersion)
                      ?? throw new GradleException("Gradle.Build.Err.NoExecutable", gradleVersion);
        }
        else if (hasWrapper)
        {
            command = Path.Combine(projectDir, "gradlew.bat");
            // 读出项目 wrapper 想要的实际版本
            effectiveVersion = _ReadWrapperVersion(projectDir);

            // 优先用启动器自己的镜像下载同名版本，绕开项目 wrapper 里可能失效的下载地址。
            // 常见情况：wrapper 指向的国内镜像缺少该版本（如阿里云缺 9.2.1）→ FileNotFoundException。
            if (!string.IsNullOrWhiteSpace(effectiveVersion))
            {
                if (!IsInstalled(effectiveVersion))
                {
                    try
                    {
                        await EnsureInstalledAsync(effectiveVersion, onProgress, ct);
                    }
                    catch
                    {
                        // 下载失败就退回项目自带的 gradlew（它自己的镜像也许能通）
                    }
                }

                string? cached = GetGradleExecutable(effectiveVersion);
                if (cached is not null)
                {
                    command = cached;
                    onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.WrapperBypass,
                        version: effectiveVersion));
                }
            }
        }
        else
        {
            // 自动模式且项目没有 wrapper：必须依赖系统 PATH 里的 gradle
            if (!_HasSystemGradle())
            {
                onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.MissingGradle));
                return false;
            }

            command = "gradle";
        }

        // 3. 挑选与目标 Gradle 兼容的 JDK
        //    Gradle 构建时优先读 JAVA_HOME，若它指向过新的 JDK（如 Gradle 8.12 + JDK 25），
        //    会以 "Unsupported class file major version" 这类晦涩错误失败，所以这里主动选一个兼容的
        var java = await JavaDetector.SelectCompatibleAsync(effectiveVersion, Config.Preference.GradleJavaHome);
        if (java is null)
        {
            onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.NoCompatibleJava,
                value: JavaDetector.GetMaxJavaMajor(effectiveVersion)));
            return false;
        }

        onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.JavaSelected,
            line: java.Home, version: java.FullVersion ?? java.MajorVersion.ToString()));

        onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.BuildStart, line: command));
        return await _RunBuildAsync(projectDir, command, java.Home, onProgress, ct);
    }

    #region 内部实现

    /// <summary>
    /// UTF-8 无 BOM。写入 .gradle / .properties / .xml 等会被外部工具解析的文本时必须用它：
    /// .NET 的 <see cref="Encoding.UTF8"/> 默认带 BOM，Groovy/Java 解析时会报
    /// `Unexpected character: '\ufeff'` 之类的错误。
    /// </summary>
    private static readonly UTF8Encoding _Utf8NoBom = new(false);

    /// <summary>
    /// 国内镜像 init 脚本：把所有 Maven 仓库的查找前置到国内镜像。
    /// 用 addFirst 插到仓库列表最前面，原仓库作为兜底保留。
    /// </summary>
    private const string _MirrorInitScript = """
allprojects {
    buildscript {
        repositories {
            maven { url 'https://maven.aliyun.com/repository/public' }
            maven { url 'https://maven.aliyun.com/repository/gradle-plugin' }
            maven { url 'https://mirrors.huaweicloud.com/repository/maven/' }
        }
    }
    repositories {
        maven { url 'https://maven.aliyun.com/repository/public' }
        maven { url 'https://maven.aliyun.com/repository/central' }
        maven { url 'https://mirrors.huaweicloud.com/repository/maven/' }
    }
}
settingsEvaluated { settings ->
    settings.pluginManagement {
        repositories {
            maven { url 'https://maven.aliyun.com/repository/gradle-plugin' }
            maven { url 'https://mirrors.huaweicloud.com/repository/maven/' }
        }
    }
}
""";

    /// <summary>从项目 wrapper 配置里读出它实际使用的 Gradle 版本（读不到返回 null）。</summary>
    private static string? _ReadWrapperVersion(string projectDir)
    {
        try
        {
            string prop = Path.Combine(projectDir, "gradle", "wrapper", "gradle-wrapper.properties");
            if (!File.Exists(prop)) return null;
            foreach (var line in File.ReadAllLines(prop))
            {
                // 形如 distributionUrl=...gradle-8.5-bin.zip
                var match = Regex.Match(line, @"gradle-(\d+(?:\.\d+)+)-(?:bin|all)\.zip", RegexOptions.IgnoreCase);
                if (match.Success) return match.Groups[1].Value;
            }
        }
        catch
        {
            // 解析失败不影响构建
        }

        return null;
    }

    /// <summary>系统 PATH 中是否存在 gradle 启动脚本。</summary>
    private static bool _HasSystemGradle()
    {
        try
        {
            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathVar.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                if (File.Exists(Path.Combine(dir, "gradle.bat")) || File.Exists(Path.Combine(dir, "gradle.cmd")))
                    return true;
            }
        }
        catch
        {
            // 忽略
        }

        return false;
    }

    private static async Task _DownloadAsync(string url, string destPath,
        Action<GradleBuildProgress>? onProgress, CancellationToken ct)
    {
        // 必须用 ResponseHeadersRead：Gradle 发行包有上百 MB，
        // 默认的 ResponseContentRead 会先把整个响应缓冲进内存才返回，既慢又可能撑爆内存
        using var response = await HttpRequest.Create(url)
            .SendAsync(httpCompletionOption: HttpCompletionOption.ResponseHeadersRead, cancellationToken: ct);
        response.EnsureSuccessStatusCode();

        long total = response.Content.Headers.ContentLength ?? -1;
        await using var httpStream = await response.Content.ReadAsStreamAsync(ct);
        await using var fileStream = File.Create(destPath);

        var buffer = new byte[81920];
        long received = 0;
        double lastReported = -1;
        int read;
        while ((read = await httpStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            // 有 Content-Length 报百分比，否则报已下载的 MB 数（Value 为负数表示“按 MB 显示”）
            double current = total > 0 ? received * 100d / total : -(received / 1024d / 1024d);
            // 节流：变化不足 1 才跳过，避免百 MB 下载刷屏并拖慢 UI
            if (lastReported >= 0 && Math.Abs(current - lastReported) < 1) continue;
            lastReported = current;
            onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.Download, current));
        }
    }

    private static void _ExtractZip(string zipPath, string destDir,
        Action<GradleBuildProgress>? onProgress, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        string destRoot = Path.GetFullPath(destDir);
        using var archive = ZipFile.OpenRead(zipPath);
        int total = archive.Entries.Count;
        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            var entry = archive.Entries[i];
            if (string.IsNullOrEmpty(entry.Name)) continue; // 目录项，解压文件时会自动建

            // zip-slip 防护：确保解压目标仍在目标目录内（带分隔符比较，防止 ..xxx 落到同前缀兄弟目录）
            string destPath = Path.GetFullPath(Path.Combine(destRoot, entry.FullName));
            if (!destPath.StartsWith(destRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;

            string? parentDir = Path.GetDirectoryName(destPath);
            if (parentDir is null) continue;
            Directory.CreateDirectory(parentDir);
            entry.ExtractToFile(destPath, true);

            if (total > 0 && i % 40 == 0)
                onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.Extract,
                    i * 100d / total));
        }

        onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.Extract, 100d));
        onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.ExtractDone));
    }

    private static async Task<bool> _RunBuildAsync(string projectDir, string command, string javaHome,
        Action<GradleBuildProgress>? onProgress, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("cmd.exe")
        {
            WorkingDirectory = projectDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // 显式指定 JAVA_HOME 与 PATH：否则 Gradle 会读到系统里可能不兼容的 JDK
        psi.Environment["JAVA_HOME"] = javaHome;
        string oldPath = psi.Environment.TryGetValue("PATH", out var existingPath) && !string.IsNullOrEmpty(existingPath)
            ? existingPath
            : Environment.GetEnvironmentVariable("PATH") ?? "";
        psi.Environment["PATH"] = Path.Combine(javaHome, "bin") + Path.PathSeparator + oldPath;

        // cmd /c "<gradle 命令>" -D超时参数 [--init-script 镜像脚本] build --console=plain --stacktrace
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add(command);
        // 网络慢时给足时间：连接 30s、读 5min，避免首次构建下载依赖被误判失败
        psi.ArgumentList.Add("-Dorg.gradle.internal.http.connectionTimeout=30000");
        psi.ArgumentList.Add("-Dorg.gradle.internal.http.socketTimeout=300000");

        // 国内镜像：maven.neoforged.net 等源在国内常解析异常/不可达，
        // 注入一份 init 脚本把仓库地址前置替换为可用的国内镜像
        string? mirrorScript = null;
        if (Config.Preference.GradleUseMirror)
        {
            try
            {
                // 必须是 UTF-8 无 BOM：Groovy 解析 init 脚本时会把 BOM 当成非法字符，
                // 报 `Unexpected character: '\ufeff'`；Encoding.UTF8 默认是带 BOM 的
                mirrorScript = Path.Combine(Paths.Temp, "gradle-mirror-init.gradle");
                File.WriteAllText(mirrorScript, _MirrorInitScript, _Utf8NoBom);
                psi.ArgumentList.Add("--init-script");
                psi.ArgumentList.Add(mirrorScript);
            }
            catch
            {
                mirrorScript = null; // 写脚本失败则不加镜像，按原样构建
            }
        }

        psi.ArgumentList.Add("build");
        psi.ArgumentList.Add("--console=plain");
        psi.ArgumentList.Add("--stacktrace");

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new GradleException("Gradle.Build.Err.StartFailed", ex.Message);
        }

        // 取消时杀掉整个子进程树（gradle 会派生 java 子进程），否则构建无法真正中断
        using var cancelRegistration = ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch { /* 进程可能已退出 */ }
        });

        const int logCap = 4 * 1024 * 1024; // 单个流最多保留 4MB，防止内存失控
        var stdoutLog = new StringBuilder();
        var stderrLog = new StringBuilder();
        long lastOutputTicks = DateTime.UtcNow.Ticks; // 最近一次收到输出的时间（心跳/超时用）

        // 两个流各起一个泵：stdout 与 stderr 分开收集（Gradle 的报错多数走 stderr，只收 stdout 会漏）
        Task Pump(StreamReader reader, bool isError) => Task.Run(async () =>
        {
            var target = isError ? stderrLog : stdoutLog;
            var buffer = new char[512];
            var line = new StringBuilder();
            void Flush()
            {
                if (line.Length == 0) return;
                string text = line.ToString();
                if (target.Length < logCap) target.AppendLine(text);
                onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.Output, line: text));
                line.Clear();
            }
            while (true)
            {
                int read = await reader.ReadAsync(buffer, ct);
                if (read <= 0) break;
                Interlocked.Exchange(ref lastOutputTicks, DateTime.UtcNow.Ticks);
                for (int i = 0; i < read; i++)
                {
                    char c = buffer[i];
                    if (c == '\r' || c == '\n') Flush();
                    else line.Append(c);
                }
            }
            Flush();
        }, ct);

        var stdoutPump = Pump(process.StandardOutput, false);
        var stderrPump = Pump(process.StandardError, true);

        // 心跳 + 静默超时：长时间无输出（如下载依赖、反编译）时定期提示；
        // 超过 15 分钟没有任何输出则判定为“构建超时”（与普通构建失败区分开）并停止
        const int silenceTimeoutSeconds = 15 * 60;
        var buildStart = DateTime.UtcNow;
        var lastHeartbeat = DateTime.MinValue;
        var timedOut = false;
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = Task.Run(async () =>
        {
            try
            {
                while (!heartbeatCts.IsCancellationRequested)
                {
                    await Task.Delay(5000, heartbeatCts.Token).ConfigureAwait(false);
                    if (process.HasExited) break;
                    var now = DateTime.UtcNow;
                    var silence = now - new DateTime(Interlocked.Read(ref lastOutputTicks));
                    if (silence.TotalSeconds >= silenceTimeoutSeconds)
                    {
                        timedOut = true;
                        try { process.Kill(entireProcessTree: true); } catch { /* 进程可能已退出 */ }
                        break;
                    }
                    if (silence.TotalSeconds < 15) continue;
                    if ((now - lastHeartbeat).TotalSeconds < 15) continue;
                    lastHeartbeat = now;
                    onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.Heartbeat,
                        value: (now - buildStart).TotalSeconds));
                }
            }
            catch (OperationCanceledException)
            {
                // 构建结束后的正常退出
            }
        });

        // 进程退出与两个流读取必须并行等待，否则缓冲区满会导致死锁
        await Task.WhenAll(process.WaitForExitAsync(ct), stdoutPump, stderrPump).ConfigureAwait(false);

        heartbeatCts.Cancel();
        try { await heartbeat.ConfigureAwait(false); } catch (OperationCanceledException) { /* 忽略 */ }

        string stdoutText = stdoutLog.ToString();
        string stderrText = stderrLog.ToString();

        // 完整日志落盘（设置里手动开启；默认关闭，仅保留失败摘要）
        if (Config.Preference.GradleFullLog)
        {
            try
            {
                string logDir = Path.Combine(Paths.Data, "GradleBuildLogs");
                Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, $"gradle-build-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                var full = new StringBuilder();
                full.AppendLine($"[Gradle 构建日志] {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                full.AppendLine($"[项目] {projectDir}");
                full.AppendLine($"[命令] {command}");
                full.AppendLine($"[JDK] {javaHome}");
                full.AppendLine($"[结果] {(timedOut ? "超时终止" : "退出码 " + process.ExitCode)}");
                full.AppendLine();
                full.AppendLine("========== STDOUT ==========");
                full.AppendLine(stdoutText);
                full.AppendLine();
                full.AppendLine("========== STDERR ==========");
                full.AppendLine(stderrText);
                File.WriteAllText(logPath, full.ToString(), _Utf8NoBom);
                onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.FullLogSaved, line: logPath));
            }
            catch
            {
                // 写日志失败不影响构建结果
            }
        }

        if (timedOut)
        {
            onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.BuildTimeout));
            return false;
        }

        if (process.ExitCode == 0)
        {
            onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.BuildSuccess));
            return true;
        }

        string summary = _ExtractFailureSummary(stdoutText, stderrText);
        onProgress?.Invoke(new GradleBuildProgress(GradleBuildProgressKind.BuildFailed, line: summary));
        return false;
    }

    /// <summary>
    /// 从构建输出中提取真正的失败原因：优先截取 "What went wrong" 段（含首条 Caused by），
    /// 而不是按行数取调用栈尾巴——真正的根因往往在中间。
    /// </summary>
    private static string _ExtractFailureSummary(string stdoutText, string stderrText)
    {
        var lines = (stdoutText + "\n" + stderrText)
            .Replace("\r", "\n")
            .Split('\n')
            .Select(l => l.TrimEnd())
            .Where(l => l.Length > 0)
            .ToList();
        if (lines.Count == 0) return "";

        static string Join(IEnumerable<string> src) => string.Join(Environment.NewLine, src);

        // 1) 关键词截取：* What went wrong: …… 直到 * Try: / BUILD FAILED
        int start = lines.FindIndex(l => l.Contains("What went wrong", StringComparison.OrdinalIgnoreCase));
        if (start >= 0)
        {
            int end = lines.FindIndex(start + 1, l =>
                l.Contains("BUILD FAILED", StringComparison.OrdinalIgnoreCase) ||
                l.TrimStart().StartsWith("* Try:", StringComparison.OrdinalIgnoreCase));
            if (end < 0) end = Math.Min(lines.Count, start + 40);

            var block = lines.Skip(start).Take(end - start).ToList();

            // 首条 Caused by 若不在截取段内，单独补上（连同后续几行调用信息）
            if (!block.Any(l => l.Contains("Caused by:", StringComparison.OrdinalIgnoreCase)))
            {
                int caused = lines.FindIndex(l => l.Contains("Caused by:", StringComparison.OrdinalIgnoreCase));
                if (caused >= 0)
                {
                    block.Add("");
                    block.AddRange(lines.Skip(caused).Take(8));
                }
            }

            return _TruncateSummary(Join(block));
        }

        // 2) 没有 What went wrong 时：关键行（FAILURE / Caused by / Exception / error）+ 清洗后的尾部
        var picked = lines.Where(l =>
                l.StartsWith("FAILURE:", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("Caused by:", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("error:", StringComparison.OrdinalIgnoreCase))
            .Take(12);
        var tail = lines.Where(l => !l.StartsWith("> Task", StringComparison.OrdinalIgnoreCase)).TakeLast(8);
        return _TruncateSummary(Join(picked.Concat(new[] { "" }).Concat(tail)));
    }

    private static string _TruncateSummary(string text)
    {
        const int maxLength = 4000;
        return text.Length <= maxLength
            ? text
            : text[..maxLength] + Environment.NewLine + "……（摘要过长已截断，可在设置中开启完整日志）";
    }

    #endregion
}

/// <summary>Minecraft 版本与 Java / Gradle / 加载器的对照关系。</summary>
public sealed class McGradleMapping
{
    public McGradleMapping(string mcVersion, string javaVersion, string gradleVersion, string loader)
    {
        McVersion = mcVersion;
        JavaVersion = javaVersion;
        GradleVersion = gradleVersion;
        Loader = loader;
    }

    /// <summary>Minecraft 版本。</summary>
    public string McVersion { get; }

    /// <summary>需要的 JDK 大版本。</summary>
    public string JavaVersion { get; }

    /// <summary>推荐的 Gradle 版本。</summary>
    public string GradleVersion { get; }

    /// <summary>常见的模组加载器版本。</summary>
    public string Loader { get; }
}
