using System;

namespace PCL.Core.Tools;

/// <summary>
/// Gradle 构建/下载进度事件。只携带结构化数据，不携带本地化文本——
/// 本地化格式化由 UI 层在 UI 线程上调用 Lang.Text 完成，
/// 避免后台线程（Task.Run / 子进程回调）访问 WPF 资源字典导致 InvalidOperationException。
/// </summary>
public sealed class GradleBuildProgress
{
    public GradleBuildProgress(GradleBuildProgressKind kind, double value = 0d, string? line = null,
        string? version = null)
    {
        Kind = kind;
        Value = value;
        Line = line;
        Version = version;
    }

    /// <summary>进度类型。</summary>
    public GradleBuildProgressKind Kind { get; }

    /// <summary>数值参数：Download/Extract 为百分比（0-100）。</summary>
    public double Value { get; }

    /// <summary>子进程的原始输出行（无需本地化）。</summary>
    public string? Line { get; }

    /// <summary>涉及的 Gradle 版本号（部分事件使用）。</summary>
    public string? Version { get; }
}

/// <summary>Gradle 构建/下载进度类型。</summary>
public enum GradleBuildProgressKind
{
    /// <summary>开始下载 Gradle 发行包，Version 为版本号。</summary>
    DownloadStart,

    /// <summary>下载进度，Value 为百分比。</summary>
    Download,

    /// <summary>下载完成。</summary>
    DownloadDone,

    /// <summary>开始解压，Value 为百分比。</summary>
    Extract,

    /// <summary>解压完成。</summary>
    ExtractDone,

    /// <summary>开始执行构建，Line 为使用的构建方式。</summary>
    BuildStart,

    /// <summary>构建输出行（原始文本）。</summary>
    Output,

    /// <summary>构建成功。</summary>
    BuildSuccess,

    /// <summary>构建失败，Line 为清洗后的错误摘要。</summary>
    BuildFailed,

    /// <summary>项目目录缺少构建脚本（build.gradle / settings.gradle）。</summary>
    MissingBuildScript,

    /// <summary>自动模式下既没有项目 wrapper，也没有系统 gradle。</summary>
    MissingGradle,

    /// <summary>已为本次构建选定 JDK：Version 为 JDK 版本，Line 为安装路径。</summary>
    JavaSelected,

    /// <summary>绕开项目 wrapper，改用启动器自备的同版本 Gradle：Version 为版本号。</summary>
    WrapperBypass,

    /// <summary>长时间无输出时的心跳提示，Value 为已等待秒数。</summary>
    Heartbeat,

    /// <summary>完整构建日志已保存到文件，Line 为文件路径。</summary>
    FullLogSaved,

    /// <summary>构建超时（静默超过阈值被停止），与普通构建失败区分。</summary>
    BuildTimeout,

    /// <summary>找不到与目标 Gradle 版本兼容的 JDK，Value 为该 Gradle 支持的最高 JDK 主版本。</summary>
    NoCompatibleJava
}

/// <summary>
/// 带本地化键的 Gradle 相关异常。
/// Core 层可能在后台线程抛出，因此不能直接生成本地化文本；
/// 由 UI 层根据 <see cref="MessageKey"/> 调用 Lang.Text 完成格式化。
/// </summary>
public sealed class GradleException : Exception
{
    public GradleException(string messageKey, params object[] args) : base(messageKey)
    {
        MessageKey = messageKey;
        Args = args;
    }

    /// <summary>语言资源键。</summary>
    public string MessageKey { get; }

    /// <summary>格式化参数。</summary>
    public object[] Args { get; }
}
