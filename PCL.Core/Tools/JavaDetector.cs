using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PCL.Core.Tools;

/// <summary>
/// 本机的一个 JDK 安装。
/// </summary>
public sealed class JavaInstallation
{
    public JavaInstallation(string home, int majorVersion, string? fullVersion)
    {
        Home = home;
        MajorVersion = majorVersion;
        FullVersion = fullVersion;
    }

    /// <summary>JDK 根目录（含 bin\java.exe）。</summary>
    public string Home { get; }

    /// <summary>主版本号（8、17、21、25 ...）。</summary>
    public int MajorVersion { get; }

    /// <summary>完整版本号文本，如 21.0.7。</summary>
    public string? FullVersion { get; }
}

/// <summary>
/// JDK 探测与 Gradle 兼容性选择。
///
/// 背景：Gradle 只支持到某个 JDK 上限（例如 Gradle 8.12 最高支持 JDK 23），
/// 而构建时 Gradle 优先读取 JAVA_HOME 环境变量。若用户的 JAVA_HOME 指向过新的 JDK，
/// 构建会以 "Unsupported class file major version NNN" 这类晦涩错误失败。
/// 这里负责扫描本机 JDK，并挑选与目标 Gradle 版本兼容的那个。
/// </summary>
public static class JavaDetector
{
    /// <summary>
    /// 指定 Gradle 版本支持的最高 JDK 主版本。
    /// 依据 Gradle 官方兼容性说明；未知版本按较宽松的上限处理。
    /// </summary>
    public static int GetMaxJavaMajor(string? gradleVersion)
    {
        if (string.IsNullOrWhiteSpace(gradleVersion) || !Version.TryParse(gradleVersion, out var v))
            return 23; // 未知 → 按当前最新 Gradle 的上限
        return v >= new Version(9, 0) ? 25
            : v >= new Version(8, 12) ? 23
            : v >= new Version(8, 10) ? 22
            : v >= new Version(8, 5) ? 21
            : v >= new Version(8, 2) ? 20
            : v >= new Version(7, 6) ? 19
            : v >= new Version(7, 5) ? 18
            : v >= new Version(7, 3) ? 17
            : v >= new Version(7, 0) ? 16
            : v >= new Version(6, 7) ? 15
            : v >= new Version(5, 0) ? 12
            : v >= new Version(4, 10) ? 10
            : 8;
    }

    /// <summary>
    /// 扫描本机可用的 JDK：JAVA_HOME、PATH 中的 java，以及常见安装目录。
    /// 结果按主版本号从高到低排列。异步执行，不阻塞调用线程。
    /// </summary>
    public static async Task<IReadOnlyList<JavaInstallation>> ScanAsync()
    {
        var found = new Dictionary<string, JavaInstallation>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? home)
        {
            if (string.IsNullOrWhiteSpace(home)) return;
            try
            {
                string normalized = Path.GetFullPath(home.TrimEnd('\\', '/'));
                if (found.ContainsKey(normalized)) return;
                if (!File.Exists(Path.Combine(normalized, "bin", "java.exe"))) return;
                found[normalized] = new JavaInstallation(normalized, 0, null); // 版本号留到下面异步补
            }
            catch
            {
                // 单个候选路径异常不影响整体扫描
            }
        }

        // 1. JAVA_HOME
        TryAdd(Environment.GetEnvironmentVariable("JAVA_HOME"));

        // 2. PATH 中的 java.exe（取其上两级目录作为 JDK 根）
        try
        {
            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathVar.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                if (!File.Exists(Path.Combine(dir, "java.exe"))) continue;
                var parent = Directory.GetParent(dir)?.Parent?.FullName;
                TryAdd(parent);
            }
        }
        catch
        {
            // 忽略
        }

        // 3. 常见 JDK 安装目录
        var roots = new[]
        {
            @"C:\Program Files\Java",
            @"C:\Program Files (x86)\Java",
            @"C:\Program Files\Microsoft",
            @"C:\Program Files\Eclipse Adoptium",
            @"C:\Program Files\Zulu",
            @"C:\Program Files\BellSoft",
            @"C:\Program Files\Amazon Corretto",
            @"C:\Program Files\Semeru",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".jdks")
        };
        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    // Microsoft 目录下混有非 JDK 目录，靠 bin\java.exe 的存在与否过滤
                    TryAdd(dir);
                }
            }
            catch
            {
                // 忽略无权限目录
            }
        }

        // 收集完候选路径后，再逐个异步解析版本号（解析在后台完成，不占用 UI 线程）
        var result = new List<JavaInstallation>();
        foreach (var home in found.Keys)
        {
            var (major, full) = await _ReadJavaVersionAsync(home);
            if (major > 0) result.Add(new JavaInstallation(home, major, full));
        }

        return result.OrderByDescending(j => j.MajorVersion).ToList();
    }

    /// <summary>
    /// 为指定 Gradle 版本挑选兼容的 JDK。
    /// 优先使用 <paramref name="preferredHome"/>（用户手动指定），否则在兼容范围内选主版本最高的那个。
    /// 找不到兼容 JDK 时返回 null。
    /// </summary>
    public static async Task<JavaInstallation?> SelectCompatibleAsync(string? gradleVersion,
        string? preferredHome = null)
    {
        int maxMajor = GetMaxJavaMajor(gradleVersion);
        var all = await ScanAsync();

        if (!string.IsNullOrWhiteSpace(preferredHome))
        {
            var preferred = all.FirstOrDefault(j =>
                string.Equals(j.Home, Path.GetFullPath(preferredHome.TrimEnd('\\', '/')), StringComparison.OrdinalIgnoreCase));
            // 手动指定的优先尊重，但若明显超出上限则放弃（避免用户自己踩坑）
            if (preferred is not null && preferred.MajorVersion <= maxMajor) return preferred;
        }

        var compatible = all.Where(j => j.MajorVersion <= maxMajor).ToList();

        // 优先选 JDK 21：1.20.5+ 的 NeoForge / Fabric MDK 均以 Java 21 为编译目标，
        // 用更新的 JDK 跑 Gradle 容易与模组插件产生兼容问题；没有 21 时再取兼容范围内最高版本。
        return compatible.FirstOrDefault(j => j.MajorVersion == 21)
               ?? compatible.MaxBy(j => j.MajorVersion);
    }

    /// <summary>
    /// 读取 JDK 版本：优先解析 release 文件（无需启动进程），解析失败再回退到 java -version。
    /// </summary>
    private static async Task<(int Major, string? Full)> _ReadJavaVersionAsync(string home)
    {
        try
        {
            string releaseFile = Path.Combine(home, "release");
            if (File.Exists(releaseFile))
            {
                foreach (var line in File.ReadAllLines(releaseFile))
                {
                    if (!line.StartsWith("JAVA_VERSION=", StringComparison.Ordinal)) continue;
                    string raw = line["JAVA_VERSION=".Length..].Trim().Trim('"');
                    if (_ParseMajor(raw) is { } major) return (major, raw);
                }
            }
        }
        catch
        {
            // 回退到进程探测
        }

        try
        {
            var psi = new ProcessStartInfo(Path.Combine(home, "bin", "java.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            psi.ArgumentList.Add("-version");
            using var process = Process.Start(psi);
            if (process is null) return (0, null);
            // 两个流并行读取后统一等待退出，避免顺序读取造成管道缓冲区死锁
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string output = await stderrTask + await stdoutTask;
            // 形如：openjdk version "25.0.3" 2026-04-21 LTS
            int first = output.IndexOf('"');
            int second = first >= 0 ? output.IndexOf('"', first + 1) : -1;
            if (first >= 0 && second > first)
            {
                string raw = output[(first + 1)..second];
                if (_ParseMajor(raw) is { } major) return (major, raw);
            }
        }
        catch
        {
            // 忽略
        }

        return (0, null);
    }

    /// <summary>把版本字符串（"21.0.7" / "1.8.0_401"）解析成主版本号。</summary>
    private static int? _ParseMajor(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var parts = version.Split('.', '_');
        if (parts.Length == 0) return null;
        if (!int.TryParse(parts[0], out int first)) return null;

        // 1.8.0_401 这类旧式版本号：主版本是第二段
        if (first == 1 && parts.Length > 1 && int.TryParse(parts[1], out int legacy)) return legacy;
        return first;
    }
}
