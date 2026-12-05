/// <summary>
/// Git 克隆进度事件。只携带结构化数据，不携带本地化文本——
/// 本地化格式化由 UI 层在 UI 线程上调用 Lang.Text 完成，
/// 避免后台线程（Task.Run / git 子进程回调）访问 WPF 资源字典导致 InvalidOperationException。
/// </summary>
public sealed class GitCloneProgress
{
    public GitCloneProgress(GitCloneProgressKind kind, double value = 0d, string? line = null)
    {
        Kind = kind;
        Value = value;
        Line = line;
    }

    /// <summary>进度类型。</summary>
    public GitCloneProgressKind Kind { get; }

    /// <summary>数值参数：Checkout 为百分比（0-100），Receiving 为已接收大小（MB）。</summary>
    public double Value { get; }

    /// <summary>git 命令行的原始输出行（仅 Output 类型使用，无需本地化）。</summary>
    public string? Line { get; }
}

/// <summary>Git 克隆进度类型。</summary>
public enum GitCloneProgressKind
{
    /// <summary>目标文件夹非空，克隆已取消。</summary>
    FolderNotEmpty,

    /// <summary>检出版本进度，Value 为百分比。</summary>
    Checkout,

    /// <summary>接收对象进度，Value 为已接收的 MB 数。</summary>
    Receiving,

    /// <summary>克隆完成。</summary>
    Done,

    /// <summary>git 命令行的原始输出行（由 git 自身输出，无需本地化）。</summary>
    Output
}
